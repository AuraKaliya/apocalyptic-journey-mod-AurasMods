@echo off
setlocal
"D:\ThirdLibrary\AuraCinematics\2026.12\Scripts\python.exe" -I -B -u "%~dp0H3.py" --studio --serve --open
if errorlevel 1 pause
endlocal
