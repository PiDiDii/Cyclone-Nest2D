# Cyclone Nest2D

Cyclone Nest2D là ứng dụng desktop WPF trên Windows để nhập chi tiết DXF/DWG, bố trí chi tiết lên tấm, chỉnh bản xếp và xuất DXF gia công hoặc PDF. Phiên bản **1.0.52** cập nhật ngày **19/12/2026**.

Phần mềm dùng nội bộ. Xem [LICENSE.txt](LICENSE.txt) về bản quyền và phạm vi sử dụng.

Khe hở là khoảng cách tối thiểu giữa hai biên cắt. Từ bản 1.0.52, phần mềm dồn chi tiết sau khi xếp để giảm phần dư do lưới. Với sơ đồ cũ, hãy kiểm tra hoặc xếp lại trước khi xuất DXF.

## Bắt đầu nhanh

### Cài ứng dụng

Mở file `CycloneNest2D-<phiên-bản>-win-x64-Setup.msi` trong `artifacts\installer` để cài. Bộ cài tự chứa .NET Desktop Runtime và tạo lối mở ứng dụng trong Start. Bộ cài hiện chưa ký số; chỉ cài gói lấy từ nguồn tin cậy.

### Làm việc với bản vẽ

1. Mở Cyclone Nest2D từ Start. Tạo dự án mới hoặc mở tệp `.nest2d`.
2. Trong tab **Chi tiết**, thêm một tệp DXF/DWG, kéo thả nhiều tệp, chọn thư mục chứa cả hai định dạng hoặc nhập bản vẽ tổng. Kiểm tra vật liệu, độ dày và các layer Cut/Attach/Not Cut.
3. Chọn các chi tiết cần xếp và bấm **AutoNest** hoặc **F5**. Chọn khổ tấm, lề, khe hở và chế độ tìm kiếm.
4. Kiểm tra kết quả, số lượng chưa xếp và cảnh báo. Trong tab **Nesting**, có thể kéo, xoay (**R**), lật (**M**), xóa (**Delete**) hoặc hoàn tác (**Ctrl+Z**) bản xếp.
5. Lưu bằng **Ctrl+S**. Từ **Xuất…**, chọn DXF gia công hoặc PDF và kiểm tra phạm vi trước khi ghi tệp.

Muốn mở bản đang phát triển thay vì cài đặt, trên Windows có .NET 10 SDK hãy chạy `Preview UI.cmd`.

## Luồng xử lý

Luồng ứng dụng đi từ chọn DXF/DWG và cấu hình dự án, nhập thành `PartItem`, kiểm tra biên dạng/vật liệu/độ dày/khổ tấm, chạy nesting ở tác vụ nền, xác minh kết quả, rồi lưu workspace hoặc xuất DXF/PDF. Kết quả chưa xếp hết, lỗi biên dạng và hết thời gian được báo để người dùng xem xét; không được hiểu là đã xếp đủ.

Xem [sơ đồ luồng xử lý dự án](.archify/workflow-cyclone-nest2d-20261208-112556/workflow-cyclone-nest2d.html) và [hướng dẫn kiến trúc](PROJECT_GUIDE.md) để biết các bước và ranh giới giữa Desktop, UI Core, Core và tệp cục bộ.

## Lọc danh sách và ưu tiên xếp

- Tìm nhanh theo tên, vật liệu hoặc ghi chú. Bấm tiêu đề cột để kết hợp bộ lọc tên, vật liệu và độ dày, khoảng rộng/cao, tiến độ xếp, ưu tiên, trạng thái lật hoặc ghi chú và lỗi. Dùng **Xóa lọc cột** hoặc **Xóa bộ lọc** để xem lại các dòng.
- Trong bộ lọc ở tiêu đề cột, chọn **Tăng dần**, **Giảm dần** hoặc **Bỏ sắp xếp**. Cột Số lượng sắp theo tổng số cần xếp. Mã T2 đứng trước T10 khi tăng dần. Xóa lọc giữ cách sắp xếp hiện tại. Thứ tự hiển thị độc lập với ưu tiên AutoNest và thứ tự lưu dự án.
- **Chọn tất cả** chỉ chọn các dòng đang hiện. **AutoNest** và **Xóa dòng** áp dụng cho các dòng được chọn trong kết quả lọc.
- Đặt **Ưu tiên** từng dòng hoặc chọn nhiều dòng và bấm chuột phải để đặt cùng mức. Trong cùng nhóm vật liệu và độ dày, AutoNest xếp từ mức **5** xuống **1** và tận dụng chỗ trống còn lại cho các chi tiết phù hợp. Mức mặc định của chi tiết mới và dự án cũ là **3**. Đổi ưu tiên giữ nguyên các chi tiết đã xếp và áp dụng khi xếp phần còn thiếu.

## Chuẩn bị và nhập DXF/DWG

### Bản vẽ chi tiết

- Dùng DXF ASCII hoặc DWG 2D có biên Cut kín. Ứng dụng quy đổi đơn vị bản vẽ về mm. Nếu chưa khai báo đơn vị, hãy xem cảnh báo và kiểm tra lại kích thước.
- Với DWG, đặt hình cần cắt trong Model Space. Hãy chuyển hình 3D, đối tượng đặc thù, block bị cắt hoặc tham chiếu ngoài thành các đường 2D trong CAD trước khi nhập. Đọc và **Quét lại nguồn** giữ nguyên tệp gốc.
- Tên có thể mang metadata: `T2.5_Q8_SS400_CAP.dxf` nghĩa là dày 2,5 mm, số lượng 8, vật liệu SS400. Hỗ trợ dấu phẩy cho độ dày, hậu tố `_x8` để đặt số lượng và `_norot` để khóa xoay.
- Layer **Cut** quyết định biên dạng xếp và xuất cắt; **Attach** đi theo chi tiết và xuất sang Mark; **Not Cut** bị loại khỏi gia công. Layer `OUTER_PROFILE` được ưu tiên làm khung kích thước. Các layer ghi chú/kỹ thuật thường mặc định không cắt.
- Giới hạn đọc hiện tại là 32 MiB mỗi tệp DXF/DWG. File thiếu biên Cut hợp lệ, sai cấu trúc hoặc vượt giới hạn cần được sửa ở CAD trước khi nhập.

### Bản vẽ tổng

Trong **Chi tiết → Nhập DXF/DWG tổng**, ứng dụng đọc nhãn từ layer `DXF_INFO` màu xanh lá (ACI 3 hoặc RGB xanh lá).

- Với nhãn riêng cho từng hình, ghi đủ `PART NUMBER`, `SO LUONG`, `DO DAY` và `VAT LIEU` theo dạng `TÊN: giá trị`.
- Với nhãn `mã - số lượng` trong hình, đặt `DO DAY` và `VAT LIEU` bên trái hàng. Nếu cả bản vẽ dùng chung vật liệu và độ dày, chỉ cần ghi một lần bên trái hàng trên cùng. Khi có nhiều tiêu đề, ứng dụng chỉ gán thông tin cho hàng ghép được với đúng một tiêu đề.

Ứng dụng không yêu cầu hay kiểm tra mã khắc. Chữ và nét thuộc `TEXT_MARK` hoặc `IV_MARK_THROUGH` đi theo chi tiết ở chế độ **Attach**. Cảnh báo nhãn nằm ngoài biên dạng áp dụng cho nhãn nhập liệu trên `DXF_INFO`.

Cửa sổ đối chiếu khoanh đỏ nơi cần kiểm tra. Chọn **Phóng tới vị trí** để xem gần hoặc **Vị trí tiếp** khi có nhiều điểm. Nhấp đúp để vừa khung. Tọa độ trên chi tiết tính từ góc dưới trái của khung bao. Khi sửa tên, số lượng, độ dày hoặc vật liệu, bảng cập nhật kết quả kiểm tra và giữ nguyên các ô chọn nhập.

Với hai nét cắt thẳng trùng nhau, ứng dụng chỉ bỏ nét thừa trong bản tách khi xác định được nét liên tục và kiểm tra lại thành công biên ngoài, số vòng và diện tích. Vị trí đó vẫn được khoanh đỏ kèm cảnh báo. Nếu đầu biên thực sự hở, hãy kiểm tra và sửa trong CAD.

Ở cửa sổ đối chiếu, chọn dòng để xem hình được ghép, sửa thông tin hoặc gán hình thủ công. Dòng thiếu trường, ghép không duy nhất, mã trùng và hình có biên dạng cần kiểm tra sẽ không được tự chọn để nhập. Xem toàn cảnh để đối chiếu hình và nhãn trước khi xác nhận. Mỗi hình được nhập sẽ lưu thành DXF riêng trong dữ liệu dự án.

## Dự án, tệp và xuất kết quả

- Tệp `.nest2d` lưu thông tin chỉ mục dự án; thư mục `<tên dự án>.data` lưu workspace và DXF đã tách. Bản vẽ nguồn có thể nằm ngoài dự án. Khi chuyển dự án sang máy khác, giữ nguyên tệp `.nest2d`, thư mục `.data` và các nguồn DXF/DWG được tham chiếu.
- DXF gia công có các layer Cut và Mark; tùy chọn xóa cạnh chung chỉ áp dụng cho Cut. PDF gồm sơ đồ tấm, thông tin vật liệu và danh mục chi tiết. Tấm đã chỉnh sửa hoặc kết quả không hợp lệ có thể cần xác nhận hay xử lý trước khi xuất.
- DXF/PDF xuất theo lô được lưu trong thư mục kết quả hiển thị sau khi xuất. Kiểm tra tệp bằng phần mềm CAD/CAM đích trước khi đưa vào sản xuất; kiểm thử nội bộ không thay thế bước nghiệm thu CAM.
- Thiết lập và lịch sử gần đây lưu riêng trong `%APPDATA%\Nesting2D`.

### Báo cáo cắt PDF

Trong cửa sổ xem trước, chọn nhóm vật liệu và độ dày ở bên trái. Bấm hình thu nhỏ để chuyển trang. Chọn một hình trên sơ đồ hoặc một dòng trong danh mục để tô sáng các chi tiết cùng ID trên tấm. Bấm lại hoặc nhấn **Esc** để bỏ chọn. Vùng tô sáng chỉ xuất hiện khi xem trước.

- **1 tấm / trang** là mặc định khi chưa có tùy chọn đã lưu. Sơ đồ có đường kích thước khổ tấm, bên dưới là bảng mã và số lượng trên mỗi tấm.
- **2 tấm / trang** đặt bảng bên phải sơ đồ trên A4 ngang và bên dưới sơ đồ trên A4 dọc. Hai tấm chia diện tích theo số mã. Khi ghép hai tấm sẽ làm bảng tràn trang, ứng dụng dành cả trang cho tấm đầu và thử ghép các tấm tiếp theo. Tấm cuối lẻ dùng cả trang.
- Ở cả hai hướng giấy, danh mục tự chia cột và điều chỉnh chiều cao dòng để giữ các mã cùng trang với sơ đồ. Chỉ các bảng vượt sức chứa của cả trang mới có trang tiếp theo.
- Chọn **ID** (mặc định), **Tên** hoặc **Không nhãn**. Thiết lập cũ **ID và tên** chuyển thành **ID**.
- Với **Tên**, ứng dụng thử đặt tên đầy đủ theo chiều ngang, sau đó xoay chữ theo chi tiết. Nếu tên vẫn không vừa, sơ đồ hiển thị số ID để đối chiếu với bảng. Chỉ khi ID không vừa và có khoảng trống gần đó, ứng dụng mới đặt tên hoặc ID ở phần dư kèm đường dẫn. Nếu hết chỗ, số ID thu nhỏ nằm ngay trên chi tiết.
- Tên và ID trên chi tiết có nền trắng để dễ đọc trên các vùng nhiều lỗ. Chọn **Không nhãn** để xem toàn bộ nét cắt bên dưới chữ.
- Khi xem ở tỉ lệ nhỏ, một số lỗ tròn rất nhỏ được ẩn. Phóng to để xem lại. Bản in và PDF giữ đầy đủ đường cắt.
- Dùng **Ctrl + lăn chuột** để phóng to, kéo để xem vùng khác và nhấn **0** để xem vừa trang. Chọn **Xuất PDF** để xuất tất cả, trang lẻ hoặc một khoảng trang. Số trang in trên báo cáo giữ theo bản xem trước.

## Cài đặt từ mã nguồn

Yêu cầu: Windows x64 và .NET 10 SDK.

```powershell
dotnet build CycloneNest2D.sln -c Release
dotnet test CycloneNest2D.sln -c Release
```

Chạy các kiểm thử không phụ thuộc giao diện WPF:

```powershell
dotnet test CycloneNest2D.sln -c Release --filter "Domain!=XamlRegression"
```

Đóng gói ứng dụng:

```text
Package Project.cmd
```

Script publish ứng dụng tự chứa cho Windows x64, nén payload và kiểm tra metadata/cabinet của MSI. Đầu ra duy nhất cần lấy là `artifacts\installer\CycloneNest2D-<phiên-bản>-win-x64-Setup.msi`; các tệp tạm được dọn sau khi hoàn tất. Cần mạng nếu NuGet chưa có đủ gói trong cache. Có thể chạy `Package Project.cmd -Offline` khi cache đã đầy đủ. Xem [hướng dẫn đóng gói](installer/README.md).

## Quy ước phiên bản

Mỗi lần cập nhật chức năng hoặc sửa lỗi để phát hành, tăng `Version` trong `src/CycloneNest2D.Desktop/CycloneNest2D.Desktop.csproj` trước khi đóng gói; tăng phần vá cho bản cập nhật tương thích, ví dụ `1.0.43` → `1.0.44`. Cập nhật `ReleaseDate`, các kiểm tra phiên bản cố định và ghi chú phát hành tương ứng. Không phát hành hai bộ cài khác nhau cùng một phiên bản. Giữ nguyên `UpgradeCode` để Windows Installer nhận biết các bản nâng cấp.

## Tài liệu dự án

| Tài liệu | Nội dung |
| --- | --- |
| [PROJECT_GUIDE.md](PROJECT_GUIDE.md) | Kiến trúc, luồng xử lý, dữ liệu và giới hạn kỹ thuật |
| [DEVELOPMENT_RULES.md](DEVELOPMENT_RULES.md) | Quy tắc thay đổi mã, kiểm thử và cập nhật phiên bản |
| [PRODUCTION_RELEASE_CHECKLIST.md](PRODUCTION_RELEASE_CHECKLIST.md) | Kiểm tra ứng viên phát hành và nghiệm thu Windows/CAM |
| [installer/README.md](installer/README.md) | Tạo, kiểm tra và cài MSI |
| [NESTING_PROGRESS.md](NESTING_PROGRESS.md) | Nhật ký và mốc phát triển thuật toán nesting |
| [Sơ đồ workflow](.archify/workflow-cyclone-nest2d-20261208-112556/workflow-cyclone-nest2d.html) | Luồng từ tệp đầu vào đến nesting, lưu và xuất |
