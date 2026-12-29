@echo off
rem Read-only capture of the Mystic Light bytes while you change modes in MSI Center. See capture-modes.ps1.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0capture-modes.ps1" %*
pause
