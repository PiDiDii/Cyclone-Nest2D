# Bộ cài Cyclone Nest2D cho Windows x64

Mở tệp `CycloneNest2D-<phiên bản>-win-x64-Setup.msi`. Bộ cài có sẵn .NET Desktop Runtime, giấy phép và chức năng bảo trì của Windows Installer. Windows có thể yêu cầu quyền quản trị.

**Lần chuyển sang gói Setup ngày 08/12/2026** dùng mã nâng cấp mới. Nếu máy có bản cài từ bộ MSI cũ, kể cả 1.0.34, hãy đóng ứng dụng và gỡ bản cũ trong **Cài đặt → Ứng dụng → Ứng dụng đã cài đặt** trước. Không gỡ hoặc xóa thư mục chứa bản vẽ, dự án hay kết quả xuất.

| Nút | Khi dùng | Kết quả |
| --- | --- | --- |
| Install | Cài mới | Sửa đường dẫn nếu cần. Mặc định là `C:\Program Files\Cyclone Nest2D\`. |
| Uninstall | Đã cài đúng gói | Xác nhận để gỡ ứng dụng và lối tắt. Có thể gỡ từ menu Start hoặc Cài đặt Windows. |
| Repair | Đã cài đúng gói | Khôi phục tệp ứng dụng, thông tin đăng ký và lối tắt tại thư mục đã cài. |

Giữ lại đúng tệp MSI để sửa chữa khi Windows yêu cầu nguồn cài. Chức năng gỡ do Windows Installer quản lý. Không cần tải bộ gỡ riêng.

**Dùng nhanh** — Mở Cyclone Nest2D từ Start, chọn **Chi tiết → Thêm DXF**, đặt vật liệu, độ dày và khổ tấm. Chọn chi tiết, nhấn **F5** để chạy AutoNest. Kiểm tra bố trí trước khi xuất DXF hoặc PDF.

## Tạo lại MSI

Trên Windows x64 có .NET 10 SDK, chạy `Package Project.cmd` ở gốc dự án. Script dùng Windows PowerShell, MakeCAB và Windows Installer có sẵn. Kết quả duy nhất được giữ lại là `artifacts\installer\CycloneNest2D-<phiên-bản>-win-x64-Setup.msi`; tệp EXE và runtime nằm bên trong MSI, các tệp tạm được dọn sau khi hoàn tất hoặc gặp lỗi.

Nếu máy ngoại tuyến đã có đủ gói NuGet và runtime win-x64 trong cache, chạy `Package Project.cmd -Offline` để tắt NuGet Audit cho riêng lượt đóng gói đó. Kiểm tra lại cảnh báo NuGet trước khi phát hành.

Phiên bản và tác giả lấy từ dự án Desktop. Mỗi lần cập nhật chức năng hoặc sửa lỗi để phát hành, tăng `Version` và cập nhật `ReleaseDate`; với bản tương thích, tăng phần vá (ví dụ `1.0.43` → `1.0.44`). Giữ nguyên UpgradeCode trong `Product.ps1`. Tránh phát hành hai gói khác nhau cho cùng một phiên bản.

## Kiểm tra

`Test-Msi.ps1` chạy tự động sau khi tạo gói, kiểm tra metadata, tiếng Việt, luồng ba nút, cabinet, tệp bắt buộc và đường dẫn qua Windows Installer. Bước này không cài ứng dụng.

Trước khi phát hành, thử trên máy Windows x64 sạch, kiểm tra chữ ký số và thực hiện lần lượt các bước sau.

1. Cài vào đường dẫn tùy chọn có khoảng trắng và mở ứng dụng từ Start.
2. Đóng ứng dụng, bỏ một tệp ứng dụng trên máy thử và dùng Repair từ đúng MSI. Kiểm tra lại tệp và thư mục.
3. Mở Uninstall, chọn Quay lại, sau đó xác nhận gỡ. Kiểm tra lối tắt và mục ứng dụng đã biến mất, các tệp dự án người dùng vẫn còn.
4. Cài lại, thử gỡ từ Cài đặt Windows và kiểm tra nâng cấp giữa hai phiên bản có cùng UpgradeCode.
