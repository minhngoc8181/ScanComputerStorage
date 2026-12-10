# Hướng dẫn sử dụng

## Chọn góc nhìn

| Góc nhìn | Cách sử dụng |
| --- | --- |
| **Explorer** | Bung hoặc gập cây thư mục. Mỗi dòng cây hiện tổng kích thước tệp của thư mục và các cấp con. Bảng hiện thư mục con trực tiếp và các tệp tại vị trí đang chọn. Bật **Gồm tệp trong thư mục con** để thấy tệp ở các cấp sâu hơn. |
| **Tệp lớn ít dùng** | Mặc định tìm tệp từ 100 MiB có cả ngày sửa lẫn ngày mở ghi nhận cách đây ít nhất 180 ngày. Có thể chọn riêng ngày sửa hoặc ngày mở. Dùng **Mở** hoặc **Vị trí** để kiểm tra trước khi dọn. |
| **Thư mục lớn** | Xếp hạng tất cả thư mục con trong phạm vi đang chọn theo dung lượng cộng dồn. Bấm đúp vào một thư mục để xem bên trong. Các hàng cha và con có phần dung lượng giao nhau. |
| **Tệp trùng** | Chọn ngưỡng và tìm trong thư mục đang chọn cùng toàn bộ cây con. **Tìm theo mẫu** đọc nhanh ba đoạn. **Tìm và xác minh** đọc toàn bộ các tệp khớp mẫu. Chọn nhóm trong danh sách và giữ lại ít nhất một bản khi dọn. |

Nhập khoảng kích thước theo MiB. Để tìm tệp từ 1 GiB, nhập `1024` ở ô **Từ (MiB)**. Ô **Loại tệp** nhận nhiều đuôi như `zip mp4 iso`. Chọn **Lọc cây theo dung lượng** để áp dụng khoảng kích thước lên cây và giữ các nhánh cha cần để đi tới thư mục phù hợp. Bấm tiêu đề cột để đổi thứ tự.

Ngày mở gần nhất phụ thuộc vào cách Windows ghi dấu thời gian. Sao chép, phần mềm đồng bộ và các tác vụ đọc tệp cũng có thể ảnh hưởng ngày này. Xem tuổi tệp như một dấu hiệu để review. [Microsoft Learn về dấu thời gian của hệ thống tệp](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior)

## Lưu và làm việc lại với bản quét

**Xuất JSON** ghi toàn bộ cây, kích thước tệp và các mốc thời gian tại thời điểm quét. **Nhập JSON** mở lại cây ngay cả khi vị trí gốc đang mất kết nối. Thời điểm chụp bản quét hiển thị cạnh đường dẫn. **Xuất CSV** ghi bảng hiện tại theo thứ tự sắp xếp đang xem và lưu kích thước theo byte.

Khi chọn tệp để chuyển vào Thùng rác, ứng dụng kiểm tra đường dẫn, kích thước, giờ tạo, giờ sửa và trạng thái hiện tại. Tệp đã mất, có metadata đã đổi, nằm ở vùng được bảo vệ hoặc không có nội dung tại máy sẽ hiện trong danh sách bỏ qua. Dùng **Quét vùng chọn** để làm mới thư mục đang chọn hoặc thư mục chứa tệp trong hàng đang chọn. Kết quả quét vùng này trở thành phạm vi mới của cửa sổ.

Bản JSON chứa đường dẫn và thông tin tệp, nên cân nhắc trước khi chia sẻ. Kết quả tìm trùng được tạo lại từ nội dung đang có trên ổ đĩa.

## Chuyển tệp vào Thùng rác

Chọn nhiều hàng bằng Ctrl hoặc Shift. Kiểm tra tên và đường dẫn trong hộp xác nhận. Ứng dụng xử lý từng tệp trên ổ cố định cục bộ và báo các mục Windows từ chối. Thư mục lớn được dùng để đi tới các tệp bên trong. Ứng dụng bảo vệ các vị trí như Windows, Program Files, ProgramData và AppData.

Mở Thùng rác Windows để khôi phục khi cần. Dung lượng trống tăng sau khi tệp được dọn khỏi Thùng rác. Windows quản lý khả năng lưu giữ và cấu hình Thùng rác của từng ổ đĩa. [Hướng dẫn giải phóng dung lượng của Microsoft](https://support.microsoft.com/en-us/windows/experience/storage-filemanagement/free-up-drive-space-in-windows)

Dấu `*` cạnh dung lượng báo tổng một phần do có mục bỏ qua. Dùng nút **Mục bỏ qua** ở cuối cửa sổ để xem lý do.
