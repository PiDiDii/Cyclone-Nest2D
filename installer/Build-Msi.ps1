$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/CycloneNest2D.Desktop/CycloneNest2D.Desktop.csproj'
$version = (Select-Xml -LiteralPath $project -XPath '/Project/PropertyGroup/Version').Node.InnerText
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw 'The desktop project version must have three numeric parts for MSI packaging.'
}

$output = New-Item -ItemType Directory -Force -Path (Join-Path $root 'artifacts/installer')
$tools = Join-Path $output.FullName 'tools'
$wix = Join-Path $tools 'wix.exe'
if (-not (Test-Path -LiteralPath $wix)) {
    dotnet tool install wix --version 6.0.2 --tool-path $tools
    if ($LASTEXITCODE -ne 0) { throw 'WiX installation failed.' }
}

# Publish to an empty directory so removed files cannot enter a new installer.
$staging = New-Item -ItemType Directory -Path (Join-Path $output.FullName ([guid]::NewGuid().ToString()))
try {
    $payload = Join-Path $staging.FullName 'publish'
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $payload
    if ($LASTEXITCODE -ne 0) { throw 'Publishing the desktop application failed.' }

    $name = "CycloneNest2D-$version-win-x64.msi"
    $stagedMsi = Join-Path $staging.FullName $name
    $icon = Join-Path (Split-Path -Parent $project) 'Assets/CycloneNest.ico'
    & $wix build (Join-Path $PSScriptRoot 'CycloneNest2D.wxs') -arch x64 -pdbtype none -d "ProductVersion=$version" -d "Payload=$payload" -d "AppIcon=$icon" -out $stagedMsi
    if ($LASTEXITCODE -ne 0) { throw 'Building the MSI failed.' }

    $destination = Join-Path $output.FullName $name
    Move-Item -LiteralPath $stagedMsi -Destination $destination -Force
    Get-FileHash -LiteralPath $destination -Algorithm SHA256
}
finally {
    $resolvedStaging = (Resolve-Path -LiteralPath $staging.FullName).ProviderPath
    if ([IO.Path]::GetDirectoryName($resolvedStaging) -eq $output.FullName) {
        Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
    }
}
