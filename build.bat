@echo off
rem Builds, tests and publishes MysticLite to .\Publish (asks for admin to stop a running copy). Does not launch the app.
call "%~dp0scripts\build_and_publish.bat" %*
