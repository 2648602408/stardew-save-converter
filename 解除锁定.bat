@echo off
rem First run: remove the Windows "downloaded from internet" mark on the exe,
rem so SmartScreen will not show the blue warning when launching the exe.
rem Usage: put this file NEXT TO the exe, double-click it once.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -Filter '*.exe' | Unblock-File"
for %%f in (*.exe) do start "" "%%f"
