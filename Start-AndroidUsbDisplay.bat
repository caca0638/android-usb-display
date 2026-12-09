@echo off
if not exist "%~dp0AndroidUsbDisplay.exe" (
    echo Building AndroidUsbDisplay.exe from source...
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
)
start "" "%~dp0AndroidUsbDisplay.exe"
