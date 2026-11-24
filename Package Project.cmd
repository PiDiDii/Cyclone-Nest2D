@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\Build-Msi.ps1"
if errorlevel 1 (
    pause
    exit /b 1
)
explorer "%~dp0artifacts\installer"
