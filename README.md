# Cyclone Nest2D

Cyclone Nest2D là ứng dụng desktop WPF trên Windows để nhập chi tiết DXF/DWG, bố trí chi tiết lên tấm, chỉnh đường gia công và xuất DXF hoặc PDF. Phiên bản **1.0.56** cập nhật ngày **23/12/2026** bổ sung xuất trực tiếp `.ncex` để kiểm tra ngoại tuyến trong Bodor Thinker 3.0.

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
5. Chọn mẫu trong **Nesting**, mở **Gia công** để chỉnh đường cắt, ghép cạnh và mô phỏng. **Ctrl+S** lưu dự án.
6. Để xem kế hoạch trong Bodor Thinker 3.0, chọn **Gia công → Xuất NCEX**. Kiểm tra công nghệ đã nạp và đối chiếu tệp trong Thinker ngoại tuyến.
7. Để xuất DXF hoặc PDF, về **Nesting → Xuất dữ liệu**. Hai định dạng này vẫn dùng bản xếp gốc.

Muốn mở bản đang phát triển thay vì cài đặt, trên Windows có .NET 10 SDK hãy chạy `Preview UI.cmd`.

## Luồng xử lý

Ứng dụng nhập DXF/DWG thành `PartItem`, kiểm tra biên dạng, vật liệu, độ dày và khổ tấm, rồi chạy nesting ở tác vụ nền và xác minh kết quả. Người dùng có thể lưu dự án, xuất DXF/PDF hoặc chỉnh kế hoạch gia công và xuất NCEX. Hãy kiểm tra số chi tiết còn lại và các cảnh báo về biên dạng hoặc thời gian xếp.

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

## Gia công sau Nesting

Trong **Gia công → Thứ tự cắt**, thanh bên cho phép chọn hướng bằng các nút, xem sơ đồ thứ tự và phát từng đường. **Hướng khác** chứa các hướng đảo và hình nhỏ trước. Mở **Bên trong chi tiết** để chọn cách ưu tiên lỗ. Lỗ và nét khắc vẫn phải hoàn tất trước biên giải phóng tương ứng.

Chọn **Mẫu đang mở** hoặc **Tất cả mẫu xếp**, rồi bấm **Áp dụng thứ tự**. Sơ đồ xem trước dùng mẫu đang mở. Khi áp dụng cho tất cả, Cyclone kiểm tra mọi mẫu trước khi ghi và hỏi xác nhận tổng chiều dài chạy không. Nút **Hoàn tác đợt sắp xếp** xuất hiện sau khi áp dụng nhiều mẫu. Chỉnh sửa CAM tiếp theo sẽ kết thúc khả năng hoàn tác cả đợt. **Chỉnh tay và tối ưu nâng cao** chứa các điều khiển cũ.

Chọn **Gia công** ngay dưới **Nesting**. Bản vẽ mở vừa cụm chi tiết của mẫu đang chọn. Đổi mẫu ở đầu trang cũng đổi lựa chọn trong Nesting. Các tấm cùng mẫu dùng chung một bộ chỉnh sửa.

- Chọn biên ngoài, lỗ hoặc nét khắc trên bản vẽ hay trong danh sách bên phải. Nhấp đúp để phóng tới đường. Lăn chuột để thu phóng, giữ chuột giữa để kéo. **Toàn tấm** hiện khổ phôi và gốc dưới trái. Nút mặt trăng đổi nền riêng của bản vẽ.
- Chọn **Điểm bắt đầu** rồi bấm lên biên kín đang chọn. **Esc** hủy thao tác. **Đảo chiều** giữ nguyên điểm đầu của vòng kín và đổi đầu mút của nét hở. Chấm xanh và mũi tên cho biết vị trí và chiều đi.
- **M-Joint** cho phép bấm lên đường đang chọn để thêm điểm giữ phôi, kéo để dời, bấm phải để xóa. Chọn một điểm để đổi bề rộng. **Chia đều** thay các điểm cũ theo số lượng hoặc bước tối đa tính bằng mm, tránh điểm đầu, góc nhọn và các cạnh đã ghép. Kiểm tra các điểm màu cam trước khi lưu.
- **Râu cắt** có râu vào và râu ra độc lập. Chọn dạng thẳng với chiều dài và góc so với tiếp tuyến, hoặc cung tròn với bán kính và góc quét. **Tìm điểm phù hợp nếu bị vướng** có thể dời điểm đầu. Bỏ chọn để giữ nguyên vị trí. Bấm **Áp dụng râu** để ghi thay đổi.
- Chọn phạm vi trước khi chia điểm, áp dụng râu, xóa theo phạm vi hoặc đảo chiều theo nhóm. Chỉ các đường cùng loại với đường đang chọn được áp dụng. Có thể chọn một đường, một chi tiết, cùng tên, cùng tên và góc xoay hoặc toàn tấm. Khi có xung đột, ứng dụng báo lỗi và giữ nguyên tất cả các đường trong nhóm. **Lưu cấu hình** và **Nạp cấu hình** dùng riêng cho từng công cụ, vật liệu, độ dày và loại biên trên máy này.
- **Chung cạnh** đánh dấu các đoạn thẳng trùng nhau bằng nét đứt xanh ngọc. Chọn một đoạn để ghép, hoặc ghép tất cả. Đường đi trước cắt đoạn đó, đường sau bỏ qua. Có thể hủy ghép. Bù mạch phải bằng 0 mm để ghép. Thông số này chỉ dùng để kiểm tra, mô phỏng giữ nguyên biên gốc và vị trí chi tiết.
- **Thứ tự cắt** hiện số trên bản vẽ. **Tối ưu nhanh** chọn đường gần nhất có thể thực hiện theo quan hệ bao. **Nâng cao** tìm thêm bằng 2-opt, chuyển vị trí đường và thử điểm đầu, chiều đi. Có thể khóa vị trí thứ tự hoặc điểm đầu và chiều của đường đang chọn. Hộp so sánh hiển thị chiều dài chạy không, chiều dài cắt và số lượt đục dự kiến trước khi áp dụng. Có thể dừng, hoàn tác hoặc khôi phục thứ tự gốc.
- **Mô phỏng** có phát, tạm dừng, tua, về đầu, bước trước và bước sau. Chọn tốc độ phát từ 0,5 đến 10 lần. Nét hồng là chạy không, màu cam là đoạn giữ phôi tắt tia, màu tím là râu cắt. Vòng tròn nhỏ đánh dấu điểm đục. Thời gian phát chỉ để minh họa. Bấm lại tên công cụ hoặc nhấn **Esc** để trở về chọn đường.
- **Ctrl+Z** và **Ctrl+Y** hoàn tác và làm lại trên mẫu đang chỉnh. Khi đổi mẫu, các chỉnh sửa được giữ trong phiên, lịch sử hoàn tác bắt đầu lại. Nếu đổi bố trí, kiểm tra lại các đường của mẫu mới trước khi lưu.
- **Kiểm tra mẫu** rà soát bố trí, nguồn bản vẽ, đường vượt khổ, cạnh trùng chưa ghép và xung đột công nghệ. Cung trên bản vẽ và chiều dài mô phỏng có sai số xấp xỉ. Tùy chọn xóa cạnh chung khi xuất DXF vẫn hoạt động riêng.

### Xuất NCEX cho Bodor Thinker 3.0

**Kiểm tra ngoại tuyến trong Thinker trước khi sử dụng.** Cyclone tự nạp `Example/File cong nghe.ncex` cạnh ứng dụng khi mở Gia công. Mặc định Cut dùng lớp 0, Mark dùng lớp 1. Nút **Công nghệ** cho phép chọn tệp tham chiếu khác. Nếu tệp mặc định thiếu hoặc không hợp lệ, hãy chọn tệp khác. Xác nhận thông số phù hợp với máy, vật liệu và độ dày của công việc.

1. Trong **Gia công**, chọn mẫu cần xuất và bấm **Kiểm tra mẫu**. Sửa các lỗi được báo trước khi xuất. Khai báo độ dày lớn hơn 0, chuyển chữ khắc thành nét và kiểm tra các cạnh trùng. Bản này chỉ xuất khi bù mạch bằng 0 mm.
2. Chọn **Xuất NCEX** và vị trí lưu. Mỗi tệp chứa một mẫu cùng số tấm tương ứng. Tên gợi ý theo tên mẫu, ví dụ `0001-SS400 3-1.ncex`. Kiểm tra vật liệu, kích thước, số lượng và đường gia công trong hộp xác nhận. Nếu tệp đã tồn tại, ứng dụng sẽ hỏi trước khi ghi đè.
3. Mở tệp trong trình soạn thảo Bodor Thinker 3.0 ở chế độ ngoại tuyến. Đối chiếu đơn vị mm, gốc và hướng tấm, lớp Cut/Mark, chiều đi, thứ tự, râu cắt, khoảng giữ phôi và đoạn chung chỉ cắt một lần. Một số cung được biểu diễn bằng các đoạn thẳng ngắn.

Xuất NCEX dùng kế hoạch hiện tại. Bấm **Ctrl+S** để lưu riêng các chỉnh sửa trong dự án `.nest2d`.

### Tìm kiếm mở rộng và gợi ý từ dữ liệu

Trong **Gia công → Thứ tự**, **Tìm kiếm mở rộng** chạy Simulated Annealing sau bước tối ưu nâng cao. Có thể dừng tìm kiếm và xem so sánh trước khi áp dụng. Các khóa, M-Joint, râu và ràng buộc cạnh chung vẫn được kiểm tra.

**Dữ liệu và gợi ý AI** mở cửa sổ ghi thời gian thực tế cho một tấm. Chỉ ghi khi đã chạy đúng kế hoạch hiện tại và công nghệ đã chọn. Nhập mã máy ổn định, thời gian tính bằng giây gồm cắt, đục và chạy không, loại trừ thời gian gá. Nếu Thinker đã đổi thứ tự hoặc thông số, hãy đồng bộ lại kế hoạch trước khi ghi.

Dữ liệu lưu cục bộ tại `%LOCALAPPDATA%\CycloneNest2D\CamLearning\history.json`. Gợi ý dùng hồi quy có điều chuẩn theo mã máy, vật liệu, độ dày và dấu vân tay tệp công nghệ cùng ánh xạ lớp. Cần ít nhất 12 lần chạy trên 6 bố trí khác nhau và đủ biến thiên. Mô hình phải giảm sai số kiểm chứng ít nhất 10% so với dự đoán trung bình. Ứng dụng chỉ gợi ý khi dữ liệu nằm trong phạm vi đã học và mức cải thiện vượt ngưỡng sai số. Kết quả cần được người dùng xem xét và áp dụng. Chưa có dữ liệu thực tế đủ điều kiện thì chức năng chỉ hỗ trợ ghi dữ liệu.

**Lưu ý khi chuyển phiên bản.** Bản này đọc định dạng 1–12 và lưu định dạng 12. Phiên bản chỉ đọc đến định dạng 11 sẽ không mở được dự án đã lưu lại. Nếu còn dùng bản cũ, hãy sao lưu cả tệp `.nest2d` và thư mục `.data` tương ứng.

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
- Chọn **ID**, **Tên** (mặc định khi chưa lưu lựa chọn) hoặc **Không nhãn**. Thiết lập cũ **ID và tên** chuyển thành **ID**.
- Với **Tên**, ứng dụng thử đặt tên đầy đủ theo chiều ngang, sau đó xoay chữ theo chi tiết. Trên chi tiết nhỏ, ứng dụng thử thu gọn chữ và ngắt tên tại dấu phân cách thành hai hoặc ba dòng. Nếu tên vẫn không vừa, sơ đồ hiển thị số ID để đối chiếu với bảng. Chỉ khi ID không vừa và có khoảng trống gần đó, ứng dụng mới đặt tên hoặc ID ở phần dư kèm đường dẫn. Nếu hết chỗ, số ID thu nhỏ nằm ngay trên chi tiết.
- Tên và ID trên chi tiết có nền trắng để dễ đọc trên các vùng nhiều lỗ. Chọn **Không nhãn** để xem toàn bộ nét cắt bên dưới chữ.
- Khi xem ở tỉ lệ nhỏ, một số lỗ tròn rất nhỏ được ẩn. Phóng to để xem lại. Bản in và PDF giữ đầy đủ đường cắt.
- Dùng **Ctrl + lăn chuột** để phóng to, kéo để xem vùng khác và nhấn **0** để xem vừa trang. Chọn **Xuất PDF** để xuất tất cả, trang lẻ hoặc một khoảng trang. Số trang in trên báo cáo giữ theo bản xem trước.
- Trong **In báo cáo…**, chọn **All** để in tất cả, **Current Page** để in trang đang xem hoặc **Pages** để nhập một trang (ví dụ `2`) hay một khoảng liên tiếp (ví dụ `2-5`). Số trang tính theo nhóm vật liệu và bố cục đang xem. Khi chọn **2 tấm / trang**, một trang có thể chứa cả hai tấm.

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
