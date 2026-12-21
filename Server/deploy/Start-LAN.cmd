@echo off
rem Run only when this computer is hosting on a trusted local network.
cd /d "%~dp0"
"%~dp0HoldemPractice_Data\RoomServer\Holdem.RoomServer.exe" --lan
if errorlevel 1 pause
