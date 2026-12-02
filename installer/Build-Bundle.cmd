@echo off
chcp 65001 >nul
rem Builds the package. The window stays open, the full log is dist\Build-Bundle.log.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Bundle.ps1" %*
if errorlevel 1 echo. & echo Build failed - see the last "== STEP" line above and dist\Build-Bundle.log
echo.
pause
