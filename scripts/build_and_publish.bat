@echo off
setlocal
title MysticLite - Build and Publish
echo ============================================================
echo   MysticLite - test, build and publish
echo ============================================================
echo Progress and build output will appear below.
echo This may request Administrator access (PawnIO needs it) and stop the Publish copy.
echo MysticLite will remain closed after publishing.
echo.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0publish.ps1"
set "publish_exit_code=%ERRORLEVEL%"
echo.
if "%publish_exit_code%"=="0" (
    echo SUCCESS: Tests, publish and asset checks completed.
) else (
    echo FAILED: Publisher exited with code %publish_exit_code%. See the output and log above.
)
echo.
if /I "%~1"=="/nopause" goto finish
pause
:finish
exit /b %publish_exit_code%
