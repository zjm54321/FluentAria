@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-FluentAria.ps1"
exit /b %errorlevel%
