@echo off
dotnet run --project "%~dp0src\CycloneNest2D.Desktop\CycloneNest2D.Desktop.csproj" -c Debug
if errorlevel 1 pause
