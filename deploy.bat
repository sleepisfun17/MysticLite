@echo off
setlocal
title MysticLite - Deploy to Program Files
echo Building and publishing, then installing to C:\Program Files\MysticLite ...
call "%~dp0scripts\build_and_publish.bat" /nopause
if errorlevel 1 (
    echo Build/publish failed; not deploying.
    pause
    exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\deploy.ps1"
set "rc=%ERRORLEVEL%"
echo.
pause
exit /b %rc%
