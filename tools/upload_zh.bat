@echo off
rem Manual Workshop upload wrapper (zh). Keep this file pure ASCII.
rem Chinese UI, validation and SteamCMD launch live in upload_ui.py (UTF-8, no BOM).
setlocal
chcp 65001 >nul
py -3 -X utf8 "%~dp0upload_ui.py" zh
exit /b %errorlevel%
