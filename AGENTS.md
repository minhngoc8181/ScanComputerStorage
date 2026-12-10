# Scan Computer Storage

- Dùng .NET 10 trên Windows. Chạy `dotnet build` và `dotnet test` ở thư mục gốc.
- Giữ thuật toán quét, bộ lọc, đối chiếu tệp và định dạng JSON trong `ScanComputerStorage.Core`. Giữ WPF và tích hợp Thùng rác trong `ScanComputerStorage.App`.
- Giao diện và tài liệu người dùng dùng tiếng Việt. Tên kiểu và thành viên C# dùng tiếng Anh.
- Kiểm tra tệp bằng dữ liệu thử tự tạo. Các thao tác Thùng rác cần xác nhận danh sách, đọc lại trạng thái tệp và giữ ít nhất một bản khi dọn theo nhóm trùng.
- Khi thay đổi cách quét, bộ lọc hoặc định dạng lưu, cập nhật hướng dẫn trong `docs/` và kiểm thử tình huống tương ứng.
