@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0dev-watch.ps1" %*
if errorlevel 1 (
  echo.
  echo dev-watch 已退出，按任意键关闭...
  pause >nul
)
