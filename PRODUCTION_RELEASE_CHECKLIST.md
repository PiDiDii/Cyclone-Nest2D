# Checklist phát hành Cyclone Nest2D

Dùng checklist này cho từng ứng viên phát hành Windows x64. Gắn kết quả với commit, phiên bản, hash gói và máy đã kiểm tra.

## Trạng thái bản 1.0.13

Bản Desktop dùng .NET 10 và lưu lề, khe hở riêng cho từng tấm ở schema 7. Bộ cài Windows x64 tự chứa runtime nằm ở `artifacts/installer/CycloneNest2D-1.0.13-win-x64.msi`.

Đã publish Windows x64 và chạy đạt 179 kiểm thử hồi quy ngoài giao diện, gồm 71 Core và 108 UI Core. Bảng MSI đã được kiểm tra về phạm vi nâng cấp, lối mở Start, đăng ký ứng dụng và các thao tác gỡ. WiX báo cảnh báo ICE61 do MSI cho phép thay bản cũ cùng số phiên bản. Cài, nâng cấp và gỡ thực tế trên Windows thử nghiệm vẫn cần nghiệm thu.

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
- [ ] Nếu bật micro-joint, xóa cạnh chung hoặc block, xác minh cách công cụ CAM xử lý từng tùy chọn. Ghi dung sai và kết quả nghiệm thu với bộ bản vẽ đại diện.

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
