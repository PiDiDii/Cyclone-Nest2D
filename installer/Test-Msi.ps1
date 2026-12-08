[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path, [string]$Payload)
$ErrorActionPreference = 'Stop'
$path = (Resolve-Path -LiteralPath $Path).Path
$engine = New-Object -ComObject WindowsInstaller.Installer
$database = $engine.OpenDatabase($path,0)
function ReadColumn([string]$query) {
    $queryView = $database.OpenView($query)
    try {
        [void]$queryView.Execute()
        while ($item = $queryView.Fetch()) { $item.StringData(1) }
    } finally { [void]$queryView.Close() }
}
function AssertField($table,$column,$where,$expected) {
    $query = 'SELECT `{0}` FROM `{1}` WHERE {2}' -f $column,$table,$where
    $found = @(ReadColumn $query)
    if ($found.Count -ne 1 -or $found[0] -cne $expected) { throw "$query expected $expected, got $found" }
}
$meta = ([xml](Get-Content -LiteralPath "$PSScriptRoot\..\src\CycloneNest2D.Desktop\CycloneNest2D.Desktop.csproj" -Raw -Encoding UTF8)).Project.PropertyGroup
$info = $database.SummaryInformation(0)
if ($info.Property(7) -ne 'x64;1066' -or !$info.Property(9) -or $info.Property(4).Normalize() -cne $meta.Authors) {
    throw 'Invalid MSI template, package code or author.'
}
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($info)
AssertField Property Value "Property='Manufacturer'" $meta.Authors
AssertField Property Value "Property='ProductVersion'" $meta.Version
AssertField Property Value "Property='UpgradeCode'" '{CE2A84AC-5739-42D9-B36D-11F4B5445158}'
AssertField Control Text "Dialog_='SetupDlg' AND Control='Quick'" '{\Section}Hướng dẫn nhanh'
AssertField Control Property "Dialog_='SetupDlg' AND Control='Path'" INSTALLFOLDER
AssertField ControlCondition Condition "Dialog_='SetupDlg' AND Control_='Path' AND Action='Disable'" Installed
foreach ($buttonName in 'Install','Repair','Uninstall') {
    AssertField Control Text "Dialog_='SetupDlg' AND Control='$buttonName'" "&$buttonName"
    $disabled = if ($buttonName -eq 'Install') { 'Installed' } else { 'NOT Installed' }
    AssertField ControlCondition Condition "Dialog_='SetupDlg' AND Control_='$buttonName' AND Action='Disable'" $disabled
}
AssertField ControlEvent Argument "Dialog_='SetupDlg' AND Control_='Install' AND Event='SetTargetPath'" INSTALLFOLDER
AssertField ControlEvent Argument "Dialog_='MaintenanceDlg' AND Control_='Repair' AND Event='ReinstallMode'" amus
AssertField ControlEvent Argument "Dialog_='MaintenanceDlg' AND Control_='Repair' AND Event='Reinstall'" ALL
AssertField ControlEvent Argument "Dialog_='MaintenanceDlg' AND Control_='Uninstall' AND Event='NewDialog'" ConfirmRemove
AssertField ControlEvent Argument "Control_='Remove' AND Event='Remove'" ALL
AssertField ControlEvent Argument "Control_='Remove' AND Event='[REMOVE]'" ALL
AssertField ControlEvent Argument "Dialog_='MaintenanceDlg' AND Control_='Repair' AND Event='[REINSTALL]'" ALL
AssertField Shortcut Arguments "Shortcut='UninstallApp'" '/x [ProductCode]'
AssertField Registry Value "Registry='InstallPath'" '[INSTALLFOLDER]'
AssertField Media Cabinet 'DiskId=1' '#app.cab'
AssertField _Streams Name "Name='app.cab'" 'app.cab'
$names = @(ReadColumn 'SELECT `FileName` FROM `File`' | ForEach-Object { ($_ -split '\|')[-1] })
foreach ($essential in 'CycloneNest2D.exe','coreclr.dll','PresentationFramework.dll','LICENSE.txt','PDFsharp-WPF.txt') {
    if ($essential -notin $names) { throw "Missing $essential" }
}
if ($Payload) {
    $sourceNames = @(Get-ChildItem -LiteralPath $Payload -Recurse -File | Where-Object Extension -ne '.pdb' | ForEach-Object Name)
    if (Compare-Object $names $sourceNames) { throw 'MSI manifest differs from publish output.' }
}
Write-Host "OK: metadata, Unicode, UI, maintenance actions, shortcuts, cabinet and $($names.Count) files."
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
# Open a detached session. Never run ExecuteAction or start an installation.
$engine.UILevel = 2
$session = $engine.OpenPackage($path,1)
foreach ($action in 'AppSearch','CostInitialize','FileCost','CostFinalize') {
    if ($session.DoAction($action) -ne 1) { throw "MSI action failed: $action" }
}
if (!$session.Property('INSTALLFOLDER')) { throw 'No default target directory.' }
Write-Host "OK: Windows Installer resolved $($session.Property('INSTALLFOLDER'))"
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($session)
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($engine)

