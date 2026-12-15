# Kết quả kiểm thử Lab 6

Bản Release build bằng .NET SDK 10.0.401 trên Windows, 0 lỗi và 0 cảnh báo. Đã publish WinForms và server console. Checks chạy bằng phiên TCP loopback thật và CSDL SQLite trên đĩa, không thao tác lên card mạng của máy đang làm bài.

| Ca | Kết quả đã đo |
|---|---|
| D1 | B tự nhận 45 sau 429 ms qua TCP loopback. |
| D2 | Chưa đo khi rút dây hoặc tắt card mạng thật. |
| D3 | A tạm 40, B 42, sau khi kết nối lại A/B/SQLite cùng 37. |
| D4 | SQLite giữ But bi xanh Thien Long. CSDL server và kho cục bộ A đều ghi nhận xung đột với But bi xanh. |
| D5 | Đã thử gửi lại cùng mã sau khi server commit và trước khi client lưu ACK. SQLite ghi đúng 20 phiếu, 20 mã, tổng xuất 20 và tồn 17 tại cuối đợt. Chưa thao tác ngắt–nối thật 3 lần trên LAN. |
| D6 | C khởi tạo từ DB cục bộ trống, nhận tồn 17, tên và đủ lịch sử trong khi A/B giữ kết nối. |
| D7 | Tiến trình con ghi 5 phiếu qua LocalStore rồi bị buộc kết thúc. Mở lại cùng SQLite còn đúng 5 mã chờ. Sau khi worker nối lại, SQLite ghi đủ 5 phiếu, 5 mã, tổng xuất 5 và tồn 12. Chưa thử giao diện với Task Manager trong LAN. |

Truy vấn độc lập trên bản ghi thử gần nhất xác nhận Seq 6–25 là 20 phiếu D5 và Seq 26–30 là 5 phiếu D7. Các mốc Seq này phát sinh trong lần kiểm thử, không phải đầu vào bắt buộc của bản demo.

Phần còn cần tổng duyệt tại lớp là giao diện WinForms trên các máy riêng, cổng LAN, thời gian D1/D2 trên mạng thật, ba lần ngắt mạng D5 và thao tác Task Manager D7. Xem các bước trong README.
