@echo off
rem Console operations only. For normal desktop hosting use the LAN launcher.
cd /d "%~dp0"
"%~dp0HoldemPractice_Data\RoomServer\Holdem.RoomServer.Console.exe" --lan --no-tray
if errorlevel 1 pause
