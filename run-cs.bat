@echo off
rem Launch dist\ToolBox.exe. It has no main window, only a tray icon.
setlocal
set "EXE=%~dp0dist\ToolBox.exe"

if not exist "%EXE%" goto nobuild

start "" "%EXE%"

ping -n 3 127.0.0.1 >nul 2>nul
tasklist /fi "imagename eq ToolBox.exe" /fo csv /nh 2>nul | findstr /i /c:"ToolBox.exe" >nul
if errorlevel 1 goto died

echo.
echo   ToolBox is running.
echo.
echo   It has no main window. Look for the tray icon in the overflow area
echo   near the clock - right-click it to open Settings or exit.
echo.
ping -n 4 127.0.0.1 >nul 2>nul
endlocal
exit /b 0

:died
echo.
echo [ToolBox] Launch failed - no process after 2 seconds.
echo Run build.bat first - it compiles and publishes the exe.
echo.
pause
endlocal
exit /b 1

:nobuild
echo.
echo [ToolBox] dist\ToolBox.exe not found.
echo Run build.bat first - it compiles and publishes the exe.
echo.
pause
endlocal
exit /b 1
