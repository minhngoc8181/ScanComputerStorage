namespace ScanComputerStorage.Core;

public enum FileAgeBasis { Modified, Accessed, Both }

public sealed record ReviewFilter(
    long MinimumBytes = 0, long MaximumBytes = long.MaxValue, string Search = "",
    IReadOnlyList<string>? Extensions = null, DateTime? OlderThanUtc = null,
    FileAgeBasis AgeBasis = FileAgeBasis.Modified)
{
    public bool MatchesSize(long bytes) => bytes >= MinimumBytes && bytes <= MaximumBytes;

    public bool Includes(ScannedFile file) =>
        MatchesSize(file.Bytes) &&
        file.Path.Contains(Search, StringComparison.OrdinalIgnoreCase) &&
        (Extensions is not { Count: > 0 } || Extensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)) &&
        (OlderThanUtc is not { } cutoff || (AgeBasis switch
        {
            FileAgeBasis.Accessed => IsOld(file.AccessedUtc, cutoff),
            FileAgeBasis.Both => IsOld(file.ModifiedUtc, cutoff) && IsOld(file.AccessedUtc, cutoff),
            _ => IsOld(file.ModifiedUtc, cutoff)
        }));

    private static bool IsOld(DateTime timestamp, DateTime cutoff) => timestamp.Year > 1601 && timestamp <= cutoff;
}
