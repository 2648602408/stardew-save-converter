@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
set RC=%errorlevel%
if %RC% neq 0 (
  echo.
  pause
)
exit /b %RC%
