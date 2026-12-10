# Velo Browser — Easy 1-Line Windows Installer
# Run in PowerShell:
#   irm https://raw.githubusercontent.com/iansitooas/Velo/main/install_velo.ps1 | iex

$ErrorActionPreference = "Stop"

$InstallDir = Join-Path $env:LOCALAPPDATA "VeloBrowser\App"
$TempZip = Join-Path $env:TEMP "Velo-win-x64.zip"
$ApiUrl = "https://api.github.com/repos/iansitooas/Velo/releases/latest"

Write-Host ""
Write-Host "  ⚡ Installing Velo Browser..." -ForegroundColor Cyan

# 1. Fetch latest release from GitHub
$Headers = @{ "User-Agent" = "Velo-Installer/1.0" }
$Release = Invoke-RestMethod -Uri $ApiUrl -Headers $Headers
$Asset = $Release.assets | Where-Object { $_.name -like "*.zip" } | Select-Object -First 1

if (-not $Asset) {
    throw "No release package (.zip) found in https://github.com/iansitooas/Velo/releases/latest"
}

Write-Host "  [*] Downloading $($Release.tag_name) ($($Asset.name))..." -ForegroundColor Gray
Invoke-WebRequest -Uri $Asset.browser_download_url -OutFile $TempZip -Headers $Headers

# 2. Stop running Velo if open & extract to %LOCALAPPDATA%\VeloBrowser\App
Get-Process Velo -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

if (Test-Path $InstallDir) {
    Remove-Item $InstallDir -Recurse -Force
}
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Expand-Archive -Path $TempZip -DestinationPath $InstallDir -Force
Remove-Item $TempZip -Force -ErrorAction SilentlyContinue

$ExePath = Join-Path $InstallDir "Velo.exe"

# 3. Create Desktop & Start Menu shortcuts
$WshShell = New-Object -ComObject WScript.Shell

$DesktopShortcut = $WshShell.CreateShortcut((Join-Path ([Environment]::GetFolderPath("Desktop")) "Velo.lnk"))
$DesktopShortcut.TargetPath = $ExePath
$DesktopShortcut.WorkingDirectory = $InstallDir
$DesktopShortcut.IconLocation = "$ExePath,0"
$DesktopShortcut.Description = "Velo — Ultra-fast lightweight browser"
$DesktopShortcut.Save()

$StartMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$StartShortcut = $WshShell.CreateShortcut((Join-Path $StartMenuDir "Velo.lnk"))
$StartShortcut.TargetPath = $ExePath
$StartShortcut.WorkingDirectory = $InstallDir
$StartShortcut.IconLocation = "$ExePath,0"
$StartShortcut.Description = "Velo — Ultra-fast lightweight browser"
$StartShortcut.Save()

Write-Host "  [+] Velo $($Release.tag_name) installed to $InstallDir" -ForegroundColor Green
Write-Host "  [+] Desktop & Start Menu shortcuts created!" -ForegroundColor Green
Write-Host "  [*] Launching Velo..." -ForegroundColor Cyan

Start-Process $ExePath -WorkingDirectory $InstallDir
