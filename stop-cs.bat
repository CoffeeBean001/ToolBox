@echo off
rem Stop ToolBox (and legacy VbeComplete) processes.
setlocal
taskkill /IM ToolBox.exe /F >nul 2>&1
taskkill /IM VbeComplete.exe /F >nul 2>&1
echo ToolBox stopped.
exit /b 0
