# NT106 · Lab 6 · Đề A — Kho hàng ngoại tuyến

Client C# WinForms .NET 10, server C# console, SQLite trên từng máy và giao thức JSON tự viết trên TCP. Một lượt demo đầy đủ dùng server và ba máy Windows A/B/C trong cùng LAN.

## Chạy bản Release trên LAN

Tải ZIP ở [GitHub Releases](https://github.com/quockhang797/Lab06_Gr08/releases), giải nén rồi mở thư mục `Server` hoặc `Client`. Với bản ZIP, chạy `Server.exe` hoặc `Client.exe` trực tiếp trong thư mục tương ứng. Các đường dẫn `artifacts/publish` bên dưới áp dụng khi tự build từ mã nguồn.

1. Cài **.NET Desktop Runtime 10 x64** trên máy Windows x64 chạy client. Máy server Windows có thể dùng .NET Runtime 10 x64 hoặc Desktop Runtime 10 x64. Giải nén và sao chép nguyên thư mục Server hoặc Client tương ứng, gồm DLL và thư mục runtimes. Bên dưới giả sử đang ở gốc mã nguồn và đã có thư mục phát hành trong artifacts.
2. Trên server dùng PowerShell. Chọn tên DB mới cho mỗi lượt tổng duyệt. Thư mục DB được tạo tự động trên ổ cục bộ.

       $db = Join-Path $env:LOCALAPPDATA 'Lab06_DeA\demo-01.db'
       .\artifacts\publish\Server\Server.exe $db 5050

3. Dùng ipconfig lấy IPv4 của card LAN đang dùng trên máy server. Cho phép TCP 5050 đi vào trong mạng LAN theo cấu hình của lớp. Kiểm từ máy khách với lệnh bên dưới, thay IPv4 bằng địa chỉ thực tế của server. Nếu khác subnet hoặc mạng Wi-Fi cô lập các máy khách, dùng LAN cho phép các máy nhìn thấy nhau.

       Test-NetConnection 192.168.1.20 -Port 5050

4. Mở Client.exe trên A và B. Có thể đặt tên hồ sơ cho lượt demo bằng đối số, ví dụ .\Client.exe demo01 trong thư mục chứa chương trình. A, B và C dùng cùng tên hồ sơ trên các máy riêng. Nhập IPv4 server, cổng 5050 và tài khoản A / lab-a, B / lab-b hoặc C / lab-c. Chờ bảng hiện SKU-100 với tồn 50 trên A và B. Để C chưa mở cho đến D6.
5. Khi mở lại trong D7, chạy đúng hồ sơ demo và nhập lại cùng IP, cổng, chi nhánh, mật khẩu. Kho đã tải sẽ mở được offline. Client kết nối lại tự động sau khi bật mạng. Nút **Đổi kết nối** dùng để nhập lại địa chỉ hoặc tài khoản.

Server mặc định nghe 0.0.0.0:5050. Có thể truyền thêm đường dẫn accounts.json ở đối số thứ ba, dạng {"A":"lab-a","B":"lab-b","C":"lab-c"}, và IPv4 bind ở đối số thứ tư. Mật khẩu demo đi qua TCP trong LAN dưới dạng văn bản. Chỉ dùng tài khoản thử nghiệm.

Client lưu DB trong %LOCALAPPDATA%\Lab06_DeA\clients\<hồ sơ>\<mã địa chỉ và chi nhánh>\client.db. Giữ nguyên địa chỉ nhập trong cả lượt và mở một client trên mỗi hồ sơ/chi nhánh. Dùng DB server mới cùng tên hồ sơ client mới khi tổng duyệt lại. CSDL server có mã nhận diện để client phát hiện đổi DB và giữ phiếu chờ trong hồ sơ cũ.

## Tổng duyệt D1–D7

Dùng một DB xuyên suốt. Chuẩn bị đồng hồ và kết quả truy vấn. D1 và D2 cần bấm giờ trên máy thật. A, B và server chạy trên các máy riêng. Đảm bảo A chỉ có một đường mạng khả dụng trước khi ngắt.

| Ca | Thao tác | Kết quả cần nhìn thấy |
|---|---|---|
| D1 | Trên A chọn SKU-100, **Sửa tồn**, nhập 45. Để nguyên B. | B tự hiện 45 trong tối đa 2 giây. Cả hai báo trực tuyến. |
| D2 | Rút dây hoặc tắt card mạng thật của A từ Windows. | A tự báo ngoại tuyến trong tối đa 5 giây, nút thao tác vẫn dùng được và B vẫn online. |
| D3 | A đang offline chọn **Xuất hàng**, nhập 5. B xuất 3. Sau đó nối mạng A. | Trước khi nối, A hiện 40, B hiện 42. Sau khi đồng bộ A/B/DB hiện 37. |
| D4 | Ngắt mạng A, A **Đổi tên** thành But bi xanh. B đổi thành But bi xanh Thien Long, chờ hàng chờ B về 0, sau đó nối A. | Cả hai hiện tên đã lưu của B. A thấy đề xuất, tên được giữ và lý do. **Nhật ký xung đột** và CSDL đều có bản ghi. Tồn vẫn 37. |
| D5 | Lấy mốc Seq trước ca. Ngắt A và tạo riêng 20 phiếu **Xuất hàng**, mỗi phiếu 1. Nối lại, sau khoảng 1 giây ngắt rồi nối lại. Lặp chu kỳ ngắt–nối 3 lần, sau đó để mạng ổn định. | Kiểm 20 phiếu, 20 mã và tổng xuất 20 sau mốc. A hết chờ. A/B/DB hiện 17. Nhịp gửi thật cách nhau 200 ms, quan sát để nhận ra đợt xả hàng chờ đã bắt đầu. |
| D6 | C mở trên máy thứ tư bằng hồ sơ chưa từng sử dụng, đăng nhập. Trong lúc C tải, A/B vẫn có thể xem lịch sử và thao tác. | C tự hiện tồn 17, tên sau D4 và lịch sử. Nếu phát sinh giao dịch mới thì đối chiếu tồn mới trên cả ba máy. |
| D7 | Lấy mốc mới. Ngắt A, tạo 5 phiếu xuất 1. Khi A hiện 5 chờ, vào Task Manager kết thúc Client.exe của A. Mở lại bằng đúng hồ sơ khi A còn offline, rồi mới bật mạng. | Sau mở lại vẫn thấy 5 chờ. Sau khi nối lại, kiểm 5 phiếu, 5 mã, tổng xuất 5. A hết chờ. A/B/C/DB hiện 12. |

Các mốc 17 và 12 giả định trong lượt demo chỉ có các giao dịch trong bảng. D7 đề yêu cầu 5 phiếu, kịch bản trên chọn mỗi phiếu 1 để dễ đối chiếu.

### Kiểm ngay trên CSDL server

Từ một PowerShell khác trên máy server, dùng **đúng đường dẫn DB** in trong cửa sổ đang chạy. Mốc 0 dùng để đọc Seq hiện tại trước ca. Sau ca, thay 6 trong ví dụ bằng mốc đã ghi. Hai câu lệnh đều chỉ đọc.

    $db = Join-Path $env:LOCALAPPDATA 'Lab06_DeA\demo-01.db'
    .\artifacts\publish\Server\Server.exe --inspect $db 0
    .\artifacts\publish\Server\Server.exe --inspect $db 6

File verify.sql có cả truy vấn số lượng và danh sách ID để giảng viên đối chiếu. Trong SQLite CLI có thể dùng .parameter set :moc 6 trước khi chạy với mốc thực tế. D5 phải thấy 20/20/20 và D7 là 5/5/5.

## Giải thích khi vấn đáp

- **Vì sao ra 37**. D1 lưu điều chỉnh −5, tồn gốc D3 là 45. A và B gửi hai biến động −5, −3 có hai mã khác nhau. Server cộng cả hai vào tồn hiện hành trong giao dịch SQLite, ra 37 dù thứ tự gửi thay đổi.
- **Vì sao ngắt giữa lúc gửi vẫn giữ đúng số phiếu**. Bấm lưu tạo GUID và ghi SQLite cục bộ trước khi vẽ lại. Khi mạng trở lại, worker lấy phiếu đầu. Server kiểm OpId và ghi số tồn cùng lịch sử trong một transaction. Nếu đã commit nhưng A chưa nhận phản hồi, A vẫn gửi lại cùng ID. Server không áp delta lần thứ hai. A cập nhật bản gốc, mốc Seq và trạng thái phiếu trong cùng một transaction trước khi bỏ delta tạm.
- **Luật đổi tên**. Gửi kèm phiên bản tên lúc người dùng mở hộp sửa. Tên trùng hiện tại được chấp nhận và giữ nguyên phiên bản. Tên khác với phiên bản cũ tạo xung đột, giữ tên đã commit trên server, lưu cả hai tên và hiện lý do. Nhập/xuất không tăng phiên bản tên. Mỗi SKU có tối đa một lần đổi tên chờ trên một máy.
- **Máy mới tải thế nào**. Server đọc sản phẩm và lịch sử đến một mốc trong một transaction đọc nhất quán. Client lưu snapshot nguyên khối. SYNC kế tiếp đọc thay đổi sau mốc. SQLite WAL cho phép A/B tiếp tục ghi khi C đang đọc.
- **Nhận biết mất mạng**. Worker thăm dò TCP mỗi 400 ms lúc rảnh. Một lượt thông thường có hạn 1,5 giây, kết nối lại sau 1 giây. Khi nhà mạng ngắt giữa chừng, đọc hoặc ghi lỗi hay hết hạn sẽ chuyển trạng thái. Worker tách khỏi UI.
- **Giới hạn bài lab**. Nếu hai chi nhánh cùng xuất khi offline và vượt tổng tồn, cả hai phiếu vẫn được giữ, tồn âm hiện màu đỏ để đối soát. Snapshot và lịch sử dành cho dữ liệu quy mô lab.

## Build và kiểm thử

Chạy từ gốc dự án với SDK .NET 10 trên Windows.

    dotnet restore Lab06_DeA.slnx
    dotnet build Lab06_DeA.slnx -c Release --no-restore
    dotnet run --project Checks -c Release --no-build
    dotnet publish Server -c Release -o artifacts/publish/Server
    dotnet publish Client -c Release -o artifacts/publish/Client

Checks tạo riêng DB và phiên TCP loopback. Công cụ chạy luồng tồn kho, thử gửi lại khi DB server đã commit mà DB client chưa có ACK, kiểm đúng tập ID từ SQLite, tải snapshot và buộc kết thúc tiến trình con thực để kiểm tra hàng chờ trên đĩa. Kết quả môi trường hiện tại ở [TEST_RESULTS.md](TEST_RESULTS.md).

Khi nộp bài, đưa mã nguồn lên một Git repository và giữ commit thật của từng thành viên. Nộp bảng phân công sau demo theo đề.
