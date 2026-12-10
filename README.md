# Scan Computer Storage

Ứng dụng C# và WPF giúp bạn xem thư mục nào chiếm chỗ, tìm tệp lớn đã lâu chưa mở hoặc sửa, đối chiếu tệp trùng và chọn từng tệp để đưa vào Thùng rác Windows.

## Chạy trên Windows

Mở [hướng dẫn sử dụng](docs/huong-dan.md) hoặc chạy từ mã nguồn với .NET 10 SDK.

```powershell
dotnet run --project src/ScanComputerStorage.App
```

1. Chọn ổ hoặc thư mục rồi bấm **Quét**. Bắt đầu từ nơi lưu dữ liệu cá nhân để dễ review.
2. Chọn **Explorer**, **Tệp lớn ít dùng**, **Thư mục lớn** hoặc **Tệp trùng**. Phạm vi là thư mục được chọn trong cây.
3. Dùng **Xuất JSON** để lưu toàn bộ kết quả. **Nhập JSON** mở lại kết quả đã lưu. **Xuất CSV** ghi bảng đang xem.
4. Chọn tệp và bấm **Thêm vào review**, hoặc thêm đề xuất từ cửa sổ **Chi tiết và đề xuất** của tệp trùng.
5. Mở **Review**, bỏ các mục muốn giữ, rồi bấm **Xác nhận chuyển vào Thùng rác** khi đã xem xong danh sách.

## Phát triển

```powershell
dotnet build
dotnet test
dotnet publish src/ScanComputerStorage.App -c Release -r win-x64 --self-contained false -o artifacts/win-x64
```

Bản phát hành trên cần .NET 10 Desktop Runtime x64. Chạy `artifacts/win-x64/ScanComputerStorage.App.exe`.

- [Khảo sát cách Windows và các công cụ xử lý ổ đầy](docs/khao-sat.md)
- [Thiết kế, thuật toán và định dạng JSON](docs/thiet-ke.md)
- [Hướng dẫn cho Codex](AGENTS.md) và [agent rà soát dự án](.codex/agents/storage_reviewer.toml)
