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

Ngày sửa của thư mục là giá trị lớn nhất của `LastWriteTimeUtc` trong chính thư mục, các tệp trực tiếp và kết quả của từng thư mục con. Trình quét tính từ lá về gốc trong cùng lượt tổng hợp dung lượng, ghi cả đường dẫn của mục có ngày lớn nhất. Các nhánh bỏ qua làm tổng và ngày sửa có thể thiếu. [Microsoft Learn về mốc thời gian tệp](https://learn.microsoft.com/en-us/windows/win32/sysinfo/file-times)

## Tìm tệp trùng

1. Gom theo độ dài. Tệp có kích thước duy nhất không cần đọc nội dung.
2. Với tệp lớn, đọc đoạn đầu 64 KiB trước. Khi hai hoặc nhiều tệp cùng hash đoạn đầu, đọc thêm 64 KiB ở giữa và 64 KiB ở cuối. Tệp dài tối đa 192 KiB được hash toàn bộ một lần. Cửa sổ chi tiết cho biết số byte đọc thành công ở bước mẫu và lượng đọc thêm khi xác minh.
3. Chế độ xác minh tính SHA-256 toàn bộ riêng cho các ứng viên lớn còn khớp. Có thể xác minh riêng một nhóm ngay trong cửa sổ chi tiết. Khi xác nhận dọn, ứng dụng so từng byte với bản giữ lại. Cách lọc theo kích thước, mẫu rồi hash toàn bộ cũng được dùng trong Czkawka. [Thuật toán Czkawka](https://github.com/qarmin/czkawka/blob/master/instructions/FAQ.md#how-duplicate-detection-works-internally) · [Chuẩn SHA-256 của NIST](https://csrc.nist.gov/pubs/fips/180-4/upd1/final)

Với hai tệp 1 GiB, bước mẫu đọc 128 KiB nếu chúng khác ngay ở đầu và tối đa 384 KiB nếu phải đọc thêm giữa và cuối. Xác minh hai tệp khớp mẫu có thể đọc thêm 2 GiB. Nếu đúng một byte được sửa và vị trí sửa phân bố đều, xác suất lấy mẫu chạm byte đó chỉ khoảng 0,0183%. Trong tệp thực, các byte khác nhau có thể tập trung theo vùng định dạng. Vì vậy hash mẫu chỉ thu hẹp tập ứng viên.

Đề xuất ưu tiên giữ một tệp đang đọc được có đường dẫn nhìn giống bản chính hơn, sau đó dùng ngày tạo sớm hơn và đường dẫn làm thứ tự ổn định. Dấu hiệu tên đuôi “ - Copy”, “ (số)” và thư mục Downloads hoặc Temp dùng để sắp thứ tự. Người dùng có thể đổi bản giữ lại. Các hard link và ứng viên có luồng dữ liệu phụ được giữ nguyên khi dọn theo nhóm. [Microsoft Learn về luồng dữ liệu NTFS](https://learn.microsoft.com/en-us/windows/win32/fileio/file-streams)

Danh sách thư mục ưu tiên được xét trước các dấu hiệu tên và ngày. Nếu có nhiều bản đọc được, thứ tự thư mục xác định bản tham chiếu mặc định. Ứng dụng giữ mọi bản nằm trong các thư mục đã chọn, kể cả ở cấp con. Khi chuẩn bị thao tác Shell, ứng dụng kiểm tra cả đường dẫn trong bản quét và đường dẫn thật do Windows trả về. Danh sách được lưu riêng trong `%LOCALAPPDATA%\ScanComputerStorage\preferred-folders.json`. [Microsoft Learn về đường dẫn thật của tệp](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfinalpathnamebyhandlew)

## JSON phiên bản 2

Một bản quét chứa `schemaVersion`, `root`, `capturedAtUtc`, danh sách `folders` và `files` theo đường dẫn tương đối, cùng số lượng và chi tiết mục bỏ qua. Khi nhập, chương trình xác minh phiên bản, đường dẫn nằm trong gốc, quan hệ cha/con và metadata, rồi tính lại số tệp và dung lượng. Gốc cần đúng theo đường dẫn đã lưu. JSON được ghi vào tệp tạm cùng thư mục trước khi thay bản đích.

Phiên bản 2 lưu thêm ngày sửa của từng thư mục. Khi đọc phiên bản 1, chương trình cộng dồn ngày từ những tệp đã ghi trong bản quét.

Việc nhập chỉ tạo lại bản ghi trong bộ nhớ. Sau khi xác nhận từ cửa sổ review, ứng dụng kiểm tra tệp theo bản đã ghi, lấy định danh Windows và đối chiếu lại định danh trước thao tác Shell. Quy trình kiểm tra metadata không thể phát hiện mọi nội dung bị thay đổi nếu kích thước và dấu thời gian đều được giữ nguyên. Kết quả trùng chỉ được tạo từ lần đọc nội dung hiện tại.

## Thùng rác Windows

Danh sách review giữ trong bộ nhớ, chứa lý do và đường dẫn tham chiếu của đề xuất trùng. Một đường dẫn đang được giữ làm tham chiếu không thể được thêm vào hàng chờ dọn. Mỗi thao tác dùng Windows Shell `IFileOperation` trên một tệp đã xác nhận trong cửa sổ review. Callback kiểm tra lại định danh, trạng thái và cờ tái chế, sau đó ghi nhận kết quả từ Windows. Nếu Windows từ chối hoặc trạng thái đã thay đổi, hàng còn trong review cùng lý do. Sau thành công, ứng dụng bỏ mục khỏi hàng chờ và cập nhật tổng, ngày sửa của những thư mục liên quan. [Cờ của IFileOperation](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags) · [Thông báo PostDeleteItem](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-postdeleteitem)
