# Native Windows Installer database. The IDT headers define the MSI column types and keys.
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase($msi,3)
[IO.File]::WriteAllText("$work\encoding.idt", "`r`n`r`n65001`t_ForceCodepage`r`n", [Text.Encoding]::ASCII)
$db.Import($work,'encoding.idt')
$summary = $db.SummaryInformation(12)
# SummaryInformation uses a signed 16-bit code page. CP1258 stores tone marks separately.
$summaryAuthor = $author.Replace('ạ',"a$([char]0x323)").Replace('ứ',"ư$([char]0x301)")
$summary.Property(1) = 1258
$summary.Property(2) = 'Installation Database'
$summary.Property(3) = "Cyclone Nest2D $version (x64)"
$summary.Property(4) = $summaryAuthor
$summary.Property(5) = 'Installer, MSI, Cyclone Nest2D'
$summary.Property(6) = "© $year $summaryAuthor"
$summary.Property(7) = 'x64;1066'
$summary.Property(9) = [guid]::NewGuid().ToString('B').ToUpperInvariant()
$summary.Property(14) = 500
$summary.Property(15) = 2
$summary.Property(18) = 'Cyclone Nest2D'
$summary.Property(19) = 2
$summary.Persist()
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary)

$sql = @{}
function Table($name, $columns, $types, $keys) {
    $fields = $columns.Split(' ')
    $header = @($columns,$types,"$name $keys") -replace ' ',"`t"
    $header | Set-Content -LiteralPath "$work\schema.idt" -Encoding Ascii
    $db.Import($work,'schema.idt')
    $sql[$name] = 'INSERT INTO `{0}` (`{1}`) VALUES ({2})' -f $name,($fields -join '`,`'),((@('?') * $fields.Count) -join ',')
}
function Row($name) {
    $values = $args
    $record = $installer.CreateRecord($values.Count)
    $view = $db.OpenView($sql[$name])
    try {
        for ($n=0; $n -lt $values.Count; $n++) {
            $value = $values[$n]
            if ($null -eq $value) { continue }
            if ($value -is [IO.FileInfo]) { $record.SetStream(($n+1),$value.FullName) }
            elseif ($value -is [int] -or $value -is [long]) { $record.IntegerData(($n+1)) = [int]$value }
            else { $record.StringData(($n+1)) = [string]$value }
        }
        [void]$view.Execute($record)
    } catch {
        throw "Cannot insert $name ($($values -join ', ')): $_"
    } finally {
        [void]$view.Close()
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record)
    }
}
$sql['_Streams'] = 'INSERT INTO `_Streams` (`Name`,`Data`) VALUES (?,?)'
Table Property 'Property Value' 's72 l0' Property
Table Directory 'Directory Directory_Parent DefaultDir' 's72 S72 l255' Directory
Table Feature 'Feature Feature_Parent Title Description Display Level Directory_ Attributes' 's38 S38 L64 L255 I2 i2 S72 i2' Feature
Table Component 'Component ComponentId Directory_ Attributes Condition KeyPath' 's72 S38 s72 i2 S255 S72' Component
Table FeatureComponents 'Feature_ Component_' 's38 s72' 'Feature_ Component_'
Table File 'File Component_ FileName FileSize Version Language Attributes Sequence' 's72 s72 l255 i4 S72 S20 I2 i4' File
Table MsiFileHash 'File_ Options HashPart1 HashPart2 HashPart3 HashPart4' 's72 i2 i4 i4 i4 i4' File_
Table Media 'DiskId LastSequence DiskPrompt Cabinet VolumeLabel Source' 'i2 i4 L64 S255 S32 S72' DiskId
Table Icon 'Name Data' 's72 v0' Name
Table Shortcut 'Shortcut Directory_ Name Component_ Target Arguments Description Hotkey Icon_ IconIndex ShowCmd WkDir DisplayResourceDLL DisplayResourceId DescriptionResourceDLL DescriptionResourceId' 's72 s72 l128 s72 s72 S255 L255 I2 S72 I2 I2 S72 S255 I2 S255 I2' Shortcut
Table Registry 'Registry Root Key Name Value Component_' 's72 i2 l255 L255 L0 s72' Registry
Table RegLocator 'Signature_ Root Key Name Type' 's72 i2 s255 S255 I2' Signature_
Table AppSearch 'Property Signature_' 's72 s72' 'Property Signature_'
Table Signature 'Signature FileName MinVersion MaxVersion MinSize MaxSize MinDate MaxDate Languages' 's72 s255 S20 S20 I4 I4 I4 I4 S255' Signature
Table CustomAction 'Action Type Source Target ExtendedType' 's72 i2 S72 S255 I4' Action
Table Upgrade 'UpgradeCode VersionMin VersionMax Language Attributes Remove ActionProperty' 's38 S20 S20 S255 i4 S255 s72' 'UpgradeCode VersionMin VersionMax Language Attributes'
Table LaunchCondition 'Condition Description' 's255 l255' Condition
foreach ($sequence in 'InstallUISequence','InstallExecuteSequence','AdminUISequence','AdminExecuteSequence','AdvtExecuteSequence') {
    Table $sequence 'Action Condition Sequence' 's72 S255 I2' Action
}
Table Dialog 'Dialog HCentering VCentering Width Height Attributes Title Control_First Control_Default Control_Cancel' 's72 i2 i2 i2 i2 I4 L128 s50 S50 S50' Dialog
Table Control 'Dialog_ Control Type X Y Width Height Attributes Property Text Control_Next Help' 's72 s50 s20 i2 i2 i2 i2 I4 S50 L0 S50 L50' 'Dialog_ Control'
Table ControlEvent 'Dialog_ Control_ Event Argument Condition Ordering' 's72 s50 s50 l255 S255 I2' 'Dialog_ Control_ Event Argument Condition'
Table ControlCondition 'Dialog_ Control_ Action Condition' 's72 s50 s50 s255' 'Dialog_ Control_ Action Condition'
Table EventMapping 'Dialog_ Control_ Event Attribute' 's72 s50 s50 s50' 'Dialog_ Control_ Event'
Table TextStyle 'TextStyle FaceName Size Color StyleBits' 's72 s32 i2 I4 I2' TextStyle

