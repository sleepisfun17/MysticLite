@echo off
rem Starts MysticLite: the Program Files install if deploy.bat was run, otherwise Publish\.
rem It asks for admin itself (RAM lighting needs it).
if exist "%ProgramFiles%\MysticLite\MysticLite.exe" (
    start "" "%ProgramFiles%\MysticLite\MysticLite.exe"
    exit /b 0
)
if not exist "%~dp0Publish\MysticLite.exe" (
    echo MysticLite.exe not found. Run build.bat (or deploy.bat) first.
    pause
    exit /b 1
)
start "" "%~dp0Publish\MysticLite.exe"
