# NT106 · Lab 6 · Đề A — Kho hàng ngoại tuyến

## Prompt chuyển model

> Hãy triển khai ứng dụng trong thư mục mới NT106/Lab06_DeA theo tài liệu này. Đọc lại cả hai trang Đề A - LTMCB.pdf nếu có. Ưu tiên yêu cầu gốc và D1–D7. Kiểm tra thư mục trước khi tạo, giữ nguyên bài cũ. Viết code chạy được, build và test từng chặng. Bàn giao mã nguồn, hướng dẫn chạy nhiều máy, SQL đối chiếu, đặc tả xử lý xung đột và kết quả test thật. Phân biệt test tự động trên một máy với demo vật lý. Không tự tạo lịch sử Git thay thành viên. Nếu thiếu máy hoặc chưa thử rút mạng thật, ghi rõ phần chưa xác minh.

## 1. Đọc đề và chốt phạm vi

Trang 1 quy định 120 phút, nhóm tối đa 5, một chương trình chung. Client bắt buộc desktop C# .NET Windows Forms. Server tùy ngôn ngữ, có thể chạy console, bắt buộc kết nối CSDL thật. Tự viết socket TCP, không SignalR, gRPC, WebSocket có sẵn hay RPC sinh mã. AI được phép, không cần khai báo. Nộp link Git đủ mã nguồn, có commit thật của từng người, demo tại lớp và giải thích code. Nhóm chỉ một người commit bị chấm như một người. Theo trang 2, nộp bảng phân công sau demo, hết buổi thực hành không được sửa bài.

Demo trên các máy tính khác nhau cùng LAN, ít nhất hai client đồng thời. Chuẩn bị 4 máy để chạy trọn D6 với server, A, B, C riêng. A phải tắt card mạng hoặc rút dây thật. Một máy mở nhiều cửa sổ chỉ dùng kiểm thử sớm.

**Phương án đề xuất của nhóm** dưới đây là các lựa chọn kỹ thuật, đề không ấn định database, giao thức bản tin, cách đăng nhập, chính sách âm kho hay thời gian đồng bộ ngoài hai mốc D1, D2.

- Máy đang soạn có SDK 10.0.401, WindowsDesktop reference pack 10.0.12 và Microsoft.Data.Sqlite 10.0.12 trong cache NuGet. Chưa kiểm tra máy khác hay chạy restore. Chọn .NET 10, server console + SQLite file thật trên ổ cục bộ server. Mỗi client có SQLite riêng ở LocalApplicationData/Lab06_DeA/<chiNhanh>/client.db. Không dùng chung file qua LAN hoặc OneDrive. Nếu lớp yêu cầu hệ quản trị cụ thể, xác nhận trước khi đổi.
- Shared chứa DTO và cách đọc/ghi TCP. Server chứa xử lý phiên, giao dịch DB và đồng bộ. Client WinForms chứa giao diện, kho cục bộ và một worker đồng bộ. Tách logic đồng bộ khỏi Form để test không cần click. Không tốn giờ vào dashboard, phân quyền phức tạp hay CRUD ngoài đề.
- Đăng nhập đơn giản bằng tài khoản demo cấu hình ở server, gắn với chi nhánh. Máy mới phải online lần đầu. Sau khi đã có dữ liệu, cho mở lại kho đã lưu khi offline, giữ đúng chi nhánh và hàng chờ, xác thực lại trước khi gửi. Không dùng mật khẩu thật trên TCP demo.
- Form gồm địa chỉ IP/cổng, đăng nhập, tên chi nhánh, trạng thái mạng và số chờ riêng, lưới mã/tên/tồn, nút Nhập, Xuất, Sửa tồn, Đổi tên, lịch sử phiếu và nhật ký xung đột. D1 nhập 45 trực tiếp. Chọn SKU theo mã ổn định khi refresh. Không chặn UI trong lúc chờ mạng.

## 2. Ba quyết định phải giải thích được

**Tồn kho là tổng biến động.** Seed đúng một lần SKU-100, tên ban đầu “Bút bi”, tồn 50. Phiếu nhập +q, xuất −q, q nguyên dương. Sửa tồn 50 thành 45 lưu điều chỉnh −5 tính từ số đang hiển thị. Một thao tác một ID duy nhất. D3 tiếp nối D1, A thấy 40 khi offline, B thấy 42, server cộng hai phiếu vào 45 được 37. Không gửi cả dòng sản phẩm cũ lên ghi đè. Không suy ra tồn từ đồng hồ máy khách.

**Đổi tên có phiên bản riêng.** Gửi tên mới và BaseNameVersion lúc sửa. Nếu trùng phiên bản hiện tại, đổi tên và tăng NameVersion. Nếu phiên bản cũ và tên khác, giữ tên đã commit trên server, ghi cả hai tên, ID, chi nhánh, phiên bản và lý do vào DB, trả kết quả Conflict và hiện cảnh báo dễ thấy trên A, có lịch sử xem lại. Nếu tên đã giống nhau, trả thành công không đổi. Bán hàng không tăng NameVersion. Công bố luật trong README trước demo. Với nhiều lần sửa liên tiếp cùng máy, lưu ID lần sửa trước làm phụ thuộc hoặc giới hạn một đổi tên đang chờ trên mỗi SKU, vẫn cho nhập/xuất.

**Mạng có thể gửi lại, DB chỉ tính một lần.** Client sinh GUID khi lưu phiếu, giữ nguyên khi gửi lại. Server dùng khóa duy nhất và giao dịch để chặn cộng trùng. Mất kết nối sau commit trước khi nhận phản hồi là ca phải test. Không xóa hàng chờ dựa trên việc ghi thành công vào socket.

Ngoài đề, có thể cảnh báo khi xuất vượt tồn nhìn thấy. Nếu hai máy offline bán vượt tổng, đề chưa cho luật xử lý. Đề xuất giữ đủ phiếu, đánh dấu tồn âm cần đối soát, công bố giới hạn này. Không tự cắt về 0 hoặc bỏ phiếu.

## 3. Thiết kế tối thiểu có thể code ngay

**Server.db**

- Products(Sku PK, Name, Qty, NameVersion).
- Operations(Seq INTEGER PRIMARY KEY AUTOINCREMENT, OpId TEXT UNIQUE, Branch, Kind, Sku, Delta, NewName, BaseNameVersion, Status, ResultQty, ResultName, ResultNameVersion, CreatedUtc). Kind gồm IN, OUT, ADJUST, RENAME. Một dòng OUT hợp lệ chính là một phiếu xuất một SKU. Lưu kết quả bất biến để phát lại theo Seq.
- Conflicts(OpId PK, Sku, Branch, ProposedName, ServerName, BaseVersion, ServerVersion, Reason, CreatedUtc). Seed sản phẩm trong DB mới, không reset tồn khi restart.

**Client.db**

- BaseProducts là bản server đã nhận. LocalOps lưu OpId duy nhất, thứ tự tạo cục bộ, payload, trạng thái Pending/Done/Conflict, Seq nếu có. Meta lưu LastSeq, mã chi nhánh, cờ đã tải lần đầu. Lưu lịch sử và xung đột cần hiển thị trên đĩa.
- Tồn hiển thị = BaseProducts.Qty + tổng Delta còn Pending theo SKU. Sau khi transaction thêm LocalOps commit mới báo lưu thành công và cập nhật lưới. Không cộng thêm lần nữa vào BaseProducts khi bấm nút. Tên chờ có nhãn riêng.
- Dùng transaction ngắn, một luồng ghi hoặc khóa ghi ngắn cho từng DB. Không giữ khóa DB trong lúc đợi TCP. UI cập nhật qua BeginInvoke hoặc InvokeAsync. Tránh hai worker chạy song song khi nối lại.

**TCP và vòng đồng bộ đề xuất**

1. TcpListener nhận từng TcpClient, xử lý bất đồng bộ từng phiên. Một dòng JSON UTF-8 cho một yêu cầu hoặc phản hồi, kết thúc bằng LF, dùng cùng một reader suốt phiên. Một yêu cầu đang chờ mỗi kết nối, có RequestId. Không coi một lần Read là trọn gói. Xử lý EOF, timeout, JSON lỗi và đóng phiên lỗi. Server bind địa chỉ LAN hoặc 0.0.0.0, ví dụ cổng 5050. Client điền IPv4 LAN server.
2. LOGIN → SNAPSHOT lần đầu hoặc SYNC khi đã có cache. SNAPSHOT đọc toàn bộ Products, lịch sử liên quan và MAX(Seq) cùng một transaction nhất quán, đóng transaction trước khi gửi. Client lưu cả snapshot và mốc trong một transaction, rồi lấy thay đổi sau mốc. Nếu tải dở thì thử lại. Không ghi đè hàng chờ khi reconnect. SQLite WAL, không khóa cả server lúc C tải.
3. SYNC gửi LastSeq và tối đa một thao tác Pending đầu hàng, hoặc rỗng khi chỉ lấy thay đổi. Server tuần tự hóa ghi bằng một khóa ngắn. Trong transaction kiểm tra OpId trước khi xử lý. ID cũ cùng nội dung trả lại kết quả cũ, ID cũ khác nội dung báo lỗi. ID mới kiểm tra dữ liệu, áp dụng delta hoặc luật tên, lưu Operations cùng kết quả và Conflicts nếu có, commit rồi mới phản hồi. Lỗi DB rollback, client giữ phiếu. Dữ liệu sai phải báo rõ, tránh gửi lặp vô hạn.
4. Trả AckOpId cùng các Operations có Seq > LastSeq theo thứ tự tăng, gồm cả thao tác của chính máy gửi. Với kích thước lab lấy toàn bộ phần thiếu. Client áp lần lượt ResultQty, ResultName, ResultNameVersion vào BaseProducts, đối chiếu OpId để kết thúc Pending tương ứng, lưu cảnh báo và tiến LastSeq trong **cùng transaction**. Bỏ qua Seq đã áp. Chỉ bỏ phần cộng tạm khi đã áp dòng tương ứng. Không nhảy LastSeq tới ACK bỏ qua thay đổi của B. Nếu phản hồi mất, lần sau gửi lại ID cũ. Nếu dùng phân trang, đọc hết trang kể cả khi đã nhận ACK.
5. Khi rảnh SYNC mỗi 400–500 ms để B tự nhận thay đổi và làm heartbeat. Khi bấm lưu đánh thức worker ngay. Đặt hạn tổng cho mỗi lượt SYNC thông thường khoảng 1,5 giây, dùng cancellation và đóng socket treo. Nếu lỗi chuyển offline ngay, có watchdog sau 3 giây không có phản hồi hợp lệ. Thử nối lại mỗi giây, không tạo worker mới. Snapshot lớn dùng hạn riêng. Đo thực tế D1 ≤ 2 giây, D2 ≤ 5 giây, không dựa vào TcpClient.Connected hay biểu tượng mạng Windows.
6. D5 có thể gửi xong cả 20 phiếu trước khi kịp rút dây. Để dễ quan sát, cấu hình nhịp gửi 1 phiếu mỗi 200 ms khi xả hàng chờ, hiển thị số còn lại. Khi nối lại gửi ngay phiếu đầu. Đây là nhịp truyền thật, không giả trạng thái mất mạng. Nếu mạng phục hồi chậm, quan sát thời điểm bắt đầu truyền và ghi lại số thực gửi được.

Ví dụ A gửi khi B đã xuất 3 nhưng A chưa nhận thay đổi của B

    {"type":"SYNC","requestId":"r7","lastSeq":1,"op":{"opId":"11111111-1111-4111-8111-111111111111","kind":"OUT","sku":"SKU-100","delta":-5}}

Nếu Seq 2 của B có tồn 42 và Seq 3 của A có tồn 37, áp cả hai rồi mới vẽ lại. Khi đó không còn −5 chờ. Nếu chỉ nhận Seq 2 thì vẫn hiển thị 42 − 5 = 37.

## 4. Kịch bản tổng duyệt và chấm

Chạy liên tục trên cùng DB mới, không reset giữa các bước. A, B đăng nhập từ đầu với SKU-100 = 50, C chưa chạy. Để chắc chắn A thật sự mất mạng, kiểm tra không còn đường mạng thứ hai. Dùng đồng hồ đo từ thao tác thực. Đợi các máy hết chờ trước khi chuyển ca, trừ bước yêu cầu ngắt giữa chừng.

| Ca | Thao tác tại lớp | Bằng chứng cần thấy |
|---|---|---|
| D1 | A sửa tồn 50 → 45, không chạm B | B tự hiện 45 trong 2 giây, cả hai online |
| D2 | Tắt card/rút dây A, không bấm gì trong app | A báo offline trong 5 giây, lưới vẫn dùng được, B online |
| D3 | Giữ A offline, A xuất 5, B xuất 3, nối A | A tạm 40, B 42. Cuối cùng A/B/DB 37, đủ 2 phiếu và giải thích được phép cộng |
| D4 | Ngắt A, A đổi thành “But bi xanh”. B đổi thành “But bi xanh Thien Long”, chờ B được xác nhận rồi nối A | Cả hai giữ tên B. A hiện rõ tên đề xuất, tên được giữ và lý do. Mở nhật ký xung đột, tồn vẫn 37 |
| D5 | Ghi mốc Seq. Ngắt A, tạo 20 phiếu xuất riêng mỗi phiếu 1. Nối lại, sau khoảng 1 giây ngắt rồi nối, lặp chu kỳ ngắt–nối 3 lần. Cuối cùng để mạng ổn định | Đủ 20 ID mới, tổng xuất 20, không trùng, hàng chờ 0, A/B/DB còn 17. Đếm riêng đợt vì D3 đã có phiếu |
| D6 | C trên máy khác, DB cục bộ trống, đăng nhập. Trong khi tải, thử chọn SKU và xem lịch sử trên A/B | C tự tải, thấy 17 và tên sau D4, A/B vẫn thao tác được. Test riêng có phát sinh phiếu khi tải để kiểm tra bắt kịp |
| D7 | Ngắt A, tạo 5 phiếu, chọn xuất mỗi phiếu 1 cho dễ kiểm. Chờ UI báo đã lưu 5, dùng Task Manager kết thúc tiến trình. Mở lại khi còn offline rồi mới nối mạng | Khi mở lại còn 5 chờ, tồn tạm 12. Sau nối lại thêm đúng 5 phiếu, A/B/C/DB còn 12, chờ 0 |

Các mốc 17 và 12 giả định không thêm giao dịch khác. D7 đề chỉ quy định 5 phiếu. Nếu đổi số lượng thì tính lại. Nếu test riêng D3 từ tồn 50 sẽ ra 42, phải đưa về 45 trước ca này.

### SQL kiểm chứng trên đúng file server đang chạy

Ghi lại kết quả câu đầu trước D5, thay :moc bằng số đó hoặc bind tham số. Chạy lại với mốc mới trước D7. Không mở bản sao DB cũ. Có thể thêm lệnh đọc thống kê trong server console nếu máy không có SQLite CLI.

    SELECT COALESCE(MAX(Seq),0) AS moc FROM Operations;
    SELECT Sku, Name, Qty, NameVersion FROM Products WHERE Sku='SKU-100';
    SELECT COUNT(*) AS so_phieu, COUNT(DISTINCT OpId) AS so_id,
           SUM(-Delta) AS tong_xuat
    FROM Operations
    WHERE Seq > :moc AND Branch='A' AND Kind='OUT'
      AND Sku='SKU-100' AND Status='Applied';
    SELECT OpId, ProposedName, ServerName, Reason FROM Conflicts ORDER BY CreatedUtc DESC;

D5 mong đợi 20/20/20, D7 theo kịch bản là 5/5/5. Đối chiếu thêm danh sách ID từ LocalOps của A với Operations server. COUNT DISTINCT đơn thuần không phát hiện lỗi client tự tạo ID mới mỗi lần retry nếu không so tổng số phiếu.

## 5. Chia việc và thời gian 120 phút

Đây là dự toán cho 5 người làm song song, cần tích hợp sớm. Nếu một model làm tuần tự, ưu tiên đường đi hoàn chỉnh từ bấm Xuất đến DB, phản hồi rồi cập nhật B trước khi làm đẹp.

| Người | Phần sở hữu | Tự kiểm và giải thích |
|---|---|---|
| 1 | Shared, TCP server, phiên, tích hợp | Tách bản tin, hai client đồng thời, mất kết nối |
| 2 | Server SQLite, seed, áp thao tác, truy vấn | Trùng ID, rollback, phiên bản tên, snapshot |
| 3 | Client SQLite và worker | Offline, retry, xóa chờ đúng lúc, restart |
| 4 | WinForms và đăng nhập | Đủ nút, trạng thái, lịch sử, cảnh báo, UI không treo |
| 5 | Client TCP, test tích hợp, đóng gói và hướng dẫn LAN | Timeout, test mất ACK, SQL, đo D1/D2, máy C |

- 0–10 phút chốt DTO, schema, tên trạng thái, IP/cổng, Git, thử restore và kết nối LAN. Chốt ngay ai có máy C.
- 10–35 phút dựng song song các phần, có server seed, LOGIN/SNAPSHOT, lưới và lưu phiếu cục bộ. Từng người commit phần thật.
- 35–60 phút tích hợp SYNC, cập nhật B, rút mạng A, chạy D1–D3. Không đợi đủ UI mới ghép.
- 60–85 phút hoàn tất D4, D5, D7, test trùng ID và mất ACK. Kiểm D6 trên dữ liệu trống.
- 85–105 phút build Release, đưa sang máy khác, kiểm tra runtime, địa chỉ LAN và quyền nhận kết nối đúng cổng trên mạng lớp. Tổng duyệt D1–D7, kiểm SQL.
- 105–120 phút dự phòng sửa lỗi, chạy lại ca lỗi, đối chiếu commit, README, bảng phân công và link repo. Giữ đủ thời gian demo theo lịch giảng viên.

### Điều kiện trước khi báo hoàn thành

- Build sạch từ mã nguồn. Ghi rõ lệnh restore/build/test/publish và đường dẫn DB thật. Máy thiếu runtime có thể dùng bản self-contained đúng kiến trúc nếu đủ gói và thời gian. Không commit bin, obj, DB chạy thử hoặc thông tin đăng nhập cá nhân.
- Test tự động ít nhất gồm gửi cùng OpId hai lần, commit xong ngắt trước ACK rồi gửi lại, hai delta khác ID, hai rename cùng phiên bản, mở lại cache có pending, snapshot rồi bắt kịp thay đổi. Kiểm tra màn hình không nhân đôi số khi phản hồi về.
- Dùng bộ dữ liệu demo mới tách khỏi dữ liệu test trên tất cả máy. Không xóa DB còn phiếu chờ. Không chạy reset tự động khi server khởi động.
- Báo kết quả theo từng D1–D7, kèm số đo, số phiếu và tồn thực tế nếu đã chạy. Ghi “chưa thử trên LAN” ở ca chưa có bằng chứng. Không coi build thành công là hoàn tất demo.
