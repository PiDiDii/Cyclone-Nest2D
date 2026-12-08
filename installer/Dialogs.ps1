# Dialog units scale with the user's system font. All three operations stay visible.
Row TextStyle Normal 'Segoe UI' 9 3156000 0
Row TextStyle Title 'Segoe UI' 15 7416863 1
Row TextStyle Section 'Segoe UI' 10 7955456 1
Row TextStyle Note 'Segoe UI' 9 6309952 0
$caption = '[ProductName]  [ProductVersion]  ·  Windows x64'
function Label($dialog,$id,$x,$y,$w,$h,$text) {
    Row Control $dialog $id Text $x $y $w $h 3 $null $text $null $null
}
function Button($dialog,$id,$x,$y,$width,$title,$next) {
    Row Control $dialog $id PushButton $x $y $width 22 3 $null $title $next $null
}
function Publish($dialog,$id,$event,$argument,$order,$condition='1') {
    Row ControlEvent $dialog $id $event $argument $condition $order
}
foreach ($mainDialog in 'SetupDlg','MaintenanceDlg') {
    $first = if ($mainDialog -eq 'SetupDlg') { 'Path' } else { 'Repair' }
    $default = if ($mainDialog -eq 'SetupDlg') { 'Install' } else { 'Repair' }
    Row Dialog $mainDialog 50 50 396 316 3 $caption $first $default Close
    Label $mainDialog Title 20 11 355 24 '{\Title}Cyclone Nest2D'
    Label $mainDialog Copyright 20 39 360 16 ("© $year $author   ·   Bảo lưu mọi quyền   ·   Phiên bản [ProductVersion]")
    Label $mainDialog Rights 20 56 360 15 '{\Note}Dành cho người dùng nội bộ được cấp phép. Xem LICENSE.txt sau khi cài.'
    Row Control $mainDialog Line1 Line 20 77 356 1 1 $null $null $null $null
    Label $mainDialog Quick 20 86 355 17 '{\Section}Hướng dẫn nhanh'
    Label $mainDialog Step1 20 108 356 15 '1.   Trong tab Chi tiết, chọn Thêm DXF hoặc kéo tệp DXF vào cửa sổ.'
    Label $mainDialog Step2 20 125 356 15 '2.   Chọn vật liệu, độ dày và khổ tấm. Đánh dấu các chi tiết cần xếp.'
    Label $mainDialog Step3 20 142 356 15 '3.   Nhấn F5 để chạy AutoNest. Kiểm tra bố trí trước khi xuất DXF hoặc PDF.'
    Label $mainDialog FolderTitle 20 166 356 16 '{\Section}Thư mục cài đặt'
    Row Control $mainDialog Path PathEdit 20 186 356 18 3 INSTALLFOLDER $null Install $null
    Label $mainDialog FreshNote 20 211 356 32 '{\Note}Có thể sửa đường dẫn trước khi nhấn Install. Nếu máy có bản cài dùng mã cũ, hãy gỡ bản đó trong Cài đặt Windows trước khi tiếp tục.'
    Label $mainDialog InstalledNote 20 211 356 32 '{\Note}Đã cài phiên bản này. Chọn Repair để khôi phục tệp ứng dụng hoặc Uninstall để gỡ. Thư mục cài đặt được giữ nguyên khi sửa.'
    Row ControlCondition $mainDialog FreshNote Hide 'Installed'
    Row ControlCondition $mainDialog InstalledNote Hide 'NOT Installed'
    Row Control $mainDialog Line2 Line 20 248 356 1 1 $null $null $null $null
    Button $mainDialog Install 20 262 109 '&Install' Uninstall
    Button $mainDialog Uninstall 143 262 109 '&Uninstall' Repair
    Button $mainDialog Repair 267 262 109 '&Repair' Path
    Label $mainDialog InstallLabel 20 288 109 16 '{\Note}Cài đặt'
    Label $mainDialog RemoveLabel 143 288 109 16 '{\Note}Gỡ cài đặt'
    Label $mainDialog RepairLabel 267 288 109 16 '{\Note}Sửa chữa'
    # Escape and the title-bar X share the hidden cancel control.
    Row Control $mainDialog Close PushButton 0 0 1 1 2 $null 'Đóng' $null $null
    Publish $mainDialog Close EndDialog Exit 1
    foreach ($id in 'Install','Path') { Row ControlCondition $mainDialog $id Disable 'Installed' }
    foreach ($id in 'Uninstall','Repair') { Row ControlCondition $mainDialog $id Disable 'NOT Installed' }
    Publish $mainDialog Install SetTargetPath INSTALLFOLDER 1 'NOT Installed'
    Publish $mainDialog Install EndDialog Return 2 'NOT Installed'
    Publish $mainDialog Repair ReinstallMode amus 1 'Installed'
    Publish $mainDialog Repair Reinstall ALL 2 'Installed'
    Publish $mainDialog Repair '[REINSTALL]' ALL 3 'Installed'
    Publish $mainDialog Repair EndDialog Return 4 'Installed'
    Publish $mainDialog Uninstall NewDialog ConfirmRemove 1 'Installed'
}

Row Dialog ConfirmRemove 50 50 350 146 3 $caption Back Back Back
Label ConfirmRemove Title 18 14 318 24 '{\Title}Gỡ Cyclone Nest2D?'
Label ConfirmRemove Info 18 48 318 41 'Windows sẽ gỡ ứng dụng và các lối tắt. Bộ gỡ không xóa bản vẽ DXF, dự án .nest2d hoặc tệp xuất của người dùng.'
Button ConfirmRemove Back 118 104 96 'Quay lại' Remove
Button ConfirmRemove Remove 224 104 106 'Gỡ cài đặt' Back
Publish ConfirmRemove Back NewDialog MaintenanceDlg 1
Publish ConfirmRemove Remove Remove ALL 1 'Installed'
Publish ConfirmRemove Remove '[REMOVE]' ALL 2 'Installed'
Publish ConfirmRemove Remove EndDialog Return 3 'Installed'

Row Dialog ProgressDlg 50 50 350 113 1 $caption Heading $null $null
Label ProgressDlg Heading 18 15 315 23 '{\Title}Cyclone Nest2D'
Label ProgressDlg Status 18 46 315 18 'Windows đang thực hiện yêu cầu. Vui lòng chờ…'
Row Control ProgressDlg Bar ProgressBar 18 74 314 12 65537 $null $null $null $null
Row EventMapping ProgressDlg Bar SetProgress Progress
function FinishDialog($id,$title,$message) {
    Row Dialog $id 50 50 350 144 3 $caption Done Done Done
    Label $id Heading 18 14 315 26 ("{\Title}" + $title)
    Label $id Info 18 50 315 40 $message
    Button $id Done 233 104 98 'Đóng' Done
    Publish $id Done EndDialog Return 1
}
FinishDialog SuccessDlg 'Đã hoàn tất' 'Windows đã hoàn tất thao tác với Cyclone Nest2D.'
FinishDialog CancelledDlg 'Đã hủy thao tác' 'Có thể mở lại bộ cài khi sẵn sàng.'
FinishDialog FailedDlg 'Không thể hoàn tất' 'Hãy đóng Cyclone Nest2D, kiểm tra đường dẫn và quyền cài đặt, sau đó thử lại.'


