@echo off
rem Builds GrowBot.exe on your own PC. Needs Python 3.12 (py launcher).
cd /d "%~dp0"
py -m pip install --upgrade pyinstaller -r requirements.txt || goto fail
py -m PyInstaller --noconfirm --onefile --windowed --uac-admin --name GrowBot --icon growbot.ico --collect-all customtkinter --collect-all winrt --hidden-import PIL._tkinter_finder --hidden-import PIL.ImageTk --hidden-import winrt.windows.media.ocr --hidden-import winrt.windows.globalization --hidden-import winrt.windows.storage.streams --hidden-import winrt.windows.graphics.imaging --hidden-import winrt.windows.foundation --hidden-import winrt.windows.foundation.collections --exclude-module cv2 --exclude-module fastapi --exclude-module uvicorn growbot.py || goto fail
echo.
echo Done: dist\GrowBot.exe
echo Copy it into the folder with your growbot_profiles.json (for example D:\GrowBot).
pause
exit /b 0
:fail
echo The build failed. Scroll up to see why.
pause
exit /b 1
