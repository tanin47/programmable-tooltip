# Builds the Windows installer for one architecture: publishes the app as one self-contained .exe, which needs no
# .NET installed, and packs it with Inno Setup.
#
# Usage: installer/build-installer.ps1 -Arch x64|arm64 [-Version 5.3.0] [-Sign]
#
#   -Version  The app's version. Without it, the Version in Directory.Build.props.
#   -Sign     Sign the app, the uninstaller and the installer with sign.ps1, which needs SSL.com's CodeSignTool.
#
# Writes build/<arch>/dist/ProgrammableTooltip-<version>-<arch>-Setup.exe. Needs Inno Setup 6.3 or later
# (https://jrsoftware.org/isdl.php, or `winget install JRSoftware.InnoSetup`).

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('x64', 'arm64')]
    [string]$Arch,

    [string]$Version,

    [switch]$Sign
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$installer = $PSScriptRoot

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version |
        Where-Object { $_ } | Select-Object -First 1
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    Write-Error "The version must be three numbers, such as 5.3.0, not '$Version'."
    exit 1
}

$build = Join-Path $root "build\$Arch"
$appDir = Join-Path $build 'app'
$distDir = Join-Path $build 'dist'
Remove-Item -Recurse -Force $build -ErrorAction SilentlyContinue

Write-Host "Publishing Programmable Tooltip $Version for $Arch"
dotnet publish (Join-Path $root 'src\Tip.App') -c Release -r "win-$Arch" --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    "-p:Version=$Version" -o $appDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$app = Join-Path $appDir 'ProgrammableTooltip.exe'
if ($Sign) {
    & (Join-Path $installer 'sign.ps1') $app
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$iscc = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    Write-Error 'Inno Setup 6 isn''t installed. Install it with `winget install JRSoftware.InnoSetup`.'
    exit 1
}

$arguments = @(
    "/DAppVersion=$Version",
    "/DArch=$Arch",
    "/DAppDir=$appDir",
    "/DOutputDir=$distDir"
)
if ($Sign) {
    # Inno Setup runs this for the uninstaller and the installer, with $f the quoted file and $q a quote. It runs the
    # PowerShell that runs this script: it inherits this one's PSModulePath, and Windows PowerShell given
    # PowerShell 7's can't load Get-AuthenticodeSignature.
    $signScript = Join-Path $installer 'sign.ps1'
    $powershell = (Get-Process -Id $PID).Path
    $arguments += '/DSign'
    $arguments += "/Stipsign=`$q$powershell`$q -NoProfile -ExecutionPolicy Bypass -File `$q$signScript`$q `$f"
}

Write-Host "Building the installer with $iscc"
& $iscc @arguments (Join-Path $installer 'ProgrammableTooltip.iss')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$setup = Join-Path $distDir "ProgrammableTooltip-$Version-$Arch-Setup.exe"
if (-not (Test-Path $setup)) {
    Write-Error "The installer wasn't built at $setup"
    exit 1
}

if ($Sign) {
    $signature = Get-AuthenticodeSignature $setup
    if ($signature.Status -ne 'Valid') {
        Write-Error "The installer isn't signed: $($signature.StatusMessage)"
        exit 1
    }
}

Write-Host "Built $setup"
