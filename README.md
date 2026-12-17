# Cyclone Nest2D

Cyclone Nest2D là ứng dụng desktop WPF trên Windows để nhập chi tiết DXF, bố trí chi tiết lên tấm, chỉnh bản xếp và xuất DXF gia công hoặc PDF. Phiên bản **1.0.47** cập nhật ngày **17/12/2026**.

Phần mềm dùng nội bộ. Xem [LICENSE.txt](LICENSE.txt) về bản quyền và phạm vi sử dụng.

## Bắt đầu nhanh

### Cài ứng dụng

Mở file `CycloneNest2D-<phiên-bản>-win-x64-Setup.msi` trong `artifacts\installer` để cài. Bộ cài tự chứa .NET Desktop Runtime và tạo lối mở ứng dụng trong Start. Bộ cài hiện chưa ký số; chỉ cài gói lấy từ nguồn tin cậy.

### Làm việc với bản vẽ

1. Mở Cyclone Nest2D từ Start. Tạo dự án mới hoặc mở tệp `.nest2d`.
2. Trong tab **Chi tiết**, thêm một DXF, một thư mục DXF hoặc một bản vẽ tổng. Kiểm tra vật liệu, độ dày và các layer Cut/Attach/Not Cut.
3. Chọn các chi tiết cần xếp và bấm **AutoNest** hoặc **F5**. Chọn khổ tấm, lề, khe hở và chế độ tìm kiếm.
4. Kiểm tra kết quả, số lượng chưa xếp và cảnh báo. Trong tab **Nesting**, có thể kéo, xoay (**R**), lật (**M**), xóa (**Delete**) hoặc hoàn tác (**Ctrl+Z**) bản xếp.
5. Lưu bằng **Ctrl+S**. Từ **Xuất…**, chọn DXF gia công hoặc PDF và kiểm tra phạm vi trước khi ghi tệp.

Muốn mở bản đang phát triển thay vì cài đặt, trên Windows có .NET 10 SDK hãy chạy `Preview UI.cmd`.

## Luồng xử lý

Luồng ứng dụng đi từ chọn DXF và cấu hình dự án, nhập thành `PartItem`, kiểm tra biên dạng/vật liệu/độ dày/khổ tấm, chạy nesting ở tác vụ nền, xác minh kết quả, rồi lưu workspace hoặc xuất DXF/PDF. Kết quả chưa xếp hết, lỗi biên dạng và hết thời gian được báo để người dùng xem xét; không được hiểu là đã xếp đủ.

Xem [sơ đồ luồng xử lý dự án](.archify/workflow-cyclone-nest2d-20261208-112556/workflow-cyclone-nest2d.html) và [hướng dẫn kiến trúc](PROJECT_GUIDE.md) để biết các bước và ranh giới giữa Desktop, UI Core, Core và tệp cục bộ.

## Chuẩn bị và nhập DXF

### DXF chi tiết

- Dùng DXF ASCII có hình học phẳng và biên Cut kín. Đơn vị đọc từ `$INSUNITS`; nếu không có, phần mềm giả định mm và cảnh báo.
- Tên có thể mang metadata: `T2.5_Q8_SS400_CAP.dxf` nghĩa là dày 2,5 mm, số lượng 8, vật liệu SS400. Hỗ trợ dấu phẩy cho độ dày, hậu tố `_x8` để đặt số lượng và `_norot` để khóa xoay.
- Layer **Cut** quyết định biên dạng xếp và xuất cắt; **Attach** đi theo chi tiết và xuất sang Mark; **Not Cut** bị loại khỏi gia công. Layer `OUTER_PROFILE` được ưu tiên làm khung kích thước. Các layer ghi chú/kỹ thuật thường mặc định không cắt.
- Giới hạn đọc hiện tại là 32 MiB mỗi DXF. File thiếu biên Cut hợp lệ, sai cấu trúc hoặc vượt giới hạn cần được sửa ở CAD trước khi nhập.

### DXF tổng

Trong **Chi tiết → Nhập DXF tổng**, ứng dụng đọc nhãn từ layer `DXF_INFO` màu xanh lá (ACI 3 hoặc RGB xanh lá).

- Với nhãn riêng cho từng hình, ghi đủ `PART NUMBER`, `SO LUONG`, `DO DAY` và `VAT LIEU` theo dạng `TÊN: giá trị`.
- Với nhãn `mã - số lượng` trong hình, đặt `DO DAY` và `VAT LIEU` bên trái hàng. Nếu cả bản vẽ dùng chung vật liệu và độ dày, chỉ cần ghi một lần bên trái hàng trên cùng. Khi có nhiều tiêu đề, ứng dụng chỉ gán thông tin cho hàng ghép được với đúng một tiêu đề.

Ứng dụng không yêu cầu hay kiểm tra mã khắc. Chữ và nét thuộc `TEXT_MARK` hoặc `IV_MARK_THROUGH` đi theo chi tiết ở chế độ **Attach**. Cảnh báo nhãn nằm ngoài biên dạng áp dụng cho nhãn nhập liệu trên `DXF_INFO`.

Ở cửa sổ đối chiếu, chọn dòng để xem hình được ghép, sửa thông tin hoặc gán hình thủ công. Dòng thiếu trường, ghép không duy nhất, mã trùng và hình có biên dạng cần kiểm tra sẽ không được tự chọn để nhập. Xem toàn cảnh để đối chiếu hình và nhãn trước khi xác nhận. Mỗi hình được nhập sẽ lưu thành DXF riêng trong dữ liệu dự án.

## Dự án, tệp và xuất kết quả

- Tệp `.nest2d` lưu thông tin chỉ mục dự án; thư mục `<tên dự án>.data` lưu workspace và DXF đã tách. DXF nguồn có thể nằm ngoài dự án. Khi chuyển dự án sang máy khác, giữ nguyên tệp `.nest2d`, thư mục `.data` và các nguồn DXF được tham chiếu.
- DXF gia công có các layer Cut và Mark; tùy chọn xóa cạnh chung chỉ áp dụng cho Cut. PDF gồm sơ đồ tấm, thông tin vật liệu và danh mục chi tiết. Tấm đã chỉnh sửa hoặc kết quả không hợp lệ có thể cần xác nhận hay xử lý trước khi xuất.
- DXF/PDF xuất theo lô được lưu trong thư mục kết quả hiển thị sau khi xuất. Kiểm tra tệp bằng phần mềm CAD/CAM đích trước khi đưa vào sản xuất; kiểm thử nội bộ không thay thế bước nghiệm thu CAM.
- Thiết lập và lịch sử gần đây lưu riêng trong `%APPDATA%\Nesting2D`.

### Báo cáo cắt PDF

Trong cửa sổ xem trước, chọn nhóm vật liệu và độ dày ở bên trái. Bấm hình thu nhỏ để chuyển trang. Chọn một hình trên sơ đồ hoặc một dòng trong danh mục để tô sáng các chi tiết cùng ID trên tấm. Bấm lại hoặc nhấn **Esc** để bỏ chọn. Vùng tô sáng chỉ xuất hiện khi xem trước.

- **1 tấm / trang** là mặc định khi chưa có tùy chọn đã lưu. Sơ đồ có đường kích thước khổ tấm, bên dưới là bảng mã và số lượng trên mỗi tấm.
- **2 tấm / trang** đặt bảng bên phải sơ đồ trên A4 ngang và bên dưới sơ đồ trên A4 dọc. Tấm cuối lẻ dùng cả trang. Danh mục dài có trang tiếp theo.
- Chọn **ID và tên**, **Chỉ ID**, **Tên chi tiết** hoặc **Không nhãn**. Với **ID và tên**, chi tiết hẹp được rút gọn còn ID hoặc có đường dẫn đến nhãn ở phần dư nếu đủ chỗ.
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
