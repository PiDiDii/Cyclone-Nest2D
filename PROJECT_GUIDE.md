# Kiến trúc Cyclone Nest2D

Phiên bản Desktop hiện tại là **1.0.57** (26/12/2026), schema dự án **12**. Ứng dụng dùng .NET 10. Desktop nhắm `net10.0-windows` và WPF. Core và UI Core độc lập với WPF. [README](README.md) dành cho cài đặt và thao tác. [Sơ đồ workflow](.archify/workflow-cyclone-nest2d-20261208-112556/workflow-cyclone-nest2d.html) minh họa luồng người dùng, dữ liệu và các lớp xử lý.

## Cấu trúc dự án

| Thư mục | Trách nhiệm | Điểm vào chính |
| --- | --- | --- |
| `src/CycloneNest2D.Core` | Đọc DXF, hình học, thuật toán xếp, kiểm tra và ghi DXF, NCEX | `DxfReader`, `ShapeOps`, `NestEngine`, `RasterNester`, `Validator`, `DxfExportWriter`, `NcexDrawing`, `NcexPackage` |
| `src/CycloneNest2D.UI.Core` | Điều phối nghiệp vụ, dữ liệu dự án, thiết lập, trạng thái bản xếp, xem trước và kế hoạch gia công | `MainViewModel`, `PartItem`, `NestingOrchestrator`, `ManualPlacementService`, `ProjectStore`, `ExportCoordinator`, `CamEditor`, `NcexExportService` |
| `src/CycloneNest2D.Desktop` | Khởi động WPF, XAML, vẽ preview, thao tác chuột/phím, hộp thoại, báo cáo PDFsharp | `App`, `MainWindow`, `SheetView`, `CamPage`, `WpfDialogService`, `DxfExportDialog`, `NestingReportBuilder`, `PdfReportWriter` |
| `tests/CycloneNest2D.Tests` | Hồi quy DXF, hình học, nesting, validation và đầu ra DXF, NCEX | xUnit |
| `tests/CycloneNest2D.UI.Tests` | Hồi quy nghiệp vụ, migration, cấu hình, preview scene và kiểm tra tĩnh XAML | xUnit, `Category=EndToEnd` và `Domain=XamlRegression` |
| `tests/CycloneNest2D.Performance` | Đo hiệu năng và chất lượng nesting trên dữ liệu tổng hợp hoặc DXF | Console benchmark, JSON/CSV |
| `installer` | Đóng gói ứng dụng tự chứa runtime thành một MSI Windows x64 | `Build-Msi.ps1`, `Database.ps1`, `Product.ps1`, `Dialogs.ps1`, `Test-Msi.ps1` |

Phụ thuộc chính đi theo chiều `Desktop → UI.Core → Core`. UI Core nhận `IDialogService` để workflow có thể được kiểm tra với hộp thoại giả lập. `Preview UI.cmd` và `Package Project.cmd` chạy từ thư mục gốc. `artifacts` là đầu ra cục bộ bị loại khỏi Git; MSI hoàn chỉnh nằm trong `artifacts/installer`, còn các thư mục build/benchmark chỉ được giữ khi cần kiểm tra.

Giao diện WPF dùng tài nguyên chung trong `Themes/DesignSystem.xaml`. `DesignSystem.Dark.xaml` thay các màu khi người dùng chuyển sang chế độ tối. `ThemePalette` cung cấp cọ cho các bản xem trước tự vẽ. `UiMotion` dùng hiệu ứng ngắn khi chuyển tab, mở hộp thoại hoặc hiện thông báo và đọc tùy chọn hiệu ứng của Windows. `SheetView` lấy nét Mark đã chuyển sang tọa độ tấm từ `PreviewPart.Marks` để vẽ nét đứt trong bản xem trước.

## Luồng workflow toàn ứng dụng

1. Người dùng tạo/mở dự án trên Desktop rồi chọn tệp, thư mục hoặc bản vẽ tổng DXF/DWG. Tệp dự án `.nest2d`, workspace và bản vẽ nguồn nằm ở các vị trí riêng; nguồn DXF/DWG không bị sửa khi nhập.
2. Desktop chuyển thao tác cho UI Core. `PartManagementService`/`PartItem` và `DxfReader` đọc hình học, metadata, đơn vị và layer, sau đó hiển thị danh sách chi tiết.
3. Preflight kiểm tra contour, vật liệu, độ dày, khổ và thiết lập. Lỗi đầu vào được trả về để sửa thay vì lặng lẽ đưa chi tiết không hợp lệ vào lượt nesting.
4. `NestingOrchestrator` nhóm công việc theo vật liệu/độ dày; `NestingService` chạy trên tác vụ nền, báo tiến độ và hỗ trợ hủy. `NestEngine`/`RasterNester` tìm vị trí rồi `Validator.Check` xác minh trước khi trả kết quả.
5. Desktop trình bày tấm đã xếp, phần chưa xếp và cảnh báo. Các thao tác chỉnh tay được kiểm tra lại. Khi lưu, `ProjectStore` ghi workspace rồi cập nhật chỉ mục dự án.
6. Xuất DXF/PDF xác minh nguồn và placement trước khi ghi file. DXF xuất theo layer gia công Cut/Mark; PDF dùng kết quả Cut. Hai nhánh đầu ra không thay thế tệp DXF nguồn hoặc dữ liệu workspace.
7. Trong Gia công, người dùng kiểm tra và xuất trực tiếp mẫu đang chỉnh sang NCEX để đối chiếu ngoại tuyến trong Bodor Thinker 3.0. Lệnh xuất giữ nguyên dữ liệu dự án và trạng thái cần lưu.

Sơ đồ tương ứng: [workflow-cyclone-nest2d.html](.archify/workflow-cyclone-nest2d-20261208-112556/workflow-cyclone-nest2d.html).

## Nhập DXF/DWG và trạng thái layer

`DxfReader.ReadRaw` chuyển tệp DWG cho `DxfReader.Dwg.cs`. ACadSharp 3.8.67 (MIT) đọc Model Space và các block được tham chiếu. Bộ chuyển đổi ánh xạ thực thể, layer, màu, đơn vị và phép biến đổi sang cấu trúc dùng chung với DXF. Giới hạn 32 MiB áp dụng trước khi đọc. Các hình học không được hỗ trợ bị báo lỗi, các đối tượng chú thích bị bỏ qua có cảnh báo. SHA-256 được tính trực tiếp từ dữ liệu nguồn để quét lại và kiểm tra trước khi xuất. Bản vẽ tổng vẫn tách thành từng DXF riêng.

`PartManagementService` điều phối nhập file, thư mục và metadata tên. Các trường `T<độ dày>_Q<số lượng>_<vật liệu>`, `_xN` và `_norot` được tách trong `DxfReader`. Catalog trong `NestSettings.SheetPresets` là nguồn đối chiếu vật liệu, độ dày và khổ.

`CombinedDrawing` chỉ nhận thông tin chi tiết trên `DXF_INFO` xanh lá và ghép nhãn với hình theo tọa độ. Với nhãn `mã - số lượng` trong hình, một tiêu đề duy nhất bên trái hàng trên cùng cung cấp vật liệu và độ dày cho các hàng bên dưới. Đối chiếu cả khoảng từ dòng trên đến dòng dưới của tiêu đề với phạm vi dọc của hàng hình. Chỉ nhận khi tiêu đề và hàng ghép duy nhất theo cả hai chiều. Nếu có nhiều tiêu đề, mỗi hàng phải khớp với tiêu đề riêng. Nhãn nhập liệu nằm ngoài biên dạng có cảnh báo riêng. Ứng dụng không kiểm tra sự hiện diện, nội dung, màu, số lượng hay vị trí của mã khắc.

`ShapeOps.InspectDrawing` xác định đầu hở, nút phân nhánh và nét trùng theo mm trong hệ tọa độ cục bộ. Khi hai đoạn thẳng cùng layer cùng đi qua một cặp nút ba nhánh, phải có một đầu trùng trong 0,000001 mm, đầu kia lệch tối đa 0,005 mm và 0,1% chiều dài. Cạnh được giữ phải nối khít với cả hai cạnh kề. `CombinedDrawing` chỉ loại đúng nét thừa trong bản tách sau khi `ShapeOps.Build` xác minh lại một biên ngoài kín, cùng số vòng và diện tích. Cảnh báo cùng vị trí nét thừa vẫn hiện khi đối chiếu. Tệp gốc, lớp khắc và quy tắc kiểm tra khi xếp giữ nguyên.

`CombinedDrawing.Revalidate` cập nhật trường thiếu, trùng mã và thông tin ghép sau khi sửa trên bảng. Vị trí nhãn lấy từ bản vẽ gốc. `CombinedDrawingMap` quy đổi vị trí hình học theo đơn vị bản vẽ khi vẽ vòng đỏ, chỉ dựng đường vẽ cho các hình cần xem và dùng lại khi chuyển sang toàn cảnh.

`CombinedDrawingWindow` cho người dùng sửa nhãn, liên kết và xem cảnh báo. Sau khi xác nhận, `PartManagementService.ExtractDrawing` dùng netDxf (MIT) ghi từng hình theo đơn vị mm dưới `<tên dự án>.data/DXF/<GUID>/`, giữ layer nguồn và nội dung khắc, rồi nạp thành `PartItem` và dò khổ tấm.

`DxfReader` đọc LINE, CIRCLE, ARC, LWPOLYLINE (gồm bulge), POLYLINE, ELLIPSE, SPLINE, INSERT, TEXT và MTEXT. Ellipse và spline được xấp xỉ thành đoạn thẳng. INSERT mở rộng block với phép biến đổi và kế thừa layer. Hình học được đưa về mm và dời gốc theo hộp bao Cut. Với file Inventor có layer `OUTER_PROFILE`, lớp đó quyết định khung kích thước nếu ở trạng thái Cut.

`PartItem` giữ trạng thái riêng cho mỗi layer và tải lại từ cùng bản vẽ khi trạng thái đổi. `DxfShape.Segments` chứa đường Cut. `MarkSegments` và `MarkTexts` giữ Attach theo cùng gốc tọa độ. `ShapeOps.Rotate`, `ShapeOps.MirrorHorizontal` và phép đặt theo `Placement` biến đổi đường khắc đồng bộ với đường cắt. Nesting, va chạm, hit-test, diện tích và preview dùng để dựng PDF chỉ lấy biên Cut. Văn bản nguồn có anchor trong biên bao và layer Attach được xuất cùng dấu khắc DXF.

| Giới hạn DXF ASCII | Mức |
| --- | --- |
| Dung lượng | 32 MiB |
| Dòng / cặp group code | 1.200.000 / 500.000 |
| Entity sau mở rộng / instance INSERT | 250.000 / 50.000 |
| Điểm polyline | 50.000 |
| Điểm điều khiển spline / bậc / knot | 4.096 / 16 / 4.113 |
| Đoạn xấp xỉ ellipse | 100.000 |

DXF thiếu biên kín được đánh dấu lỗi. Với file đọc được nhưng bộ lọc mặc định loại hết lớp hình học, ứng dụng vẫn liệt kê lớp để người dùng chỉ định Cut. **Quét lại DXF** đối chiếu SHA-256 trên mọi nhóm trong dự án, chỉ dựng lại hình học cho nguồn đã đổi hoặc thiếu dấu kiểm tra và giữ lựa chọn theo tên layer còn tồn tại.

## Từ danh sách chi tiết đến bản xếp

`PartListSort` so sánh giá trị số, tên có cụm số và dùng STT gốc khi bằng nhau. Bảng dùng `CustomSort` để giữ thứ tự dự án và AutoNest độc lập. `PartListFilter` lọc qua một `ListCollectionView` riêng của bảng. Việc chọn hàng, đổi ưu tiên hàng loạt, xóa và chạy AutoNest dùng các dòng đang hiển thị. Dữ liệu dự án và danh sách chi tiết trong tab Nesting vẫn đầy đủ.

`PartItem.Priority` theo chi tiết vào `PartDefinition`. Trong mỗi nhóm vật liệu và độ dày, khi có nhiều mức, các chiến lược xếp giữ thứ tự ưu tiên giảm dần. Khi so sánh phương án, `NestingPriority` so số lượng thực xếp từ mức 5 đến mức 1 trước các tiêu chí hiệu suất. Nếu toàn bộ chi tiết cùng mức, thuật toán giữ cách xếp trước đây.

1. `MainViewModel` lấy các dòng được chọn và số lượng còn thiếu. Preflight kiểm tra biên dạng, vật liệu, độ dày, khổ tấm, lề và thiết lập. Các dòng phù hợp được nhóm theo vật liệu và độ dày. Những tấm đặt tự động được thêm sau các tấm đã xếp.
2. `NestingOrchestrator` điều phối thử các khổ tấm. `NestingService` chạy engine ở tác vụ nền, báo tiến độ, hỗ trợ hủy và kiểm tra kết quả bằng `Validator`.
3. `ShapeOps` nối đoạn thành loop với dung sai nối 0,02 mm và sai số dây cung 0,05 mm. Khi biên ngoài chưa kín, bộ dựng biên thử dùng giao điểm thật của các đoạn thẳng hở nếu mỗi đầu đoạn vượt giao điểm tối đa 0,04 mm. Bước này chỉ thay đổi đồ thị tạm, giữ nguyên các đoạn DXF và chỉ nhận kết quả có một biên ngoài tin cậy. Quy tắc chẵn/lẻ xác định lỗ và diện tích vật liệu. Contour DXF không đáng tin cậy bị từ chối ở bước kiểm tra.
4. `RasterNester` dùng mặt nạ raster để sinh ứng viên rồi xác minh bằng contour thật. Heuristic thử các thứ tự chi tiết và biến thể xoay trong ngân sách của chế độ Nhanh, Cân bằng hoặc Chất lượng. Mỗi lượt hỗ trợ tối đa 250.000 bản sao. Raster giới hạn 8.192 ô mỗi chiều và 16.777.216 ô tổng. Với contour thật, ngưỡng khe hở xác minh là `max(0, Spacing - 0,0000001 mm)`. Cặp chữ nhật thuần dùng spacing chính xác. Sau tìm kiếm, thuật toán dồn theo hai trục để giảm phần dư do lưới, kiểm tra lại biên khi hộp bao lồng nhau.
5. `NestResult` chứa các tấm và bản sao đã đặt. `NestingPatternGrouping` nhóm theo vật liệu, độ dày, khổ và bố trí, bao gồm hình học khắc. Số lượng đã xếp được đếm từ các placement trên mọi tấm của workspace. Mã mẫu tăng theo các nhóm trong một dự án.

### Chọn khổ và giới hạn của engine

- Với nhiều khổ phù hợp, `MainViewModel` chia thời gian còn lại cho các lượt thử. Trên tấm đầu mỗi phương án, số bản đặt được có ưu tiên cao nhất, sau đó đến hiệu suất rồi diện tích tấm nhỏ hơn. Khi có nhiều khổ, chỉ tấm đầu của phương án thắng được áp dụng trước lượt thử mới. Với một khổ, có thể nhận nhiều tấm trong giới hạn còn lại. Cách chọn cục bộ này chưa bảo đảm tối thiểu tổng diện tích hoặc giá thành.
- `NestSettings.ToOptions` truyền hướng, xoay, xếp vào lỗ, thời gian, mục tiêu và chế độ. `UsePortfolio` mặc định tắt. Nhánh thử nghiệm trong `NestingPortfolio.cs` tạo tùy chọn riêng cho mỗi chiến lược. Cần bảo toàn khóa xoay và cách tính số bản còn thiếu trước khi bật cho Desktop.
- `Validator.Check` lấy lề và khe từ đối số `SheetDefinition`. Khi các tấm dùng thiết lập khác nhau, `ExportCoordinator.ValidateResult` gọi riêng cho từng tấm với định nghĩa tương ứng. Kiểm tra hình học hiện chưa kiểm tra đầy đủ quan hệ giữa bản sao đã lưu và dữ liệu đơn hàng.

### Chỉnh bản xếp và lịch sử

`PlacementOutline` lưu đường biên ở hệ tọa độ cục bộ theo hình học, hướng và kích thước. Dịch chuyển dùng lại đường biên này. Đổi hình hoặc hướng sẽ lấy đường biên tương ứng. Khi kéo, WPF giữ lại hình vẽ phần tĩnh, xử lý vị trí chuột gần nhất theo khung hình và kiểm tra lại lúc thả.

`SheetView` chuyển chuột/phím thành tọa độ và thao tác. Với phím mũi tên, `ManualPlacementService` dùng `PlacementSweep` kiểm tra vùng các đường biên đi qua khi tịnh tiến. Khi một chi tiết trong nhóm gặp vật cản, cả nhóm dừng cùng lúc. `Validator.CheckPlacement` kiểm tra lại vị trí cuối trước khi ghi. Kéo thả chỉ ghi vị trí hợp lệ. Ctrl + mũi tên lặp cả nhóm theo khoảng cách giữa các chi tiết, kiểm tra quãng trượt và số lượng còn lại, rồi ghi chung một bước hoàn tác. Xoay và lật vẫn đánh dấu vị trí cần chỉnh tiếp. `Validator` chạy lại trước xuất. Chỉnh sửa đánh dấu tấm tương ứng qua `SheetResult.IsModified`.

`MainViewModel.NestingHistory.cs` lưu tối đa 30 bước undo/redo bằng snapshot của bản xếp, vị trí, tấm và placement được chọn, cờ chỉnh sửa và lỗi vị trí. Lịch sử chỉ ở trong phiên của nhóm đang làm việc. Việc đổi nhóm/dự án, đổi dữ liệu chi tiết hay thêm kết quả nesting tự động bắt đầu lịch sử mới. Lưu dự án giữ bố trí hiện tại.

Khi xóa dòng hoặc đổi thuộc tính đã ảnh hưởng đến bản xếp, ViewModel tìm mọi bản sao, liệt kê tên mẫu/tấm và gỡ các bản sao đó sau khi xác nhận. Vị trí của các chi tiết còn lại được giữ. Đổi số lượng chấp nhận tổng mới từ số đã xếp trở lên. `IsStale` báo dữ liệu chi tiết cần đồng bộ, chẳng hạn DXF nguồn thiếu khi mở dự án. Tấm đã chỉnh sửa vẫn có thể xuất sau xác nhận nếu vượt qua kiểm tra hình học.

Mỗi tấm giữ lề và khe hở lúc tạo. Preview, chỉnh vị trí, xác minh trước xuất và số liệu PDF dùng thông số của tấm tương ứng. Lượt xếp tiếp theo dùng thiết lập hiện tại cho các tấm mới. Khi thêm tấm thủ công, `NestingOrchestrator` lọc danh mục theo vật liệu, độ dày, kích thước và khả năng xoay của những chi tiết còn cần xếp.

### Gia công theo mẫu tấm

`CamPage` dùng chung `SelectedNestingPattern` với Nesting. `CamWorkspace` chỉ dựng đường khi mở mẫu, dựa trên tấm đại diện. `CamGeometry` lấy các vòng thật từ `PlacementOutline`, xác định lỗ theo số vòng bao quanh và đặt nét Mark cùng phép biến đổi với Cut. Biên lỗi hoặc hở được báo về trang Gia công. `CamCanvas` hiển thị và bắt điểm trên cùng đường đa đoạn tính bằng mm. Đường xem trước này chưa phải đầu vào đã kiểm chứng cho máy.

Sáu giá trị `CamTool` tương ứng với **Chọn chi tiết → M-Joint → Râu cắt → Chung cạnh → Thứ tự cắt → Mô phỏng**. `CamPage.Selection` lọc các dòng theo `CamPath`, giữ nguyên lựa chọn khi bộ lọc tạm ẩn đường. `CamTools` hiển thị điều khiển của bước hiện tại. `CamStatistics` đếm các biên, nét khắc, điểm giữ phôi và râu từ kế hoạch. `CamEditor.HasCustomOrder` so sánh thứ tự với danh sách đường gốc, kể cả khi mở lại dự án đã chỉnh. Dấu đã mở mô phỏng chỉ phản ánh việc vào bước đó trên phiên bản kế hoạch hiện tại.

`CamEditor` lưu vị trí theo tỷ lệ chiều dài đường gốc, bề rộng điểm giữ, râu vào và ra, cờ đảo và thứ tự trong từng nhóm. Các thay đổi nhiều đường được kiểm tra cùng nhau trước khi ghi. Lịch sử tối đa 30 thao tác riêng của mẫu, độc lập với lịch sử Nesting. Chỉnh đường đặt cờ dự án cần lưu, giữ nguyên placement, `SheetResult.IsModified` và luồng DXF/PDF.

`CamTechnology` phân bố M-Joint theo khoảng cách dọc đường, tính râu theo hướng và phía phế liệu, kiểm tra giao với biên, nét khắc và mép tấm. `CamRouting.FindEdges` chỉ ghép các đoạn thẳng trùng nhau, kể cả một phần, của hai biên ngoài có vật liệu ở hai phía đối diện. Đoạn thuộc đường đi trước. Khi đổi thứ tự, `CamRouting.Build` tính lại các khoảng cắt, giữ phôi, bỏ qua và chạy không. Giá trị bù mạch khác 0 khóa ghép cạnh, chưa dịch biên.

`CamOrderConstraints` dùng cây hộp bao để tìm quan hệ bao, liên kết các điều kiện trước sau của những biên chung. `CamOptimizer` xếp đường gần nhất còn hợp lệ, sau đó chế độ nâng cao thử 2-opt, chuyển vị trí và các điểm đầu, chiều đi. Bộ tối ưu giữ các khóa, M-Joint và thông số râu. Chiều dài và số lượt đục dự kiến lấy từ `CamRouting.Build`. Kết quả được kiểm tra lại trước khi áp dụng vào lịch sử chỉnh sửa. Tác vụ chạy nền và hỗ trợ hủy. Ngân sách tìm kiếm là 2 giây cho chế độ nhanh, 8 giây cho chế độ nâng cao và 16 giây cho tìm kiếm mở rộng, chưa gồm dựng ràng buộc và kiểm tra kết quả. Tìm kiếm mở rộng dùng Simulated Annealing với các phép đổi chỗ, đảo đoạn và chuyển vị trí.

`CamOrderPlanner` lập thứ tự theo hướng chọn trong `CamOrderPanel`, giữ quan hệ bao, khóa vị trí và giới hạn lượt đục. `CamWorkspace.OrderBatch` chuẩn bị từng bố trí, kiểm tra tất cả trước khi ghi và giữ dữ liệu hoàn tác theo đợt trong phiên. `CamOrderBatch.ActiveResult` cung cấp phương án của mẫu đang mở; tổng chạy không của cả đợt tính một lần cho mỗi mã bố trí. Chỉnh sửa CAM tiếp theo làm hết hiệu lực hoàn tác cả đợt.

Kết quả theo hướng, tối ưu và gợi ý AI dùng chung `CamRouteComparison` và `CamOrderPreview`. `CamCanvas` vẽ số thứ tự, điểm đầu, chiều đi, râu, khoảng giữ phôi và chạy không theo `Paths` và `Edits` của phương án. `CamPage.Playback` điều khiển từng đường khi xem trước và theo quãng đường khi mô phỏng. Các thao tác này giữ nguyên `CamEditor.Revision`. Khi áp dụng, giao diện đối chiếu mẫu, phiên bản kế hoạch và công nghệ của gợi ý AI. Đổi bước, đổi mẫu hoặc sửa kế hoạch sẽ hủy kết quả đang chờ.

`CamLearning` khớp hồi quy tuyến tính có điều chuẩn từ thời gian người vận hành nhập, dùng chiều dài chạy không, chiều dài cắt và số lượt đục. Dữ liệu được nhóm theo máy, vật liệu, độ dày và dấu vân tay NCEX cùng ánh xạ lớp. `CamLearningDialog` thống kê theo nhóm này và đánh giá mô hình ở tác vụ nền. Kiểm chứng theo nhóm bố trí để các lần chạy cùng bố trí không nằm ở cả tập huấn luyện và kiểm chứng. Chỉ gợi ý khi đủ dữ liệu, sai số kiểm chứng tốt hơn mức trung bình và ứng viên nằm trong miền dữ liệu. `CamLearningStore` ghi tệp cục bộ có khóa và thay thế nguyên tử. Khi người dùng xác nhận xóa toàn bộ lịch sử, `Clear` đối chiếu dữ liệu trên đĩa với bản đã đọc, từ chối nếu tệp lỗi hoặc có thay đổi. Chưa có mô hình nhiệt hoặc kết nối tự động tới máy cắt.

`CamSimulation` tra cứu theo tổng chiều dài tích lũy, dùng chung các đoạn chạy với `CamCanvas`. Bước phát gom các đoạn liên tiếp cùng đường và cùng thao tác. Vị trí xem không ghi vào dự án. `CamTools` lưu cấu hình nhập liệu theo công cụ, vật liệu, độ dày và loại biên trong `%APPDATA%\Nesting2D\cam-profiles.json` khi người dùng yêu cầu.

`CamPlans` lưu trong nhóm dự án. Mã bố trí phụ thuộc khổ, vật liệu, độ dày, lề, khe hở, vị trí, hướng và hình học Cut/Mark có thứ tự. Số thứ tự mẫu và số bản sao không tham gia mã. Khi mở, danh sách mã đường và nhóm phải khớp đầy đủ. Bố trí đã đổi không nhận chỉnh sửa cũ. Hoàn tác Nesting khôi phục đúng bố trí có thể dùng lại chỉnh sửa trong phiên. Khi lưu chỉ ghi kế hoạch của các bố trí còn tồn tại. Dữ liệu CAM hỏng được bỏ qua kèm cảnh báo.

## Dự án, cấu hình và dữ liệu trên máy

- File `.nest2d` cấp dự án là chỉ mục JSON giữ ID, tên, đường dẫn tương đối và số liệu tóm tắt của các nhóm. Thư mục `<tên dự án>.data` giữ workspace độc lập. DXF nguồn vẫn là file ngoài.
- Workspace giữ danh sách chi tiết, thiết lập, kết quả, thông tin lần nesting và cờ theo tấm. Schema **8** thêm tỷ lệ kích thước phụ của mẫu hình thang và vành khuyên. Schema **9** lưu mức ưu tiên 1–5, với giá trị 3 cho dữ liệu cũ. Schema **10** thêm kế hoạch gia công tùy chọn. Schema **11** bổ sung M-Joint, râu cắt, mã đoạn ghép và giá trị bù mạch để kiểm tra. Schema **12** bổ sung khóa thứ tự và điểm đầu cho bộ tối ưu. `ProjectFormatMigrator` đọc schema 1–12. Khi đọc file cũ, các tấm dùng lề và khe hở của bản xếp đã lưu và trạng thái cũ được xác định lại từ dữ liệu chi tiết. Danh sách layer bật ở file đời cũ được hiểu là Cut. Cờ chỉnh sửa cấp workspace ở các phiên bản cũ được áp dụng cho tất cả tấm hiện có khi di chuyển dữ liệu.
- `ProjectStore` ghi JSON qua file tạm rồi thay file đích. Khi nguồn DXF thiếu hoặc lỗi, thông tin lỗi được đưa vào báo cáo mở dự án. Khi mở chỉ mục, ứng dụng thử từng nhóm hiện hữu tới khi mở được nhóm đầu tiên. Nhóm có số liệu tổng hợp lưu sẵn có thể chưa được nạp đầy đủ lúc này. Nếu không có nhóm nào mở được, phải xem thông báo và khôi phục trước khi sửa.
- Dữ liệu cá nhân của ứng dụng nằm trong `%APPDATA%\Nesting2D`, gồm `settings.json`, `project-history.json` `notification-history.json`, `theme.txt`, `part-grid-alignment.json`, `report-preview.json` và `startup-error.log` khi có lỗi khởi động hoặc lỗi WPF chưa được xử lý.

- Khi lưu dự án, `PrepareSave` tạo đường dẫn nhóm từ SHA-256 của ID và số thứ tự, tránh file mà chỉ mục đích đang dùng. Ứng dụng ghi nhóm trước, thay chỉ mục sau và giữ khóa `.saving` trong lúc ghi. Hai phiên mở trước rồi lưu nối tiếp vẫn có thể xung đột. `CopyWorkspace` tính lại đường dẫn tương đối của DXF, không sao chép nội dung DXF.
- Khi quét nguồn, dữ liệu của nhóm đang mở được thay trong bộ nhớ. Với nhóm khác, `SaveRescannedWorkspace` đối chiếu nội dung cũ rồi ghi trực tiếp từng file con. Đây là điểm ghi riêng, nằm ngoài lần lưu chỉ mục thông thường.

## Đường đi xuất

### NCEX ngoại tuyến

`CamPage.Ncex` mở `CamReviewDialog` từ trạng thái, nút xuất hoặc bước Mô phỏng. Trang dừng phát, dừng phép tìm kiếm đang chạy và nhắc nếu còn phương án chưa áp dụng. `NcexExportService.Check` kiểm tra nguồn, bố trí, các lỗi từ `CamEditor.ReviewIssues()` và mã bố trí của tất cả tấm trong mẫu. Các điều kiện chặn xuất gồm thiếu độ dày hợp lệ, chữ khắc chưa chuyển thành đường, cạnh trùng chưa ghép, bù mạch khác 0 hoặc đường chạy rỗng. `Review` kiểm tra thêm công nghệ bắt buộc trên Desktop và lớp Mark khi cần. `CamReviewIssue.Stage` cho phép quay lại bước có thể sửa lỗi.

`ValidateDestination` yêu cầu đuôi `.ncex`; giao diện truyền cả đường dẫn công nghệ đang chọn và mặc định để bảo vệ hai tệp này. Sau khi xác nhận đích, công nghệ và quyền ghi đè, hộp thoại kiểm tra lại mẫu và `Revision`. `Export` xác minh kế hoạch đã áp dụng rồi ghi tệp tạm cùng thư mục qua `ProjectStore.WriteAtomically`. Ghi xong mới thông báo thành công. Xuất giữ nguyên dự án và cờ cần lưu. API `Check`/`Export` vẫn hỗ trợ kiểm thử hình học độc lập khi không truyền công nghệ.

`NcexLayout.Build` chuyển một mẫu và số tấm tương ứng thành `NcexDrawing`. Hình chi tiết lưu trong hệ tọa độ cục bộ. Bản nháp và kết quả dùng hệ tọa độ tấm theo mm. Từ `CamSimulation.Moves`, mỗi đoạn chạy không tách các thực thể CAD, còn M-Joint tách các lượt cắt CNC và giữ thông tin khoảng ngắt trên cùng thực thể CAD. Các chi tiết chung cạnh được liên kết thành nhóm. `NcexTechnologyProfile` ánh xạ vai trò Cut và Mark sang lớp tương ứng trong cả CAD và CNC. Đường tròn nguồn đủ điều kiện được ghi thành đường tròn CAD và hai nửa cung CNC. Các biên cong khác có thể dùng đường đa đoạn của bản xem trước.

`NcexDrawing` ghi thông tin tấm, chi tiết và SVG. `NcexCnc` ghi các đường chạy và khung cho `Base` và `Plate0`. `NcexPackage` kiểm tra liên kết mã và lớp giữa CAD với CNC rồi đóng gói ZIP bằng .NET. Khi mở Gia công, `NcexDefaultTechnology` nạp `Example/File cong nghe.ncex` cạnh ứng dụng với Cut 0 và Mark 1. Tệp được sao chép vào thư mục build và publish. Trong **Rà soát & Xuất NCEX**, người dùng có thể chọn tệp khác và ánh xạ lớp. Lựa chọn được giữ trong phiên khi vật liệu và độ dày còn khớp. Khi thiếu hoặc lỗi tệp mặc định, giao diện báo chưa nạp và cho chọn tệp khác. `NcexTechnologyTemplate` kiểm tra bảng CAD và CNC đồng bộ, chỉ đọc dữ liệu dạng literal và không chạy Lua của tệp tham chiếu. Cần xác nhận thông số phù hợp máy và vật liệu, đối chiếu trong Thinker ngoại tuyến trước khi sử dụng.

Mẫu thử 12 chi tiết đã mở và lưu lại bằng Thinker 3.0. Hình học và chuyển động theo mã CAD được giữ trong phép đối chiếu, nhưng thứ tự giữa các nhóm đã thay đổi khi lưu. Xem [kết quả kiểm chứng](artifacts/cam-qa/KET-QUA-BODOR-3.0.md) và kiểm tra thứ tự trong Thinker trước khi sử dụng.

Các tệp xuất cũ thiếu dữ liệu công nghệ Punch/Cut, có thể gây lỗi biên dịch trong Thinker. Xem [chẩn đoán](artifacts/cam-qa/CHAN-DOAN-PUNCH.md). Trước khi xuất, chọn NCEX tham chiếu có công nghệ phù hợp máy, vật liệu và độ dày, rồi xác nhận lớp cắt và khắc. `tools/audit_ncex_technology.py` kiểm tra dấu hiệu trường công nghệ ở chế độ chỉ đọc. Việc tìm thấy trường không xác nhận thông số phù hợp với máy.

Xem [kết quả sửa bộ xuất](artifacts/cam-qa/KHAC-PHUC-PUNCH.md) để biết phạm vi kiểm thử và giới hạn xác minh.

### DXF và báo cáo

`MainViewModel.ExportDxf` chọn phạm vi vật liệu và độ dày, xác minh nguồn/placement và cảnh báo theo các tấm đã chỉnh sửa. `ExportCoordinator` gọi `ExportService` để ghi từng mẫu theo tên dạng `0001-ZAM 1.2-1.dxf`. `DxfExportWriter` ghi DXF theo mm với phiên bản được chọn (R12, 2000, 2007, 2010 hoặc 2018). Cut và Mark có tên người dùng đặt, phân biệt theo vai trò. Layer chuẩn `0` phục vụ cấu trúc DXF và block. Nội dung gia công nằm trong hai layer đã đặt. Tùy chọn xóa cạnh chung áp dụng lên hình học Cut. Khi ghi DXF gộp có nhãn mẫu, writer tạo thêm layer chú thích `NEST_INFO` và nối dấu gạch dưới nếu tên trùng. Khi gộp theo vật liệu, nhiều độ dày có thể nằm trong cùng file. Lô nhiều mẫu riêng hoặc xuất theo vật liệu được tạo trong thư mục tạm rồi đổi tên thành `Nest-…`. File đơn được ghi tạm trước khi chuyển tới đích.

`NestingReportBuilder` tạo báo cáo theo vật liệu và độ dày, giữ khổ, lề và khe hở của từng mẫu tấm. `ReportPagination` trong UI Core tính chiều cao từng sơ đồ, số cột và phạm vi dòng theo diện tích A4 còn lại. Nếu hai danh mục không vừa khi ghép, mẫu đầu dùng trọn trang. Chỉ khi danh mục vượt cả trang riêng mới chia theo chỉ số dòng.

`ReportPreviewWindow` và `PdfReportWriter` dùng chung `ReportPageRenderer` để vẽ lên WPF và PDFsharp theo đơn vị point. `ReportSheetDiagram` lưu biên Cut theo hình gốc và hướng đặt, giữ lỗ theo quy tắc chẵn lẻ. `ReportLabelLayout` trong UI Core thử tên ngang, tên xoay, tên thu gọn hoặc ngắt tối đa ba dòng tại dấu phân cách, sau đó mới dùng ID trong chi tiết. Khi cả ID cũng không vừa, bộ vẽ mới tìm chỗ trống cho nhãn có đường dẫn và dùng ID thu nhỏ nếu không còn chỗ. Chữ, nền và vùng chọn xoay cùng góc. `ReportSelection` đối chiếu hình và dòng theo tấm, ID, kiểm tra điểm trên biên thật kể cả khi lỗ đang ẩn.

Chỉ màn hình và ảnh thu nhỏ truyền tỉ lệ pixel cho `ReportPreviewDetail` để bỏ qua lỗ tròn nhỏ hơn 1,5 pixel. Bộ nhớ đệm giữ tối đa 3 trang tương tác và 20 ảnh thu nhỏ. Khi thu phóng, trang chỉ cần vẽ lại nếu có lỗ đổi trạng thái hiển thị. In và xuất PDF dùng đầy đủ biên Cut và bỏ lớp chọn. `ReportPrintJob` giữ phân trang và trang hiện tại từ bản xem trước, dùng `ReportPagination.SelectRange` để chọn trang như khi xuất PDF và chỉ dựng `FixedDocument` cho các trang cần in. Lỗi va chạm hoặc vượt mép vẫn chặn xuất. Xác nhận chỉnh sửa áp dụng khi phạm vi xuất có tấm mang cờ `IsModified`.

## Biên dịch và xác minh

```powershell
dotnet build CycloneNest2D.sln -c Release
dotnet test CycloneNest2D.sln -c Release --filter 'Domain!=XamlRegression'
dotnet test tests/CycloneNest2D.UI.Tests -c Release --filter 'Category=EndToEnd'
dotnet format CycloneNest2D.sln --verify-no-changes --no-restore
dotnet run --project tests/CycloneNest2D.Performance -c Release -- --quick --repeat 3 --max-seconds 1.5 --output artifacts/performance/quick
```

Bộ cài self-contained được [tạo bằng Windows Installer và MakeCAB](installer/README.md) từ script ở gốc; payload được nén vào MSI, không phân phối EXE bootstrapper hoặc thư mục publish rời. `Test-Msi.ps1` kiểm tra metadata, bảng và cabinet, đồng thời xác nhận Windows Installer đọc được gói mà không cài ứng dụng. Kiểm thử này không thay thế việc cài thử, nghiệm thu WPF và xác minh với CAD/CAM đích.

Kiểm thử đọc lại DXF xác nhận nội dung mà parser nội bộ đọc được. Nghiệm thu cửa sổ WPF, bố trí trên màn hình và cách CAM đích ánh xạ Cut/Mark cần thực hiện trên máy sử dụng. Xem [quy tắc phát triển](DEVELOPMENT_RULES.md) và [checklist phát hành](PRODUCTION_RELEASE_CHECKLIST.md).
