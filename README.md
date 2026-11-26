# Cyclone Nest2D

Cyclone Nest2D là ứng dụng desktop Windows để bố trí chi tiết tấm kim loại từ DXF, chỉnh bản xếp và xuất DXF gia công hoặc báo cáo PDF.

## Xem trước và cài đặt

| Việc cần làm | Cách thực hiện |
| --- | --- |
| Xem bản đang phát triển | Trên Windows có .NET 10 SDK, mở `Preview UI.cmd`. Script biên dịch và chạy bản Debug từ mã nguồn hiện tại. Đóng và mở lại sau mỗi lần sửa mã. |
| Tạo bộ cài | Chạy `Package Project.cmd`. Script lấy phiên bản từ project Desktop, cài WiX 6.0.2 nếu cần rồi tạo `artifacts/installer/CycloneNest2D-<phiên-bản>-win-x64.msi`. Lần đầu tải công cụ và gói phụ thuộc cần kết nối mạng. |
| Cài mới hoặc nâng cấp | Đóng Cyclone Nest2D rồi mở MSI Windows x64 bằng quyền quản trị. Gói chứa .NET Desktop Runtime, cài vào Program Files và tạo lối mở trong Start. Khi cài phiên bản cao hơn, Windows Installer tự thay bản MSI hiện có. Bản MSI mới đóng gói cùng phiên bản cũng có thể thay bản cũ cùng số phiên bản. |
| Gỡ ứng dụng | Mở **Cài đặt Windows → Ứng dụng → Ứng dụng đã cài đặt → Cyclone Nest2D → Gỡ cài đặt**. Windows Installer gỡ chương trình và lối mở do MSI tạo. Dự án và thiết lập cá nhân vẫn nằm ở thư mục của người dùng. |

MSI 1.0.13 hiện chưa ký số.

### Phát hành bộ cài trên GitHub

1. Trước mỗi bản phát hành mới, cập nhật `Version` và `AssemblyInformationalVersion` trong `src/CycloneNest2D.Desktop/CycloneNest2D.Desktop.csproj`, cùng số phiên bản và ngày kỳ vọng trong `UiCoreRegressionTests.cs`. Dùng cùng số cho MSI và tag Git, ví dụ MSI `1.0.14` đi với tag `v1.0.14`.
2. Build Release, chạy các kiểm thử và thử bộ cài trên Windows x64. Kiểm tra cả cài mới, nâng cấp từ phiên bản nội bộ đang dùng và gỡ cài đặt.
3. Commit và đẩy đúng mã nguồn đã kiểm tra lên GitHub. Từ bản mã nguồn đó, chạy `Package Project.cmd` để tạo MSI.
4. Trong repository, vào **Releases → Draft a new release**, chọn tag trỏ tới commit đã kiểm tra, điền phần thay đổi và đính kèm file MSI từ `artifacts/installer`. Chọn **Save draft** để lưu nháp hoặc **Publish release** khi sẵn sàng phân phối. [Hướng dẫn của GitHub](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository)

### Nhập bản vẽ DXF tổng

Trong **Chi tiết → Nhập DXF tổng**, chọn bản vẽ có nhiều chi tiết tách rời và cụm chữ đặt dưới từng hình. Mỗi cụm cần bốn trường `PART NUMBER`, `SỐ LƯỢNG`, `ĐỘ DÀY` và `VẬT LIỆU`, ngăn tên trường với giá trị bằng dấu hai chấm. Có thể dùng chữ không dấu, đổi thứ tự dòng và dùng dấu phẩy hoặc dấu chấm cho độ dày.

Chọn một dòng để xem riêng chi tiết vừa khung. Nút **Xem toàn cảnh** mở bản vẽ tổng trong cửa sổ phóng to; có thể thu nhỏ hoặc thay đổi kích thước cửa sổ. Có thể đổi số hình, sửa thông tin và đánh dấu các dòng muốn nhập. Các dòng thiếu nhãn, ghép chưa rõ hoặc có biên dạng cần kiểm tra sẽ cần chọn thủ công. Hình rời chưa có nhãn vẫn có số hình để đối chiếu. Lớp `GBV_Label` mặc định **Not Cut** và `IV_MARK_THROUGH` mặc định **Attach**; có thể sửa lại ở tab Chi tiết.

Khi xác nhận, mỗi hình được ghi thành một DXF riêng trong thư mục `<tên dự án>.data/DXF`. Mở thư mục nguồn và quét lại sẽ làm việc với DXF đã tách. Tên dòng, số lượng, độ dày và vật liệu được lưu trong dự án. Lưu dự án sau khi nhập.

## Dự án và cấu hình

- Ứng dụng mở ở chế độ phóng to. Để vào **Tổng quan**, hãy **Mở dự án cũ** hoặc **Tạo dự án mới** thành công. Nếu hủy chọn tệp hoặc hủy tạo dự án, ứng dụng trở về cửa sổ chào. Đóng cửa sổ chào sẽ thoát ứng dụng. Các dự án từng mở hoặc lưu xuất hiện trong **Dự án gần đây** trên máy đó.
- Khi tạo dự án, nhập tên và đường dẫn lưu. Nút **Chọn…** mở thư mục, còn **Xác nhận** tạo dự án. Màn hình phía sau được làm mờ trong khi chọn file mở hoặc thư mục lưu.
- Nút **+** bên trái chữ **Nhóm** tạo nhóm vật liệu. Mỗi nhóm có danh sách chi tiết, thiết lập và kết quả nesting riêng. **Ctrl+S** mở hộp xác nhận trước khi lưu.
- Thanh tiêu đề hiển thị giờ, phút, giây và ngày theo máy Windows, ngay bên trái nút đổi giao diện.
- Giao diện Cobalt & Mint có chế độ sáng và tối. Khi Windows bật hiệu ứng động, ứng dụng dùng chuyển cảnh ngắn khi đổi tab, mở hộp thoại và hiển thị thông báo.
- Sao chép cả file `.nest2d`, thư mục `<tên dự án>.data` và các DXF nguồn khi chuyển dự án. Các tham chiếu tương đối đến DXF phải tiếp tục trỏ đến đúng file.
- Vào **Thiết lập → Chia sẻ cấu hình** để xuất hoặc nhập file JSON chứa thông số nesting, danh mục khổ tấm, giao diện sáng/tối, căn cột và tùy chọn xem PDF. Dự án, bản vẽ nguồn và danh sách dự án gần đây được lưu riêng.

## Chuẩn bị và nhập DXF

- Chuẩn bị một file DXF ASCII cho mỗi mã chi tiết. Ví dụ `T2.5_Q8_SS400_CAP.dxf` khai báo độ dày 2,5 mm, số lượng 8 và vật liệu SS400. Có thể dùng dấu chấm hoặc phẩy cho độ dày. Hậu tố `_x8` đặt số lượng khi tên thiếu trường `Q`, còn `_norot` khóa xoay.
- Vật liệu được đối chiếu với danh mục **Sheets** theo tên, bỏ qua khác biệt hoa thường. Ứng dụng ưu tiên khổ có diện tích nhỏ nhất đáp ứng vật liệu, độ dày, kích thước và lề. Chọn khổ thủ công nếu danh mục chưa có khổ phù hợp.
- Trong **Chi tiết**, bấm **Thêm DXF**, **Thêm thư mục** hoặc kéo file vào cửa sổ. Hàng có biên hở hoặc file lỗi được đánh dấu. Từ menu chuột phải có thể mở file gốc hoặc thư mục chứa file. Sau khi sửa, chọn hàng và bấm **Quét lại DXF**.
- Tên DXF hiển thị được rút gọn từ đoạn `_Default_…`. Rê chuột lên tên để xem tên đầy đủ và tên file gốc.
- Đơn vị được đọc từ `$INSUNITS`. Khi thiếu, ứng dụng giả định mm và hiện cảnh báo. Một file tối đa 32 MiB. Các giới hạn chi tiết về DXF và nesting nằm trong [hướng dẫn kiến trúc](PROJECT_GUIDE.md).

### Chọn layer cho mỗi chi tiết

| Trạng thái | Nesting và PDF | DXF gia công |
| --- | --- | --- |
| **Cut** | Tạo biên cắt dùng để xếp và vẽ báo cáo. | Xuất sang layer **Cut**. |
| **Attach** | Đi theo chi tiết khi di chuyển, xoay hoặc lật. Biên xếp và PDF chỉ lấy đường Cut. | Xuất đường và chữ đánh dấu đủ điều kiện sang layer **Mark**. |
| **Not Cut** | Bỏ qua trong biên xếp và PDF. | Bỏ qua khi xuất. |

Số thứ tự nằm bên trái tên layer. Chọn trạng thái bằng danh sách bên phải. Khi chọn nhiều dòng, bảng Layer DXF gộp các layer cùng tên và cho biết bao nhiêu chi tiết có layer đó. “Khác nhau” cho biết các chi tiết đang dùng trạng thái khác nhau. Đổi trạng thái sẽ áp dụng cho các dòng đã chọn có layer tương ứng. Dòng DXF lỗi có nền đỏ nhạt. Mỗi chi tiết DXF cần ít nhất một biên cắt kín hợp lệ. Layer chứa `OUTER_PROFILE` được ưu tiên xác định kích thước. Các tên chứa `BEND`, `CENTER`, `TANGENT`, `DIM`, `TEXT`, `NOTE` và các tên kỹ thuật tương tự thường mặc định là **Not Cut**.

## Xếp và chỉnh bản xếp

1. Trong **Chi tiết**, chọn các dòng cần xếp rồi bấm **Chạy Nesting** hoặc **F5**. Để xếp toàn bộ danh sách, dùng **Chọn tất cả** trước. Mỗi lượt lấy số bản còn thiếu của các dòng đã chọn và thêm tấm mới vào kết quả.
2. Cột **Số lượng** hiện số bản đã xếp trên tổng cần xếp, ví dụ `3/8`. Có thể đổi tổng nếu tổng mới ít nhất bằng số đã xếp. **Lật hình** áp dụng cho từng dòng trước khi xếp.
3. Khi xóa dòng hoặc sửa thuộc tính của chi tiết đã xếp, hộp xác nhận liệt kê các bản xếp bị ảnh hưởng. Sau khi xác nhận, tất cả bản sao của chi tiết đó được gỡ khỏi các tấm liên quan và vị trí các chi tiết khác được giữ nguyên.
4. Trong **Nesting**, kéo chi tiết để đặt hoặc dời. Dùng **R** để xoay, **M** để lật và **Delete** để xóa vị trí đã chọn. Phím mũi tên đẩy cả vùng chọn đến vật cản đầu tiên hoặc lề tấm. **Shift + mũi tên** dịch đúng 1 mm khi cả quãng đường đủ trống. **Ctrl+Z** hoàn tác và **Ctrl+Y** làm lại chỉnh sửa bản xếp trong phiên hiện tại, tối đa 30 bước.
5. Nhấp chuột phải trong **Kết quả Nesting** và chọn **Thêm tấm thủ công**. Hộp chọn hiển thị các khổ trong danh mục phù hợp với vật liệu, độ dày và kích thước của chi tiết còn cần xếp.

Tấm đã xếp giữ lề và khe hở tại thời điểm tạo. Thay đổi trong **Thiết lập** áp dụng cho các tấm được tạo sau đó.

## Xuất kết quả

- **DXF** xuất một file cho mỗi mẫu tấm của nhóm vật liệu và độ dày được chọn. Mặc định dùng tên **Cut** và **Mark**, có thể đổi trong hộp xuất. Khung tấm, nhãn tự sinh và thống kê ở phần xem trước hoặc PDF. Micro-joint và xử lý cạnh chung áp dụng cho đường **Cut**.
- **PDF** gồm sơ đồ tấm với biên cắt, thông tin vật liệu và danh mục chi tiết. Có thể chọn hướng trang, số báo cáo trên mỗi trang và kiểu nhãn.
- Mẫu có tấm đã chỉnh sửa được đánh dấu đỏ. Khi xuất DXF hoặc PDF trong phạm vi có tấm như vậy, ứng dụng liệt kê tên mẫu và hỏi xác nhận. Kết quả stale, DXF nguồn đã thay đổi hoặc placement vi phạm hình học vẫn cần xử lý trước khi xuất.

## Mã nguồn và kiểm tra

| Đường dẫn | Nội dung |
| --- | --- |
| `src/CycloneNest2D.Core` | DXF, hình học, nesting, validator, bộ ghi DXF |
| `src/CycloneNest2D.UI.Core` | Quy trình nghiệp vụ, ViewModel, dự án, cấu hình nesting, lịch sử bản xếp |
| `src/CycloneNest2D.Desktop` | WPF cho Windows, xem trước, hộp thoại, báo cáo PDF |
| `tests/CycloneNest2D.Tests` | Kiểm thử lõi bằng xUnit |
| `tests/CycloneNest2D.UI.Tests` | Kiểm thử nghiệp vụ UI Core, lưu/mở và kiểm tra tĩnh XAML |
| `tests/CycloneNest2D.Performance` | Benchmark nesting và đầu ra JSON/CSV |
| `installer` | Script và định nghĩa WiX cho MSI Windows x64 |

```powershell
dotnet build CycloneNest2D.sln -c Release
dotnet test CycloneNest2D.sln -c Release
dotnet test CycloneNest2D.sln -c Release --filter 'Domain!=XamlRegression'
```

Lệnh cuối chạy hồi quy nghiệp vụ và hình học, bỏ nhóm kiểm tra tĩnh XAML. Các lệnh trên không mở ứng dụng. Xem thêm [kiến trúc dự án](PROJECT_GUIDE.md), [quy tắc phát triển](DEVELOPMENT_RULES.md) và [checklist phát hành](PRODUCTION_RELEASE_CHECKLIST.md).
