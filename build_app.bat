@echo off
rem Builds GrowBot.exe on your own PC. Needs the .NET 10 SDK: https://dotnet.microsoft.com/download
cd /d "%~dp0"
dotnet publish src\GrowBot -c Release -f net10.0-windows10.0.19041.0 -r win-x64 -o dist || goto fail
echo.
echo Done: dist\GrowBot.exe
echo Copy it into the folder with your growbot_profiles.json (for example D:\GrowBot).
pause
exit /b 0
:fail
echo The build failed. Scroll up to see why.
pause
exit /b 1
