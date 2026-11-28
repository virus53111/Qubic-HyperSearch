@echo off
cd /d "%~dp0"
powershell.exe -NoProfile -File "scripts\collect_info.ps1"
pause
