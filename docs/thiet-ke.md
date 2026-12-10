# Thiết kế

## Cấu trúc solution

| Thành phần | Trách nhiệm |
| --- | --- |
| `src/ScanComputerStorage.Core` | Quét metadata, cây và số liệu cộng dồn, bộ lọc, kiểm tra tệp, tìm trùng và nhập/xuất bản quét. |
| `src/ScanComputerStorage.App` | WPF, điều hướng, hiển thị nhiều góc nhìn, xuất CSV, xác nhận và giao tiếp với Thùng rác Windows. |
| `tests/ScanComputerStorage.Core.Tests` | Kiểm thử bằng tệp thử cho cây thư mục, bộ lọc, thuật toán trùng, snapshot và dữ liệu đã thay đổi. |

## Quét và đo dung lượng

Trình quét duyệt từng thư mục, giữ metadata trong RAM và tính tổng từ lá về gốc. Quét, dựng danh sách lọc và đọc nội dung chạy ngoài luồng giao diện. Có thể dừng quét giữa các mục. Phiên quét bỏ qua điểm gắn, liên kết, một số placeholder và thư mục không đọc được, đánh dấu tổng một phần và ghi tối đa 500 chi tiết. Quét không yêu cầu nâng quyền.

Kích thước là độ dài logic của tệp. Nén, tệp sparse, nhiều tên hard link và dữ liệu bị bỏ qua có thể tạo chênh lệch với dung lượng vật lý. Một lần quét rộng giữ toàn bộ metadata và danh sách đang review trong bộ nhớ.

## Tìm tệp trùng

1. Gom theo độ dài. Tệp có kích thước duy nhất không cần đọc nội dung.
2. Với mỗi tệp cùng kích thước, tính SHA-256 từ ba mẫu 64 KiB ở đầu, giữa và cuối. Tệp dài tối đa 192 KiB được hash toàn bộ. Mỗi tệp lớn chỉ yêu cầu ứng dụng đọc 192 KiB trong bước này.
3. Chế độ xác minh tính SHA-256 toàn bộ riêng cho các nhóm còn khớp. Khi dọn từ nhóm đã xác minh, ứng dụng so từng byte với bản giữ lại ngay trước thao tác và chặn trường hợp bản giữ lại và ứng viên chỉ là hai tên hard link của cùng tệp.

Với hai tệp 1 GiB, bước mẫu đọc 384 KiB tổng cộng. Xác minh hai tệp khớp mẫu có thể đọc thêm 2 GiB. Thời gian phụ thuộc tốc độ ổ, bộ đệm và chi phí di chuyển đầu đọc khi lấy mẫu. Hai tệp có thể giống cả ba mẫu nhưng khác một byte ở vùng không lấy mẫu. Thuật toán đối chiếu luồng dữ liệu chính của tệp.

## JSON phiên bản 1

Một bản quét chứa `schemaVersion`, `root`, `capturedAtUtc`, danh sách `folders` và `files` theo đường dẫn tương đối, cùng số lượng và chi tiết mục bỏ qua. Khi nhập, chương trình xác minh phiên bản, đường dẫn nằm trong gốc, quan hệ cha/con và metadata, rồi tính lại số tệp và dung lượng. Gốc cần đúng theo đường dẫn đã lưu. JSON được ghi vào tệp tạm cùng thư mục trước khi thay bản đích.

Việc nhập chỉ tạo lại bản ghi trong bộ nhớ. Trước khi chuyển một tệp, ứng dụng kiểm tra tệp theo bản đã ghi và ghi nhận định danh Windows của tệp thật lúc dựng xác nhận. Định danh được kiểm tra lại trước thao tác Shell. Quy trình kiểm tra metadata không thể phát hiện mọi nội dung bị thay đổi nếu kích thước và dấu thời gian đều được giữ nguyên. Kết quả trùng chỉ được tạo từ lần đọc nội dung hiện tại.

## Thùng rác Windows

Mỗi thao tác dùng Windows Shell `IFileOperation` trên một tệp đã xác nhận. Callback kiểm tra lại định danh, trạng thái và cờ tái chế, sau đó ghi nhận kết quả từ Windows. Nếu Windows từ chối hoặc trạng thái đã thay đổi, hàng được ghi vào báo cáo bỏ qua. Sau thành công, ứng dụng cập nhật tổng của những thư mục chứa tệp và làm mới nhóm trùng. [Cờ của IFileOperation](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags) · [Thông báo PostDeleteItem](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-postdeleteitem)
