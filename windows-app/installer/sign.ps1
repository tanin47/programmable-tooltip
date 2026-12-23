# Signs a file with SSL.com's CodeSignTool, in place, and checks that the signature is valid.
#
# Needs these environment variables:
#   CODESIGN_TOOL_DIR     the folder CodeSignTool was unpacked to
#   SSL_COM_USERNAME      the SSL.com account
#   SSL_COM_PASSWORD
#   SSL_COM_TOTP_SECRET   the secret of the account's eSigner one-time passwords, so signing needs no prompt
#
# Usage: sign.ps1 <file>

param(
    [Parameter(Mandatory = $true)]
    [string]$File
)

$ErrorActionPreference = 'Stop'

foreach ($name in 'CODESIGN_TOOL_DIR', 'SSL_COM_USERNAME', 'SSL_COM_PASSWORD', 'SSL_COM_TOTP_SECRET') {
    if (-not [Environment]::GetEnvironmentVariable($name)) {
        Write-Error "$name isn't set. See Windows release in DEVELOP.md."
        exit 1
    }
}

$File = (Resolve-Path $File).Path

# CodeSignTool goes by the file's extension, and refuses others, e.g. the uninstaller that Inno Setup asks to sign as
# uninst.e32.tmp. Sign a copy named .exe, then copy it back.
$signable = '.exe', '.dll', '.msi', '.sys', '.cab', '.cat', '.ocx', '.ps1', '.psm1', '.appx', '.msix'
$toSign = $File
if ([IO.Path]::GetExtension($File).ToLowerInvariant() -notin $signable) {
    $toSign = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).exe"
    Copy-Item -LiteralPath $File -Destination $toSign
}

# CodeSignTool.bat finds its Java and jars relative to its own folder. Windows PowerShell turns what a program prints
# on stderr into errors, which 'Stop' would end the script on, so let it print; the checks below decide.
Push-Location $env:CODESIGN_TOOL_DIR
$ErrorActionPreference = 'Continue'
try {
    $output = & cmd.exe /c CodeSignTool.bat sign `
        "-input_file_path=$toSign" `
        "-username=$env:SSL_COM_USERNAME" `
        "-password=$env:SSL_COM_PASSWORD" `
        "-totp_secret=$env:SSL_COM_TOTP_SECRET" `
        -override 2>&1 | Out-String
    $status = $LASTEXITCODE
}
finally {
    Pop-Location
    $ErrorActionPreference = 'Stop'
}

# CodeSignTool exits with 0 even when signing fails, so check what it printed too.
if ($status -ne 0 -or $output -notmatch 'Code signed successfully') {
    if ($toSign -ne $File) { Remove-Item -LiteralPath $toSign -ErrorAction SilentlyContinue }
    Write-Error "Signing $File failed:`n$output"
    exit 1
}

# Check the signed file under its signable name: Windows may not check a .tmp one.
$signature = Get-AuthenticodeSignature -LiteralPath $toSign
if ($signature.Status -ne 'Valid') {
    if ($toSign -ne $File) { Remove-Item -LiteralPath $toSign -ErrorAction SilentlyContinue }
    Write-Error "$File isn't signed after signing: $($signature.StatusMessage)"
    exit 1
}

if ($toSign -ne $File) {
    Copy-Item -LiteralPath $toSign -Destination $File -Force
    Remove-Item -LiteralPath $toSign
}

Write-Host "Signed $File by $($signature.SignerCertificate.Subject)"
