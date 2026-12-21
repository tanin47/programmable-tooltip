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

# CodeSignTool picks the kind of signature by the file's extension and refuses others, such as the uninst.e32.tmp that
# Inno Setup asks to sign for the uninstaller. Sign a copy named .exe then, and copy it back.
$extension = [IO.Path]::GetExtension($File).ToLowerInvariant()
$copyDir = $null
if ($extension -in '.exe', '.dll', '.msi', '.sys', '.cab', '.ps1') {
    $target = $File
}
else {
    $copyDir = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    New-Item -ItemType Directory -Path $copyDir | Out-Null
    $target = Join-Path $copyDir 'unsigned.exe'
    Copy-Item -LiteralPath $File -Destination $target
}

# CodeSignTool.bat finds its Java and jars relative to its own folder. Windows PowerShell turns what a program prints
# on stderr into errors, which 'Stop' would end the script on, so let it print; the checks below decide.
Push-Location $env:CODESIGN_TOOL_DIR
$ErrorActionPreference = 'Continue'
try {
    $output = & cmd.exe /c CodeSignTool.bat sign `
        "-input_file_path=$target" `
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
    Write-Error "Signing $File failed:`n$output"
    exit 1
}

# Windows only checks the signature of a file whose extension it knows, so check the copy before copying it back.
$signature = Get-AuthenticodeSignature $target
if ($signature.Status -ne 'Valid') {
    Write-Error "$File isn't signed after signing: $($signature.StatusMessage)"
    exit 1
}

if ($copyDir) {
    Copy-Item -LiteralPath $target -Destination $File -Force
    Remove-Item -Recurse -Force $copyDir
}

Write-Host "Signed $File by $($signature.SignerCertificate.Subject)"
