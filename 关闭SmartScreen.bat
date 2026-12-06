@echo off
rem Close Windows SmartScreen (Explorer-level) permanently.
rem Right-click this file -> Run as administrator, then double-click the exe freely.
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer" /v SmartScreenEnabled /t REG_SZ /d Off /f
reg add "HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer" /v SmartScreenEnabled /t REG_SZ /d Off /f
echo.
echo SmartScreen has been turned OFF.
echo You can turn it back on anytime with:
echo   reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer" /v SmartScreenEnabled /t REG_SZ /d Warn /f
pause
