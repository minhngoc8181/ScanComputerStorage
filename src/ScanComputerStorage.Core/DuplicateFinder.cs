using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;

namespace ScanComputerStorage.Core;

public enum DuplicateMode { Sampled, Verified }

public sealed record DuplicateGroup(IReadOnlyList<ScannedFile> Files, DuplicateMode Mode, string Fingerprint)
{
    public long BytesPerFile => Files[0].Bytes;
    public long ExtraLogicalBytes => BytesPerFile * (Files.Count - 1);
}

public sealed record DuplicateProgress(string Stage, int Checked, int Candidates);
public sealed record DuplicateResult(IReadOnlyList<DuplicateGroup> Groups, IReadOnlyList<StorageIssue> Issues,
    int IssueCount, long SampledBytes, long FullHashedBytes);

public sealed class DuplicateFinder
{
    public const int SampleBytes = 64 * 1024;
    private const int BufferBytes = 256 * 1024;
    private enum ReadPart { Whole, Head, InteriorAndTail }

    public DuplicateResult Find(
        IEnumerable<ScannedFile> files, DuplicateMode mode,
        CancellationToken cancellationToken = default, IProgress<DuplicateProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sizes = files.Select(file =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return file;
        }).Where(file => !file.IsOffline)
          .DistinctBy(file => file.Path, StringComparer.Ordinal)
          .GroupBy(file => file.Bytes).Where(group => group.Count() > 1).ToArray();

        var results = new List<DuplicateGroup>();
        var issues = new List<StorageIssue>();
        var issueCount = 0;
        var total = sizes.Sum(group => group.Count());
        var sampled = 0;
        var verified = 0;
        long sampledBytes = 0;
        long fullHashedBytes = 0;
        var timer = Stopwatch.StartNew();
        var buffer = ArrayPool<byte>.Shared.Rent(BufferBytes);
        try
        {
            foreach (var sameSize in sizes)
            {
                if (sameSize.Key <= 3L * SampleBytes)
                {
                    foreach (var (digest, matches) in CollectHashes(sameSize, ReadPart.Whole, isVerification: false).Where(pair => pair.Value.Count > 1))
                        AddGroup(matches, digest);
                    continue;
                }

                foreach (var (head, candidates) in CollectHashes(sameSize, ReadPart.Head, isVerification: false).Where(pair => pair.Value.Count > 1))
                {
                    foreach (var (sample, matches) in CollectHashes(candidates, ReadPart.InteriorAndTail,
                        isVerification: false, followUpTotal: candidates.Count)
                        .Where(pair => pair.Value.Count > 1))
                    {
                        if (mode == DuplicateMode.Sampled)
                        {
                            AddGroup(matches, head + " / " + sample);
                            continue;
                        }
                        foreach (var (digest, matchingContent) in CollectHashes(matches, ReadPart.Whole, isVerification: true)
                            .Where(pair => pair.Value.Count > 1))
                            AddGroup(matchingContent, digest);
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new DuplicateResult(results.OrderByDescending(group => group.ExtraLogicalBytes)
            .ThenBy(group => group.Files[0].Path, StringComparer.OrdinalIgnoreCase).ToArray(),
            issues, issueCount, sampledBytes, fullHashedBytes);

        Dictionary<string, List<ScannedFile>> CollectHashes(IEnumerable<ScannedFile> candidates, ReadPart part,
            bool isVerification, int? followUpTotal = null)
        {
            var hashes = new Dictionary<string, List<ScannedFile>>(StringComparer.Ordinal);
            var checkedInFollowUp = 0;
            foreach (var file in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var hash = Hash(file, part, buffer, cancellationToken);
                    if (isVerification)
                        fullHashedBytes += file.Bytes;
                    else
                        sampledBytes += part switch { ReadPart.Head => SampleBytes, ReadPart.InteriorAndTail => 2L * SampleBytes, _ => file.Bytes };
                    if (!hashes.TryGetValue(hash, out var matching))
                        hashes.Add(hash, matching = []);
                    matching.Add(file);
                }
                catch (Exception ex) when (FileSafety.IsFileError(ex))
                {
                    issueCount++;
                    if (issues.Count < 500)
                        issues.Add(new StorageIssue(file.Path, ex.Message));
                }

                var checkedCount = isVerification ? ++verified : part == ReadPart.InteriorAndTail ? ++checkedInFollowUp : ++sampled;
                if (timer.ElapsedMilliseconds >= 150)
                {
                    var stage = isVerification ? "Đọc toàn bộ" : part == ReadPart.InteriorAndTail ? "Đọc giữa và cuối" : "Đọc mẫu đầu";
                    progress?.Report(new DuplicateProgress(stage, checkedCount, followUpTotal ?? total));
                    timer.Restart();
                }
            }
            return hashes;
        }

        void AddGroup(List<ScannedFile> matches, string fingerprint) => results.Add(new DuplicateGroup(
            matches.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray(), mode, fingerprint));
    }

    private static string Hash(ScannedFile file, ReadPart part, byte[] buffer, CancellationToken cancellationToken)
    {
        using var stream = OpenForRead(file, part == ReadPart.InteriorAndTail ? FileOptions.RandomAccess : FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (part == ReadPart.Head)
        {
            AppendSample(0);
        }
        else if (part == ReadPart.InteriorAndTail)
        {
            AppendSample((file.Bytes - SampleBytes) / 2);
            AppendSample(file.Bytes - SampleBytes);
        }
        else
        {
            long remaining = file.Bytes;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = (int)Math.Min(BufferBytes, remaining);
                stream.ReadExactly(buffer.AsSpan(0, chunk));
                hash.AppendData(buffer, 0, chunk);
                remaining -= chunk;
            }
        }
        FileSafety.CheckCurrentFile(file);
        return Convert.ToHexString(hash.GetHashAndReset());

        void AppendSample(long offset)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = offset;
            stream.ReadExactly(buffer.AsSpan(0, SampleBytes));
            hash.AppendData(buffer, 0, SampleBytes);
        }
    }

    public static bool HaveSameBytes(ScannedFile first, ScannedFile second, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (first.Bytes != second.Bytes || string.Equals(first.Path, second.Path, StringComparison.Ordinal))
            return false;
        using var left = OpenForRead(first, FileOptions.SequentialScan);
        using var right = OpenForRead(second, FileOptions.SequentialScan);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferBytes * 2);
        try
        {
            long remaining = first.Bytes;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = (int)Math.Min(BufferBytes, remaining);
                var leftBytes = buffer.AsSpan(0, chunk);
                var rightBytes = buffer.AsSpan(BufferBytes, chunk);
                left.ReadExactly(leftBytes);
                right.ReadExactly(rightBytes);
                if (!leftBytes.SequenceEqual(rightBytes))
                    return false;
                remaining -= chunk;
            }
            FileSafety.CheckCurrentFile(first);
            FileSafety.CheckCurrentFile(second);
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static FileStream OpenForRead(ScannedFile file, FileOptions options)
    {
        FileSafety.CheckCurrentFile(file);
        var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, options);
        if (stream.Length == file.Bytes)
            return stream;
        stream.Dispose();
        throw new IOException("Kích thước tệp đã thay đổi. Hãy quét lại.");
    }
}
