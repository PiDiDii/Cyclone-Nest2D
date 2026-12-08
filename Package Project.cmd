@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\Build-Msi.ps1" %*
if errorlevel 1 (
    echo MSI build failed.
    if not defined CI pause
    exit /b 1
)
echo MSI ready in "%~dp0artifacts\installer"
if not defined CI pause

