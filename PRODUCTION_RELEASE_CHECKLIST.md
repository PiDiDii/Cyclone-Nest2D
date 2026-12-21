# Checklist phát hành Cyclone Nest2D

Dùng checklist này cho từng ứng viên phát hành Windows x64. Gắn kết quả với commit, phiên bản, hash gói và máy đã kiểm tra.

## Ứng viên hiện tại 1.0.52 · 19/12/2026

Phiên bản Desktop **1.0.52**, schema dự án **9**. Bản này siết kiểm tra khe hở và dồn chi tiết sau khi xếp. Đo lại biên cắt DXF với khe 5 mm, lề 30 mm trên tấm 3000 × 1219 mm. Chưa đóng gói MSI hoặc nghiệm thu trên CAD/CAM đích.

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
