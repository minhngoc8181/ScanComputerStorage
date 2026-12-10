# Hướng dẫn sử dụng

## Chọn góc nhìn

| Góc nhìn | Cách sử dụng |
| --- | --- |
| **Explorer** | Bung hoặc gập cây thư mục. Mỗi dòng cây hiện tổng kích thước tệp của thư mục và các cấp con. Bảng hiện thư mục con trực tiếp và các tệp tại vị trí đang chọn. Bật **Gồm tệp trong thư mục con** để thấy tệp ở các cấp sâu hơn. |
| **Tệp lớn ít dùng** | Mặc định tìm tệp từ 100 MiB có cả ngày sửa lẫn ngày mở ghi nhận cách đây ít nhất 180 ngày. Có thể chọn riêng ngày sửa hoặc ngày mở. Dùng **Mở** hoặc **Vị trí** để kiểm tra trước khi dọn. |
| **Thư mục lớn** | Xếp hạng thư mục con theo dung lượng cộng dồn và sắp xếp được theo **Sửa gần nhất**. Bấm đúp để đi vào thư mục. Các hàng cha và con có phần dung lượng giao nhau. |
| **Tệp trùng** | **Tìm theo mẫu** lọc nhanh theo kích thước và các đoạn dữ liệu. **Tìm và xác minh** đọc toàn bộ những tệp còn khớp. Mở **Chi tiết và đề xuất** để xem đường dẫn, thời điểm sửa và tạo, dấu vân tay SHA-256, bản giữ lại và các bản được đề xuất dọn. |

Nhập khoảng kích thước theo MiB. Để tìm tệp từ 1 GiB, nhập `1024` ở ô **Từ (MiB)**. Ô **Loại tệp** nhận nhiều đuôi như `zip mp4 iso`. Chọn **Lọc cây theo dung lượng** để áp dụng khoảng kích thước lên cây và giữ các nhánh cha cần để đi tới thư mục phù hợp. Bấm tiêu đề cột để đổi thứ tự.

Ngày mở gần nhất phụ thuộc vào cách Windows ghi dấu thời gian. Sao chép, phần mềm đồng bộ và các tác vụ đọc tệp cũng có thể ảnh hưởng ngày này. Xem tuổi tệp như một dấu hiệu để review. [Microsoft Learn về dấu thời gian của hệ thống tệp](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior)

Với thư mục, **Sửa gần nhất** lấy mốc lớn nhất trong chính thư mục và tất cả các tệp, thư mục con đã quét. Rê chuột lên mốc thời gian trong bảng hoặc lên tên thư mục trong cây để xem mục tạo ra mốc đó. Bản JSON phiên bản 1 chỉ có ngày của tệp, nên thư mục rỗng trong bản cũ có thể vẫn chưa có ngày.

## Lưu và làm việc lại với bản quét

**Xuất JSON** ghi toàn bộ cây, kích thước tệp và các mốc thời gian tại thời điểm quét. **Nhập JSON** mở lại cây ngay cả khi vị trí gốc đang mất kết nối. Thời điểm chụp bản quét hiển thị cạnh đường dẫn. **Xuất CSV** ghi bảng hiện tại theo thứ tự sắp xếp đang xem và lưu kích thước theo byte.

Khi chọn tệp để chuyển vào Thùng rác, ứng dụng kiểm tra đường dẫn, kích thước, giờ tạo, giờ sửa và trạng thái hiện tại. Tệp đã mất, có metadata đã đổi, nằm ở vùng được bảo vệ hoặc không có nội dung tại máy sẽ hiện trong danh sách bỏ qua. Dùng **Quét vùng chọn** để làm mới thư mục đang chọn hoặc thư mục chứa tệp trong hàng đang chọn. Kết quả quét vùng này trở thành phạm vi mới của cửa sổ.

Bản JSON chứa đường dẫn và thông tin tệp, nên cân nhắc trước khi chia sẻ. Kết quả tìm trùng được tạo lại từ nội dung đang có trên ổ đĩa.

## Chọn thư mục ưu tiên giữ

1. Bấm **Thư mục ưu tiên** ở đầu cửa sổ. Dùng **Thêm thư mục đang xem** hoặc **Chọn thư mục…**.
2. Dùng **Lên** và **Xuống** để xếp thứ tự, rồi bấm **Lưu ưu tiên**. Nếu nhóm trùng có nhiều bản trong các thư mục đã chọn, thư mục ở trên cao nhất có bản đọc được được ưu tiên làm bản tham chiếu.
3. Xem nhãn **Ưu tiên giữ** trong bảng hoặc cửa sổ chi tiết tệp trùng. Tất cả tệp trong thư mục đã chọn và các thư mục con được giữ khi dọn. Tệp đã nằm trong Review được bỏ khỏi danh sách khi ưu tiên mới được áp dụng.

Danh sách ưu tiên được lưu riêng trên máy và dùng lại khi mở ứng dụng. Dùng **Bỏ ưu tiên** để cho phép bạn đưa tệp ở đó vào Review sau này.

## Chuyển tệp vào Thùng rác

1. Chọn một hoặc nhiều tệp bằng Ctrl hoặc Shift rồi bấm **Thêm vào review**. Trong cửa sổ chi tiết tệp trùng, bạn có thể **Xác minh nhóm này**, đổi bản giữ lại, rồi thêm các đề xuất của nhóm vào review.
2. Mở **Review** bằng nút có số mục đang chờ. Xem đường dẫn, lý do và bản giữ lại. Dùng **Bỏ mục đã chọn khỏi review** để sửa danh sách. Danh sách tồn tại trong phiên và dùng chung khi đổi vùng quét.
3. Bấm **Xác nhận chuyển vào Thùng rác** trong cửa sổ review để xử lý. Các tệp đã đổi, không còn đọc được hoặc bị Windows từ chối sẽ được báo và giữ trong danh sách để bạn kiểm tra.

Ứng dụng xử lý từng tệp trên ổ cố định cục bộ. Các vị trí như Windows, Program Files, ProgramData và AppData được bảo vệ. Các đề xuất theo nhóm trùng để nguyên hard link và tệp có luồng dữ liệu phụ.

Mở Thùng rác Windows để khôi phục khi cần. Dung lượng trống tăng sau khi tệp được dọn khỏi Thùng rác. Windows quản lý khả năng lưu giữ và cấu hình Thùng rác của từng ổ đĩa. [Hướng dẫn giải phóng dung lượng của Microsoft](https://support.microsoft.com/en-us/windows/experience/storage-filemanagement/free-up-drive-space-in-windows)

Dấu `*` cạnh dung lượng báo tổng một phần do có mục bỏ qua. Dùng nút **Mục bỏ qua** ở cuối cửa sổ để xem lý do.
