# Makes artifacts\Cactus-Desktop-<version>-setup.exe.
# Needs the .NET SDK. The compiler of Inno Setup is downloaded from nuget.org once and not installed.
param([switch]$Test) # Makes an installer with other names, which leaves an installed Cactus alone
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { 'dotnet' } else { "$env:USERPROFILE\.dotnet\dotnet.exe" }
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version

$innoVersion = '7.1.1'
$innoHash = '116cc1548c861f2f9bb9aef9b3017ed834e49804b6435853a8b6ba2e8f76ba67'
$inno = Join-Path $artifacts "tools\inno-$innoVersion"
if (-not (Test-Path "$inno\tools\ISCC.exe")) {
    $package = "$inno.zip"
    New-Item -ItemType Directory (Split-Path $inno) -Force | Out-Null
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/tools.innosetup/$innoVersion/tools.innosetup.$innoVersion.nupkg" -OutFile $package -UseBasicParsing
    if ((Get-FileHash $package -Algorithm SHA256).Hash -ne $innoHash) { Remove-Item $package; throw 'The downloaded Inno Setup is not the expected file.' }
    Expand-Archive $package $inno -Force
    Remove-Item $package
}

# An empty folder, so that nothing old gets into the installer
$app = Join-Path $artifacts 'installer-files'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
& $dotnet publish (Join-Path $root 'src\Cactus.Desktop') -c Release -r win-x64 --self-contained -p:DebugType=none -o $app
if ($LASTEXITCODE) { throw 'Publishing failed.' }

$options = @("/DVersion=$version", "/DSource=$app", "/DOutput=$artifacts", '/Qp')
if ($Test) {
    $options += '/DAppName=Cactus Desktop Test', '/DAppGuid=00000000-5B0E-4C57-9E6B-2C1F0A6D3E41', '/DLinkType=CactusDesktopTest.Link', '/DDataFolder=Cactus Desktop Test', '/FCactus-Desktop-test-setup'
}
# A virus scanner can hold the new file for a moment, which stops the compiler
foreach ($try in 1..5) {
    & "$inno\tools\ISCC.exe" @options (Join-Path $root 'installer\cactus.iss')
    if (-not $LASTEXITCODE) { break }
    Start-Sleep -Seconds 2
}
if ($LASTEXITCODE) { throw 'Making the installer failed.' }
Remove-Item $app -Recurse -Force
Get-ChildItem $artifacts -Filter '*setup.exe' | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
