@echo off
title Android USB Display - 3. Auto-Watch (Plug & Play)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\connect.ps1" -Watch
