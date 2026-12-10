@echo off
title Steam Lite + Velo
echo [*] Launching Steam in Low-RAM mode (-cef-single-process -cef-disable-gpu -nointro)...

set "STEAM_EXE=C:\Program Files (x86)\Steam\steam.exe"
for /f "tokens=2*" %%A in ('reg query "HKCU\Software\Valve\Steam" /v SteamExe 2^>nul') do set "STEAM_EXE=%%B"

if exist "%STEAM_EXE%" (
    start "" "%STEAM_EXE%" -cef-single-process -cef-disable-gpu -no-dwrite -nointro
) else (
    echo [!] Steam.exe not found at "%STEAM_EXE%".
)

echo [*] Opening Steam Store in Velo...
start "" "%~dp0shell\bin\Release\net10.0-windows\Velo.exe" "https://store.steampowered.com/"
