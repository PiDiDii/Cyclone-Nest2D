# Checklist phát hành Cyclone Nest2D

Dùng checklist này cho từng ứng viên phát hành Windows x64. Gắn kết quả với commit, phiên bản, hash gói và máy đã kiểm tra.

## Ứng viên hiện tại 1.0.57 · 26/12/2026

Phiên bản Desktop **1.0.57**, schema dự án **12**. Tab Gia công có sáu bước và một cửa sổ **Rà soát & Xuất NCEX**. Desktop yêu cầu công nghệ hợp lệ khi xuất. Tệp mặc định dùng Cut 0 và Mark 1; người vận hành phải kiểm tra công nghệ theo máy, vật liệu và độ dày. Chỉ kiểm tra ngoại tuyến trong Bodor Thinker 3.0. Chưa nghiệm thu sản xuất.

- [ ] Mở bản sao dự án v9, v10 và v11, chọn mẫu nhiều tấm, chỉnh đường và kiểm tra lưu/mở v12, đổi nhóm, đổi bố trí và hoàn tác. Kiểm tra khóa và trạng thái thứ tự sau khi mở lại.
- [ ] Kiểm tra cả sáu bước ở cửa sổ hẹp và rộng, nền sáng/tối, thao tác bàn phím và điều hướng từ lỗi rà soát. Thử lọc ẩn đường đang chọn, bỏ lọc, phóng tới đường, ẩn bảng và tua bằng thanh phát.
- [ ] Đối chiếu biên, lỗ, khắc, điểm đầu và chiều trên mẫu xoay/lật ở nhiều mức DPI. Xác nhận chỉnh CAM giữ nguyên đầu ra DXF/PDF và chỉ xuất NCEX khi người dùng chọn lệnh, đích lưu và xác nhận.
- [ ] Kiểm tra kéo M-Joint, râu cung và râu thẳng trên lỗ, cạnh ghép một phần, xung đột bù mạch và thao tác hàng loạt. Đối chiếu chiều dài, vị trí đi qua các khe giữ phôi và số đường khi tua mô phỏng.
- [ ] Thử hướng cắt, ưu tiên lỗ, cả ba chế độ tối ưu và trường hợp thiếu dữ liệu AI. Đối chiếu phương án xem trước với kết quả sau áp dụng. Thử hủy, đổi mẫu khi đang phát hoặc tối ưu và hoàn tác cả đợt.
- [ ] Kiểm tra nhãn nhiều dòng trên chi tiết nhỏ, in trang hiện tại, một trang chỉ định và khoảng trang ở cả hai bố cục báo cáo.

- [ ] Publish self-contained Windows x64 và kiểm tra metadata, bảng MSI, payload/cabinet, đường dẫn cài mặc định bằng Windows Installer.
- [ ] Kiểm tra tiêu đề hai dòng trên hàng hẹp, tiêu đề giao nhiều hàng, đầu hở thực và nét cắt trùng. Đối chiếu số vòng kín, lớp khắc và kích thước trong CAD sau tách.
- [ ] Kiểm tra bộ lọc và chọn nhiều dòng ở các mức DPI. Xác nhận các dòng ẩn được giữ nguyên khi xóa hoặc AutoNest.
- [ ] Đối chiếu DWG thực tế với CAD về đơn vị, kích thước, lỗ, layer Cut/Mark, block và nhãn tổng. Kiểm tra mở lại, quét nguồn và xuất DXF.
- [ ] Đo kéo, xoay, lật và hoàn tác trên máy vận hành với tấm nhiều lỗ. Thử xuất khi có va chạm.
- [ ] Chạy lại kiểm thử ưu tiên, migration, báo cáo và giao diện trên bản phát hành.
- [ ] Chạy đầy đủ test/build và các kiểm tra CI trên commit phát hành xác định; lưu phiên bản SDK, kết quả và hash của đúng MSI được bàn giao.
- [ ] Hoàn thành nghiệm thu WPF, PDF, CAD/CAM, cài mới, nâng cấp, sửa chữa và gỡ theo các mục bên dưới.
- [ ] Ký số nếu kênh phân phối yêu cầu; ghi quyết định phát hành và bằng chứng nghiệm thu.

## Lịch sử 1.0.13 · chỉ áp dụng cho bản cũ

Bản Desktop 1.0.13 dùng .NET 10 và lưu lề, khe hở riêng cho từng tấm ở schema 7. Bộ cài Windows x64 tự chứa runtime nằm ở `artifacts/installer/CycloneNest2D-1.0.13-win-x64.msi`.

Ngày 26/11/2026, bản làm việc chứa sửa lỗi di chuyển bằng phím mũi tên đã build Release và đạt 188 kiểm thử ngoài giao diện, gồm 71 Core và 117 UI Core. Các ca mới bao gồm DXF T01, khe hở 0 và 2 mm, di chuyển nhóm qua vật cản mỏng và dịch chi tiết trong lỗ.

Đã tạo MSI Windows x64 tại máy phát triển và đọc lại phiên bản 1.0.13 cùng bảng nâng cấp. SHA-256 của bộ cài lần này là `71444020D12038052D3EC9EB49DEAAFACE111C375F4273C62BD641E2B695AAB7`. Cần nghiệm thu giao diện, cài mới, nâng cấp và gỡ trên Windows thử nghiệm, cùng đầu ra trên CAM đích trước khi phát hành chính thức.

## 1. Chọn phiên bản và kiểm tra mã

- [ ] Ghi commit, phiên bản Desktop, phiên bản schema dự án và phạm vi thay đổi. Kiểm tra gói bỏ qua dữ liệu DXF thử nội bộ và dữ liệu dự án khách hàng.
- [ ] Chạy CI trên commit phát hành. Lưu kết quả build Release, kiểm thử Core/UI Core, kiểm tra format và benchmark nếu engine thay đổi.
- [ ] Kiểm tra dependency runtime, giấy phép phân phối, yêu cầu Windows và phiên bản .NET phù hợp với kiểu đóng gói.
- [ ] Kiểm tra mở dự án cũ, chuyển schema, nạp DXF tương đối, lưu/mở lại và nhập/xuất cấu hình JSON. Xác minh dữ liệu có thể phục hồi nếu cần quay lui.

## 2. Nghiệm thu gia công

- [ ] Nhập DXF từ CAD thực tế với đơn vị, biên kín, lỗ, cung, spline, block, chữ, lớp ghi chú và ví dụ lỗi. Thử sửa DXF rồi quét lại từ danh sách.
- [ ] Xếp nhiều lượt theo dòng được chọn. Kiểm tra số bản, khổ, lề, khoảng cách, lật, xoay và các tấm hết chỗ. Thử xóa dòng hoặc đổi thuộc tính đã xếp và đối chiếu cảnh báo tên tấm.
- [ ] Kiểm tra undo/redo sau kéo, đặt/xóa chi tiết và thêm/xóa tấm. Kiểm tra vị trí, bộ đếm số lượng, lựa chọn tấm và trạng thái đã sửa.
- [ ] Đổi lề và khe hở rồi thêm tấm. Đối chiếu thông số của tấm cũ và tấm mới trước và sau khi lưu/mở lại.
- [ ] Mở DXF xuất bằng CAM đích. Xác nhận đường Cut thực hiện thao tác cắt, đường Attach đi vào Mark để khắc, lớp Not Cut bị bỏ qua. Thử tên layer tùy chỉnh và kiểm tra cả đường khắc nằm trên chi tiết xoay/lật.
- [ ] Mở PDF và đối chiếu biên Cut, khung tấm, nhãn, khổ và danh mục. Chọn phạm vi có tấm sửa để kiểm tra hộp xác nhận. Đối chiếu rằng Mark vắng mặt trong PDF.
- [ ] Nếu bật xóa cạnh chung hoặc block, xác minh cách công cụ CAM xử lý từng tùy chọn. Ghi dung sai và kết quả nghiệm thu với bộ bản vẽ đại diện.

### NCEX cho Bodor Thinker 3.0 · chỉ kiểm tra ngoại tuyến

Trong lần kiểm tra trước, mẫu 12 chi tiết đã mở, lưu lại và mở lại trong Thinker 3.0. Hình học và chuyển động theo mã CAD trùng khi đối chiếu. Thứ tự giữa các nhóm thay đổi khi lưu. Xem [biên bản](artifacts/cam-qa/KET-QUA-BODOR-3.0.md) và kiểm tra lại với tệp do ứng viên hiện tại xuất.

- [ ] Thử thiếu tệp công nghệ mặc định, ánh xạ thiếu Mark, chọn tham chiếu khác và đổi vật liệu hoặc độ dày. Xác nhận không thể ghi đè tệp công nghệ mặc định và tệp đang chọn.
- [ ] Mở rà soát khi còn phương án chưa áp dụng. Xác nhận cảnh báo và đối chiếu NCEX với kế hoạch đã áp dụng. Kiểm tra trạng thái cần lưu của dự án sau khi xuất.
- [ ] Chọn một mẫu có nhiều tấm. Kiểm tra tên tệp, số lượng, vật liệu, độ dày, khổ tấm, cảnh báo ngoại tuyến và hộp ghi đè. Hủy lưu, từ chối ghi đè và thử lỗi ghi để xác nhận tệp cũ còn nguyên.
- [ ] Thử nguồn đã đổi, đường vượt khổ, chữ khắc chưa chuyển thành nét, cạnh trùng chưa ghép và bù mạch khác 0. Xác nhận ứng dụng chặn xuất và báo nguyên nhân.
- [ ] Lưu bản xuất gốc và ghi phiên bản Thinker. Mở tệp bằng trình soạn thảo ngoại tuyến, đối chiếu gốc, hướng trục, kích thước, số chi tiết, lỗ, lớp Cut/Mark và thứ tự với bản mô phỏng. Không gửi tệp tới bộ điều khiển.
- [ ] Dùng **Save As** lưu sang tệp khác rồi mở lại. So sánh đường CAD và chuyển động CNC, gồm cung, râu vào và ra, vị trí và bề rộng M-Joint, cạnh chung một phần và số lượt qua đoạn chung. Ghi lại mọi sai lệch, kể cả thay đổi tham số mặc định sau khi lưu.

## 3. Nghiệm thu Windows và đóng gói

- [ ] Chủ dự án kiểm tra WPF trên Windows với độ phân giải và DPI cần hỗ trợ. Thử Tổng quan, cửa sổ chào, lớp mờ khi mở/tạo dự án, Ctrl+S, nút thêm nhóm và bộ chọn layer.
- [ ] Đặt `Version` cho bản phát hành rồi chạy `Package Project.cmd`. Kiểm tra tên gói, metadata ứng dụng và SHA-256 mà script in ra.
- [ ] Cài bản cũ rồi chạy MSI mới trên Windows x64 thử nghiệm. Xác nhận bản mới thay bản cũ, mục **Gỡ cài đặt** hoạt động trong Cài đặt Windows và dự án người dùng vẫn mở được sau khi cài lại.
- [ ] Xác minh chữ ký nếu kênh phân phối yêu cầu. Ghi hướng dẫn nâng cấp, sao lưu/quay lui và đầu mối hỗ trợ.
- [ ] Ghi quyết định phát hành và bằng chứng kèm theo.

## Biên bản ứng viên phát hành

| Trường | Giá trị |
| --- | --- |
| Phiên bản, commit/tag | |
| Windows, SDK, runtime, CAD/CAM | |
| Build và kết quả kiểm thử | |
| File MSI và SHA-256 | |
| Người nghiệm thu Windows và CAM | |
| Quyết định phát hành, ngày | |

Xem [hướng dẫn đóng gói](README.md) và [kiến trúc dự án](PROJECT_GUIDE.md).
