# Tiến trình nâng cấp lõi Nesting

Cập nhật ngày 29/11/2026. Đọc file này cùng `git log -8 --oneline` và `git status --short` khi tiếp tục. Mỗi thay đổi độc lập có commit riêng. Để rút lại thay đổi đã commit, dùng `git revert <mã-commit>` theo thứ tự mới nhất trước.

## Mốc đối chứng v1.0.15

207 kiểm thử đạt. Bộ 29 DXF trong thư mục `dxf test` có 49 chi tiết khi đọc bằng chương trình đo. Tấm 3000 × 1250 mm, lề 5 mm, khe 3 mm, ngân sách 5 giây. Trung vị 3 lượt Balanced-90 đạt 2,105 giây, 49/49 chi tiết, 3 tấm, 59,21%. Balanced-45 đạt 5,134 giây với cùng số tấm. Báo cáo gốc ở `artifacts/benchmarks/nesting-review-dxf-1.0.15.json`.

## Bản đồ công việc

- P0. NestEngine kiểm tra contour trước khi gọi RasterNester. Dùng lại contour đã dựng cho góc 0°. Đo số cặp vật cản trước và sau khi cải tiến chỉ mục theo vị trí. Validator kiểm tra độc lập.
- P1. RasterNester đã có tìm kiếm kiểu Bottom-Left trên lưới, thử thứ tự song song, góc trực giao trước và tìm kiếm cục bộ. Mở rộng thử góc theo chi tiết gây mở tấm, rồi thử dồn tấm cuối. So sánh số chi tiết đã xếp theo từng mã, số tấm và kích thước phần dư.
- NFP sinh vị trí tiếp xúc giữa cặp chi tiết. IFP xác định vùng đặt trên tấm hoặc trong lỗ. Thử biên lõm, cung, lỗ và khe hở trước khi dùng cho đơn sản xuất.
- P2. Thử Genetic Algorithm và Simulated Annealing độc lập trong chế độ tìm kiếm sâu. Dùng cùng ngân sách và cùng bộ kiểm tra hình học. Multi-threading đã có trong SearchLayouts. Tôn trọng giới hạn thời gian và lệnh hủy khi mở thêm chiến lược.
- P3. Đánh giá tăng tốc native theo kết quả đo điểm nghẽn.

## Nhật ký

Mốc Git ban đầu là `cd36103`. P0a tái sử dụng contour giữa bước kiểm tra đầu vào, khởi tạo và góc 0° trong cùng lần chạy. Thời gian Balanced-90 trên 29 DXF lần lượt 1,218 / 1,225 / 1,213 giây, cấp phát 48,5 MiB mỗi lượt (mốc trước 63,9 MiB). Cả ba lượt đạt 49/49, 3 tấm, 59,2%. Báo cáo `artifacts/benchmarks/p0-cache.json`. Bước tiếp theo là chỉ mục vị trí.

P0b thêm chỉ mục theo Y song song với chỉ mục X. Khi dải X có hơn tám ứng viên, bộ kiểm tra chọn dải ngắn hơn rồi kiểm tra hộp bao và contour như trước. Balanced-90, số cặp cần xét trên Mixed-60 giảm từ 12.031 xuống 7.794, Rect-60 từ 10.875 xuống 9.814, Geometry-16-types từ 2.857 xuống 2.850. Cả ba bộ giữ cùng chữ ký kết quả. Số liệu chi tiết trong `artifacts/benchmarks/p0-index.json`.

## Đối chứng trước P1

**Mốc tiếp tục v1.0.16**. Commit contour `88cb30b`. Tìm commit chỉ mục bằng `git log -1 --grep="Index placement candidates"`. Build Release thành công và 207/207 test đạt. Báo cáo `artifacts/benchmarks/p0-final.json` có 48 lượt, cả 48 qua Validator. Real-DXF Balanced-90 trung vị 1,168 giây, 48,6 MiB cấp phát, 49/49 chi tiết, 3 tấm. Một lượt Real-DXF Exhaustive-45 chạm ngân sách và có chữ ký khác mốc đối chứng nhưng cùng số lượng, số tấm và hiệu suất. Thời gian chịu ảnh hưởng tải máy. Tiếp tục ở P1 với góc xoay theo nhóm chi tiết trên tấm cuối, đo trước/sau cùng ngân sách và kiểm tra lệnh hủy. NFP/IFP tổng quát, tìm kiếm sâu GA/SA và tối ưu native còn ở lộ trình.

## Mốc tiếp tục v1.0.17 · P1a · 28/11/2026

Mốc trước là `9a374b4`. Chế độ Nhanh và Cân bằng đếm số bản của từng mã đã nằm trên các tấm trước tấm cuối. Nếu còn thiếu so với số yêu cầu, mã đó được thử thêm các góc mà người dùng cho phép. Mỗi phương án vẫn xếp lại toàn bộ đầu vào và cạnh tranh với phương án ban đầu. Chế độ Chất lượng thử đủ góc cho mọi mã được phép xoay. Lõi cũng thử rộng khi mới có tối đa một tấm hoặc tất cả các mã cần ưu tiên đều không có góc để thử.

Build Release thành công. 210/210 kiểm thử tự động đạt. Ca thanh 98 × 10 mm và tam giác vuông cạnh 98 mm trên tấm 100 × 100 mm, khe 1 mm, dùng 2 tấm ở bước xoay 90° và 1 tấm ở bước 45°. Hai ca khác kiểm tra mã chỉ đặt được theo đường chéo và việc giữ kết quả khi hủy sau lượt trực giao.

So với báo cáo P0 trên cùng 29 DXF và cùng cấu hình Balanced-45, trung vị 3 lượt cấp phát giảm từ 89,5 xuống 53,2 MiB. Thời gian là 5,123 và 5,112 giây, cả hai đều chạm ngân sách 5 giây. Cả ba lượt mới xếp đủ 49/49 trên 3 tấm, hiệu suất 59,21%. Có hai cách bố trí khác nhau giữa ba lượt. Cả 48 lượt đo qua Validator. Báo cáo cục bộ ở `artifacts/benchmarks/p1-angles.json`. Có thể tái tạo bằng lệnh bên dưới.

Bước kế tiếp P1b thử dồn toàn bộ chi tiết trên tấm cuối vào những tấm trước. Đối chiếu từng mã và số bản, số tấm, kích thước phần dư và kết quả Validator. Giữ phương án ban đầu nếu lượt thử thất bại hoặc bị hủy. Tìm commit P1a bằng `git log -1 --grep="Target fine rotations"`.

## Mốc tiếp tục v1.0.18 · P1b · 28/11/2026

Mốc trước là `d039938`. Khi đã xếp đủ số lượng trên nhiều tấm và còn thời gian, lõi thử chuyển từng bản trên tấm cuối sang các tấm trước. Vị trí thử lấy theo mép tấm và mép hộp bao của các chi tiết, kể cả vị trí nằm giữa hai ô raster. Mỗi vị trí dùng cùng phép kiểm tra contour và khe hở như tìm kiếm chính. Tất cả di chuyển được thử trên bản sao của chỉ mục hình học. Chỉ bỏ tấm cuối khi chuyển đủ mọi bản. Mỗi lượt có giới hạn 4.096 vị trí và một phần ngân sách thời gian, tối đa 75 ms cho việc tìm ứng viên.

Build Release thành công, 213/213 kiểm thử tự động đạt. Ba ca hồi quy bao phủ khe 1,25 mm và giảm 2 tấm xuống 1, chia hai bản sao sang hai tấm trước để giảm 3 tấm xuống 2, và giữ nguyên từng tọa độ khi chỉ một trong hai bản có thể chuyển. Các ca có đối chứng hủy ở đầu lượt dồn. Chương trình đo kiểm tra cả mã và số thứ tự từng bản. Trường `LastSheetFreeLengthMm` đo chiều dài dải trống suốt bề ngang ở đầu còn dư theo trục dài của tấm cuối, sau khi trừ lề.

Đối chứng A/B dùng lõi biên dịch từ `d039938` và lõi mới, cùng chương trình đo, 3 lần mỗi cấu hình. Cả 48 lượt mỗi phiên bản qua kiểm tra hình học và kiểm đếm. Với 29 DXF sản xuất, hai phiên bản xếp 49/49 trên 3 tấm, hiệu suất 59,21%. Cân bằng 90° có trung vị 1,385 → 1,519 giây, dải dư tấm cuối dài 2.560 mm ở cả hai bản. Cân bằng 45° có trung vị 5,135 → 5,141 giây, dải dư 2.500–2.560 mm ở bản trước và 2.500 mm ở cả ba lượt mới. Báo cáo cục bộ nằm ở `artifacts/benchmarks/p1b-before.json` và `artifacts/benchmarks/p1b-final.json`.

Bước kế tiếp theo lộ trình là thử sinh vị trí tiếp xúc từ biên dạng thật (NFP), bắt đầu với đa giác lồi và đối chiếu với phép kiểm tra va chạm hiện có. Các trường hợp biên lõm, cung và đặt trong lỗ cần mẫu riêng. Tìm commit P1b bằng `git log -1 --grep="Consolidate the last sheet"`.

## Mốc tiếp tục v1.0.19 · thử tiếp xúc giữa đa giác lồi · 28/11/2026

Mốc trước là `f39cd89`. Chế độ Chất lượng thử thêm tọa độ tiếp xúc khi dồn tấm cuối. Với hai contour đơn lồi, tối đa 24 đỉnh mỗi contour, lấy pháp tuyến cạnh của cả hai hình và chiếu các đỉnh để tính đường đỡ của hiệu Minkowski. Dịch đường đỡ theo khe hở rồi lấy giao với biên vùng đặt trên tấm. Các điểm này chỉ là ứng viên. Lõi vẫn xác minh vị trí với toàn bộ chi tiết trên tấm và chỉ nhận phương án khi dồn đủ số lượng. Lượt thử dùng chung giới hạn thời gian và số ứng viên của P1b.

Đây là bước đầu của NFP. Còn thiếu các điểm tiếp xúc giữa hai vật cản nằm sâu trong tấm và xử lý vùng lõm hoặc lỗ. Bước tiếp theo là thử giao giữa hai đoạn biên NFP trong lòng tấm, kiểm tra khe hở trên ca có ba chi tiết, rồi so số tấm và dải dư trên cùng bộ DXF. Tìm commit bằng `git log -1 --grep="Try convex edge contacts"`.

Đã kiểm tra khe 1,25 mm giữa hai tam giác, thứ tự đỉnh thuận/ngược, tọa độ đã dịch và việc bỏ qua biên lõm. Trong ca khe hẹp, thanh 39 × 30 mm đặt vừa tại X ≈ 31,768 mm, Y = 20 mm. Các vị trí X = 31 và 32 mm đều vi phạm khe hở.

Đối chứng chế độ Chất lượng, ngân sách 5 giây, 3 lượt mỗi cấu hình. Cả 48 lượt của mỗi phiên bản qua kiểm tra hình học và kiểm đếm. Bộ 29 DXF vẫn xếp 49/49 trên 3 tấm, hiệu suất 59,21%. Với mục tiêu 85%, trung vị ở bước 90° là 1,962 giây trước và 1,936 giây sau. Ở bước 45° là 5,128 và 5,130 giây. Báo cáo nằm tại `artifacts/benchmarks/convex-before.json` và `artifacts/benchmarks/convex-after.json`; thêm `--search-mode quality` vào lệnh đo bên dưới để chạy lại.

## v1.0.20 · vị trí trong lòng tấm

Chế độ Chất lượng thử giao của hai đường đỡ thuộc hai vật cản khác nhau, loại đường song song rồi xác minh với mọi chi tiết. 218/218 kiểm thử đạt. Bộ 29 DXF vẫn đạt 49/49, 3 tấm; 48 lượt đo hợp lệ. Mốc trước là `18d33d4`. Báo cáo `artifacts/benchmarks/convex-interior.json`.

## v1.0.21 · lỗ và đảo vật liệu · 29/11/2026

Chế độ Chất lượng thử tâm hộp bao của từng contour trong chi tiết nhiều contour, sau đó kiểm tra vật liệu thực và khe hở. Hai ca cùng lỗ vuông 22,5 mm và chi tiết 20 mm chứng minh dồn vừa ở khe 1,25 mm, và phải dùng tấm thứ hai nếu có đảo vật liệu ở giữa. Đây là phép thử vị trí cho lỗ, chưa tính toàn bộ miền IFP. Bộ 29 DXF đối chứng lấy từ Git để so đúng cùng dữ liệu. Báo cáo `artifacts/benchmarks/hole-center.json`.

## v1.0.22 · lai thứ tự xếp · 29/11/2026

Trong ba lượt cuối xen kẽ của chế độ Chất lượng, giữ một đoạn từ thứ tự tốt nhất rồi điền các bản còn lại theo thứ tự của một phương án khởi tạo khác trước khi đột biến. Kiểm thử phân biệt mã và số thứ tự từng bản. Đây là phép lai có giữ phương án tốt nhất, chưa phải thuật toán di truyền nhiều thế hệ. Báo cáo `artifacts/benchmarks/order-cross.json`.

## v1.0.23 · mô phỏng tôi luyện · 29/11/2026

Các lượt lẻ ở nửa sau của tìm kiếm Chất lượng có thể tiếp tục từ một thứ tự có phần dư kém hơn, với xác suất giảm theo chênh lệch chiều dài sử dụng và số lượt còn lại. Chỉ so các phương án có cùng số bản chưa xếp và cùng số tấm. Phương án tốt nhất được giữ riêng. 221 kiểm thử đạt, 48 lượt đối chứng qua Validator; bộ 29 DXF xếp đủ trên 3 tấm. Báo cáo `order-final.json` và `order-profile.json` trong thư mục benchmark. Ở bước 90°, lượt đo nội bộ ghi khoảng 1.231 ms tích lũy trong tìm vị trí, gồm khoảng 437 ms kiểm tra hình học.

## v1.0.24 · dừng quét khi đã đạt tọa độ tốt nhất · 29/11/2026

Ở hướng ưu tiên X, khi tìm được X = 0 hợp lệ, các hàng Y phía sau không thể cải thiện kết quả. 221/221 kiểm thử đạt. So với v1.0.23 trên cùng bộ 29 DXF, 3 lượt mỗi cấu hình, thời gian trung vị chế độ Chất lượng với mục tiêu 85% tại 90° giảm từ 1,816 xuống 1,772 giây. Ở 45° là 5,106 và 5,110 giây. Cả hai bản đạt 49/49, 3 tấm, 59,21%; dải dư cuối tấm tương ứng 2.560 và 2.440 mm. 48 lượt của bản cuối qua Validator và kiểm đếm. Báo cáo `artifacts/benchmarks/scan-final.json`.

Điểm tiếp tục: ở lượt chẩn đoán 45°, kiểm tra xung đột contour chiếm khoảng 4,1 giây tích lũy trong 4,9 giây tìm vị trí. Nên đo số cặp đoạn biên thực sự phải xét trước khi thử chỉ mục đoạn hoặc chuyển phần này sang native. Phép lai hiện kết hợp một thứ tự tốt nhất với một thứ tự khởi tạo; NFP/IFP tổng quát cho biên lõm và cung còn mở. Dữ liệu đối chứng cố định tại `artifacts/reference-29-4bf883c/dxf test`.

## v1.0.25 · kiểm tra va chạm contour · 29/11/2026

Mốc trước `84517a5`. Với contour từ 32 đoạn, lõi lưu hộp bao của mỗi 16 đoạn liên tiếp và bỏ qua cả nhóm khi hộp bao nằm ngoài vùng khe hở. Với chi tiết từ 32 contour, phép kiểm tra điểm trong vật liệu lọc contour theo dải cao độ trước khi tính chẵn/lẻ. Hai kiểm thử mới so sánh với quét đầy đủ, gồm 3.525 trường hợp quanh vành có lỗ và 4.489 điểm trên tấm có 40 lỗ. Build Release thành công, 223/223 kiểm thử đạt.

Trên 29 DXF cố định, cả 48 lượt mới qua kiểm đếm và Validator. Chế độ Chất lượng với mục tiêu 85%, bước 45°, giữ nguyên chữ ký bố trí, 49/49 bản, 3 tấm, 59,21%. Trung vị ba lượt xác minh giảm 315 → 213 ms; tìm phương án 5,112 → 5,079 giây, vẫn chạm ngân sách. Lượt đo chẩn đoán riêng bỏ qua 199.098.075 cặp đoạn. Ở 90°, xác minh giảm 203 → 175 ms nhưng tìm phương án tăng 1,453 → 1,743 giây. Nên đo xen kẽ nhiều lượt ở 90° trước khi kết luận về tốc độ tổng thể. Báo cáo trong `artifacts/benchmarks/collision-before.json`, `collision-final.json` và `collision-final-profile.json`. Để chạy lại dùng dữ liệu tại `artifacts/reference-29-4bf883c/dxf test` và thêm `--search-mode quality`.

## Hoàn thiện hình học · 29/11/2026

Sau bước tâm lỗ, chế độ Chất lượng thử tiếp xúc theo pháp tuyến của các đoạn biên thật, gồm cạnh lõm và dây cung của lỗ. Cả hai phía đều qua phép kiểm tra vật liệu đầy đủ trước khi dồn tấm. Hai ca hồi quy tìm được vị trí vừa khe 2 mm trong rãnh chữ C và lỗ tròn lệch tâm. Đây là tìm ứng viên hữu hạn, không bảo đảm tìm được mọi vị trí hợp lệ.

Benchmark nhận `--combined "dxf test/test.dxf"` qua chính dịch vụ tách, ghi và đọc lại DXF của ứng dụng. Bản vẽ người dùng cung cấp có 60 nhãn/60 hình. Hai mã DB-X2.2-TG-T36 và Villa-T22 cần đối chiếu nên không tự đưa vào đơn. Bộ dùng để đo là 58 mã, 65 bản SS400 1,5 mm. Bản đối chứng v1.0.25 ở 90° dùng 10 tấm 3000 × 1250 mm. Bộ 29 DXF cũ được đo riêng.

## Chốt chiến lược Chất lượng · 29/11/2026

Thử riêng none / crossover / annealing / both, cùng ngân sách 5 giây. Với DXF tổng, số tấm đều là 10. Dải dư cuối tấm ở 90° lần lượt 1.329 / 1.712 / 1.329 / 1.062 mm; ở 45° là 1.543 / 1.712 / 1.631 / 1.316 mm. Bộ 29 DXF dùng 3 tấm với cả bốn cấu hình; dải dư 45° dao động 2.440–2.450 mm. Chọn crossover mặc định cho Chất lượng theo hai bộ này. Đo lại với `--orders none|crossover|annealing|both` và `--angle 45|90`. Đây là so sánh các cách tìm thứ tự hiện có trên hai đơn cụ thể.

## Chạy lại phép đo

### Nghiệm thu v1.0.26 · 29/11/2026

Hai mốc triển khai là `331d682` (hình học và nhập DXF tổng) và `299e08d` (chọn chiến lược tìm thứ tự). Bản Release đạt 225/225 kiểm thử. Đo xen kẽ các phiên bản với ngân sách 5 giây, ba lượt cho mỗi tổ hợp. Cả 30 kết quả đều xếp đủ số lượng đầu vào và qua kiểm tra hình học.

| Bộ dữ liệu | Bước xoay | Trung vị tìm phương án v1.0.25 → v1.0.26 | Dải dư cuối tấm (mm) | Kết quả v1.0.26 |
|---|---:|---:|---:|---|
| DXF tổng | 90° | 2,629 → 2,182 giây | 1.062 → 1.712 | 65 bản, 10 tấm, 72,81% |
| DXF tổng | 45° | 4,025 → 3,601 giây | 1.316 → 1.712 | 65 bản, 10 tấm, 72,81% |
| 29 DXF | 90° | 1,789 → 1,780 giây | 2.560 → 2.560 | 49 bản, 3 tấm, 59,21% |
| 29 DXF | 45° | 5,094 → 5,090 giây | 2.440 → 2.440 | 49 bản, 3 tấm, 59,21% |

Ở 90° trên 29 DXF, trung vị v1.0.24 là 1,858 giây. Phép đo xen kẽ lần này chưa tái hiện mức chậm đi ghi ở mốc v1.0.25. Ở 45° bộ này vẫn dùng hết ngân sách tìm kiếm. Giữ lõi C# trong đợt này. Muốn quyết định chuyển phần kiểm tra va chạm sang native cần đo riêng trên nhiều đơn sản xuất hơn.

Tệp DXF tổng dùng để đối chiếu có SHA-256 `30C9186899DD487CA6332431DCD9F101FF40BB790176CEA0A63C46ADC9A40E71`. Báo cáo từng lượt ở `artifacts/benchmarks/release26-*.json`. Để chạy lại trên cả hai bộ dữ liệu, dùng lệnh dưới và thay 90 bằng 45 cho bước xoay còn lại.

```powershell
dotnet tests/CycloneNest2D.Performance/bin/Release/net10.0/CycloneNest2D.Performance.dll --combined "dxf test/test.dxf" --dxf "artifacts/reference-29-4bf883c/dxf test" --search-mode quality --angle 90 --sheet-width 3000 --sheet-height 1250 --max-seconds 5 --repeat 3 --output artifacts/benchmarks/acceptance-repeat
```

```powershell
dotnet build CycloneNest2D.sln -c Release -m:1
dotnet test CycloneNest2D.sln -c Release --no-build -m:1
dotnet tests/CycloneNest2D.Performance/bin/Release/net10.0/CycloneNest2D.Performance.dll --quick --dxf "dxf test" --sheet-width 3000 --sheet-height 1250 --max-seconds 5 --repeat 3 --output artifacts/benchmarks/nesting-current
```
