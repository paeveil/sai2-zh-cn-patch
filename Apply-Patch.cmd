@echo off
setlocal
if "%~1"=="" (
    powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Apply-Patch.ps1"
) else (
    powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Apply-Patch.ps1" -Source "%~1"
)
set "patch_status=%errorlevel%"
echo.
pause
exit /b %patch_status%
