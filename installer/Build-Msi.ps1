[CmdletBinding()]
param([switch]$Offline)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\CycloneNest2D.Desktop\CycloneNest2D.Desktop.csproj'
$metadata = ([xml](Get-Content -LiteralPath $project -Raw -Encoding UTF8)).Project.PropertyGroup
$version = $metadata.Version
$author = $metadata.Authors
$year = $metadata.ReleaseDate.Split('/')[-1]
if ($version -notmatch '^\d+\.\d+\.\d+$' -or !$author) { throw 'Missing MSI version or author.' }
$out = Join-Path $root 'artifacts\installer'
$work = Join-Path $root ('artifacts\msi-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $work 'publish'
New-Item -ItemType Directory -Force -Path $work,$out | Out-Null
$packageName = "CycloneNest2D-$version-win-x64-Setup.msi"
$msi = Join-Path $work $packageName
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$options = @()
if ($Offline) { $options = @('-p:NuGetAudit=false','--ignore-failed-sources') }
& dotnet publish $project -c Release -r win-x64 --self-contained true -o $publish -m:1 -p:UseSharedCompilation=false @options
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
foreach ($name in 'CycloneNest2D.exe','CycloneNest2D.dll','coreclr.dll','PresentationFramework.dll','LICENSE.txt','Licenses\PDFsharp-WPF.txt') {
    if (!(Test-Path -LiteralPath (Join-Path $publish $name) -PathType Leaf)) { throw "Missing $name" }
}
if ((Get-Item "$publish\CycloneNest2D.exe").VersionInfo.FileVersion -ne "$version.0") { throw 'Desktop version mismatch.' }

# Keep the cabinet independent of absolute paths and of the build computer's code page.
$files = @(Get-ChildItem -LiteralPath $publish -Recurse -File | Where-Object Extension -ne '.pdb' | Sort-Object FullName)
$ddf = @('.OPTION EXPLICIT','.Set CabinetNameTemplate=app.cab','.Set DiskDirectoryTemplate=.',
         '.Set MaxDiskSize=0','.Set MaxCabinetSize=0','.Set FolderSizeThreshold=0',
         '.Set Cabinet=ON','.Set Compress=ON','.Set CompressionType=MSZIP')
$sha = [Security.Cryptography.SHA256]::Create()
function StableId([string]$key) {
    $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key.ToLowerInvariant()))
    [BitConverter]::ToString($bytes,0,16).Replace('-','')
}
function StableGuid([string]$key) {
    ([guid](StableId "CycloneNest2D.x64/$key")).ToString('B').ToUpperInvariant()
}
$manifest = foreach ($file in $files) {
    $path = $file.FullName.Substring($publish.Length+1)
    if ($path -match '[^\x20-\x7e]') { throw "Unsupported cabinet source name $path" }
    $id = StableId $path
    [pscustomobject]@{ File=$file; Path=$path; Id=$id; Key="F$id" }
}
$ddf += @($manifest | ForEach-Object { '"{0}" {1}' -f $_.Path,$_.Key })
$ddf | Set-Content -LiteralPath "$work\app.ddf" -Encoding Ascii
Push-Location $work
try {
    & makecab.exe /F app.ddf /D "SourceDir=$publish" > cabinet.log
    if ($LASTEXITCODE -ne 0 -or !(Test-Path app.cab)) { Get-Content cabinet.log -Tail 8; throw 'Cabinet creation failed.' }
} finally { Pop-Location }
. "$PSScriptRoot\Database.ps1"
. "$PSScriptRoot\Product.ps1"
. "$PSScriptRoot\Dialogs.ps1"
$db.Commit()
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
& "$PSScriptRoot\Test-Msi.ps1" -Path $msi -Payload $publish
Copy-Item -LiteralPath $msi -Destination $out -Force
$result = Join-Path $out $packageName
$stream = [IO.File]::OpenRead($result)
try {
    $digest = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')
    Write-Host "$result`nSHA-256  $digest"
} finally {
    $stream.Dispose()
    $sha.Dispose()
}

