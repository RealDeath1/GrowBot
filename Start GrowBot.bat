@echo off
rem Starts GrowBot as administrator. Keep this file in the same folder as growbot.py.
net session >nul 2>&1
if %errorlevel% neq 0 (
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)
cd /d "%~dp0"
title GrowBot
py growbot.py
if %errorlevel% neq 0 pause
