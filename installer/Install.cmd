@echo off
chcp 65001 >nul
if not exist "%~dp0Install-MseTools.ps1" (
  echo Рядом нет Install-MseTools.ps1. Распакуйте архив ЦЕЛИКОМ ^(Извлечь всё^) и запустите Install.cmd из распакованной папки.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-MseTools.ps1"
echo.
pause
