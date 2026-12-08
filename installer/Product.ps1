# Keep this family identifier across releases. Each three-part version has its own product.
$upgradeCode = '{CE2A84AC-5739-42D9-B36D-11F4B5445158}'
Row Property UpgradeCode $upgradeCode
Row Property ProductCode (StableGuid "product/$version")
Row Property ProductName 'Cyclone Nest2D'
Row Property ProductVersion $version
Row Property ProductLanguage '1066'
Row Property Manufacturer $author
Row Property ALLUSERS '1'
Row Property ARPPRODUCTICON 'Cyclone.ico'
Row Property ARPCOMMENTS "© $year $author. Phần mềm xếp chi tiết DXF trên tấm."
Row Property SecureCustomProperties 'INSTALLFOLDER;OLDERPRODUCTS;NEWERPRODUCTS;SAVEDPATH'
Row Property DefaultUIFont Normal
Row Property DialogCaption '[ProductName] [ProductVersion]'
Row Upgrade $upgradeCode '0.0.0' $version $null 1 $null OLDERPRODUCTS
Row Upgrade $upgradeCode $version $null $null 2 $null NEWERPRODUCTS
Row LaunchCondition 'Installed OR NOT NEWERPRODUCTS' 'Máy đã có Cyclone Nest2D phiên bản mới hơn.'
Row LaunchCondition 'Installed OR VersionNT64' 'Cyclone Nest2D yêu cầu Windows 64 bit.'
Row Directory TARGETDIR $null SourceDir
Row Directory ProgramFiles64Folder TARGETDIR '.'
Row Directory INSTALLFOLDER ProgramFiles64Folder 'CYCLONE|Cyclone Nest2D'
Row Directory ProgramMenuFolder TARGETDIR '.'
Row Directory MenuFolder ProgramMenuFolder 'CYCLONE|Cyclone Nest2D'
Row Directory SystemFolder TARGETDIR '.'
Row Feature Main $null 'Cyclone Nest2D' $null 1 1 INSTALLFOLDER 0
Row Icon 'Cyclone.ico' (Get-Item "$root\src\CycloneNest2D.Desktop\Assets\CycloneNest.ico")
Row Media 1 $manifest.Count $null '#app.cab' $null $null
Row _Streams 'app.cab' (Get-Item "$work\app.cab")

$directories = @{}
function DirectoryId([string]$relative) {
    if (!$relative) { return 'INSTALLFOLDER' }
    if (!$directories.ContainsKey($relative)) {
        $parent = DirectoryId ([IO.Path]::GetDirectoryName($relative))
        $id = 'D' + (StableId $relative)
        $directories[$relative] = $id
        Row Directory $id $parent ([IO.Path]::GetFileName($relative))
    }
    return $directories[$relative]
}
$index = 0
foreach ($entry in $manifest) {
    $index++
    $file = $entry.File
    $directory = DirectoryId ([IO.Path]::GetDirectoryName($entry.Path))
    $component = 'C' + $entry.Id
    Row Component $component (StableGuid "file/$($entry.Path)") $directory 256 $null $entry.Key
    Row FeatureComponents Main $component
    $fileVersion = $null
    $info = $file.VersionInfo
    if ($info.FileVersion) {
        $fileVersion = '{0}.{1}.{2}.{3}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart,$info.FilePrivatePart
    } else {
        $hash = $installer.FileHash($file.FullName,0)
        Row MsiFileHash $entry.Key 0 ($hash.IntegerData(1)) ($hash.IntegerData(2)) ($hash.IntegerData(3)) ($hash.IntegerData(4))
    }
    $fileName = ('A{0:D6}.BIN|{1}' -f $index,$file.Name)
    Row File $entry.Key $component $fileName $file.Length $fileVersion $null 512 $index
    if ($entry.Path -eq 'CycloneNest2D.exe') {
        Row Shortcut StartApp MenuFolder 'CYCLONE|Cyclone Nest2D' $component Main $null 'Mở Cyclone Nest2D' $null 'Cyclone.ico' 0 1 INSTALLFOLDER $null $null $null $null
    }
}
$regKey = 'Software\Cyclone Nest2D\Setup'
Row Component SetupData (StableGuid 'registry/installfolder') INSTALLFOLDER 260 $null InstallPath
Row FeatureComponents Main SetupData
Row Registry InstallPath 2 $regKey InstallLocation '[INSTALLFOLDER]' SetupData
Row RegLocator ExistingDir 2 $regKey InstallLocation 18
Row AppSearch SAVEDPATH ExistingDir
Row CustomAction RestorePath 51 INSTALLFOLDER '[SAVEDPATH]' $null
Row CustomAction SetInstallLocation 51 ARPINSTALLLOCATION '[INSTALLFOLDER]' $null
Row Shortcut UninstallApp MenuFolder 'REMOVE|Gỡ Cyclone Nest2D' SetupData '[SystemFolder]msiexec.exe' '/x [ProductCode]' 'Gỡ cài đặt Cyclone Nest2D' $null $null $null 1 SystemFolder $null $null $null $null

foreach ($seq in 'InstallUISequence','InstallExecuteSequence') {
    Row $seq FindRelatedProducts $null 25
    Row $seq AppSearch $null 50
    Row $seq LaunchConditions $null 100
    Row $seq RestorePath 'SAVEDPATH AND (Installed OR NOT INSTALLFOLDER)' 750
    Row $seq CostInitialize $null 800
    Row $seq FileCost $null 900
    Row $seq CostFinalize $null 1000
    Row $seq MigrateFeatureStates $null 1200
}
Row InstallUISequence SetupDlg 'NOT Installed AND NOT (RESUME OR Preselected OR REMOVE OR REINSTALL)' 1250
Row InstallUISequence MaintenanceDlg 'Installed AND NOT (RESUME OR Preselected OR REMOVE OR REINSTALL)' 1260
Row InstallUISequence ProgressDlg $null 1280
Row InstallUISequence ExecuteAction $null 1300
Row InstallUISequence SuccessDlg $null -1
Row InstallUISequence CancelledDlg $null -2
Row InstallUISequence FailedDlg $null -3
Row InstallExecuteSequence SetInstallLocation $null 1300
Row InstallExecuteSequence RemoveExistingProducts 'OLDERPRODUCTS' 1501
Row InstallExecuteSequence UnpublishFeatures $null 1800
Row InstallExecuteSequence RemoveShortcuts $null 3200
Row InstallExecuteSequence RemoveRegistryValues $null 2600
Row InstallExecuteSequence RemoveFiles $null 3500
Row InstallExecuteSequence WriteRegistryValues $null 5000
Row InstallExecuteSequence RegisterUser $null 6000
foreach ($seq in 'InstallExecuteSequence','AdvtExecuteSequence') {
    Row $seq InstallValidate $null 1400
    Row $seq InstallInitialize $null 1500
    Row $seq ProcessComponents $null 1600
    Row $seq CreateShortcuts $null 4500
    Row $seq RegisterProduct $null 6100
    Row $seq PublishFeatures $null 6300
    Row $seq PublishProduct $null 6400
    Row $seq InstallFinalize $null 6600
}
foreach ($seq in 'AdminUISequence','AdminExecuteSequence','AdvtExecuteSequence') {
    Row $seq CostInitialize $null 800
    if ($seq -ne 'AdvtExecuteSequence') { Row $seq FileCost $null 900 }
    Row $seq CostFinalize $null 1000
}
Row AdminUISequence ExecuteAction $null 1300
Row AdminExecuteSequence InstallValidate $null 1400
Row AdminExecuteSequence InstallInitialize $null 1500
Row AdminExecuteSequence InstallAdminPackage $null 3900
Row AdminExecuteSequence InstallFinalize $null 6600
foreach ($seq in 'AdminExecuteSequence','InstallExecuteSequence') { Row $seq InstallFiles $null 4000 }

