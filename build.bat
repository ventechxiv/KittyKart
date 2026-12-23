@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo Please install the .NET 10 SDK first: https://dotnet.microsoft.com/download & pause & exit /b 1)
dotnet build KittyKart\KittyKart.csproj -c Release
if errorlevel 1 (echo. & echo The build failed. Copy the red error lines above and ask for help with them. & pause & exit /b 1)
echo.
echo Purrfect! Add this path in /xlsettings - Experimental - Dev Plugin Locations:
for /r "%~dp0KittyKart\bin" %%f in (KittyKart.dll) do if exist "%%f" echo   %%f
pause
