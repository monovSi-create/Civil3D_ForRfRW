@echo off
chcp 65001 >nul
if not exist "%~dp0Install-MseTools.ps1" (
  echo Install-MseTools.ps1 is not next to this file. Extract the archive COMPLETELY ^(Extract All^) and run Install.cmd from the extracted folder.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-MseTools.ps1"
echo.
pause
