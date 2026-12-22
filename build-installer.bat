@echo off
setlocal
cd /d "%~dp0"

echo ============================================
echo  Pickly - Installer bauen (Inno Setup)
echo ============================================

rem ---- .NET SDK suchen (wie build.bat)
set "DOTNET=%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe"
if not exist "%DOTNET%" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if not exist "%DOTNET%" set "DOTNET=dotnet"

"%DOTNET%" --list-sdks | findstr /r "^8\. ^9\. ^1[0-9]\." >nul
if errorlevel 1 (
    echo.
    echo [FEHLER] Kein .NET SDK 8 oder neuer gefunden.
    echo Installieren: https://dotnet.microsoft.com/download/dotnet/8.0  ^(SDK, x64^)
    echo.
    pause
    exit /b 1
)

rem ---- Inno Setup Compiler suchen
set "ISCC="
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not defined ISCC for /f "delims=" %%i in ('where iscc 2^>nul') do if not defined ISCC set "ISCC=%%i"
if not defined ISCC (
    echo.
    echo [FEHLER] Inno Setup 6 wurde nicht gefunden.
    echo Installieren: https://jrsoftware.org/isdl.php
    echo oder in einer Eingabeaufforderung:  winget install JRSoftware.InnoSetup
    echo.
    pause
    exit /b 1
)

rem ---- Version aus der Projektdatei lesen
set "VER="
for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "(([xml](Get-Content 'src\UltraFastRawCuller.App\UltraFastRawCuller.App.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)"`) do set "VER=%%v"
if not defined VER set "VER=2.0.0"
echo Version: %VER%

rem ---- Sauber veroeffentlichen (alter publish-Ordner wird geloescht)
echo.
echo [1/2] Programm kompilieren (Release, ReadyToRun, win-x64) ...
if exist "publish" rmdir /s /q "publish"
"%DOTNET%" publish "src\UltraFastRawCuller.App\UltraFastRawCuller.App.csproj" -c Release -r win-x64 --self-contained true -o "publish"
if not exist "publish\Pickly.exe" (
    echo.
    echo [FEHLER] Der Build ist fehlgeschlagen - bitte einen Screenshot der Meldungen oben an Claude schicken.
    echo.
    pause
    exit /b 1
)

rem ---- Installer erzeugen
echo.
echo [2/2] Installer erstellen ...
"%ISCC%" /Q "/DMyAppVersion=%VER%" "installer\Pickly.iss"
if not exist "installer\Output\Pickly-Setup-%VER%.exe" (
    echo.
    echo [FEHLER] Inno Setup konnte den Installer nicht erstellen - Meldungen oben pruefen.
    echo.
    pause
    exit /b 1
)

echo.
echo ============================================
echo  FERTIG:  installer\Output\Pickly-Setup-%VER%.exe
echo ============================================
start "" explorer.exe /select,"%~dp0installer\Output\Pickly-Setup-%VER%.exe"
echo.
pause
endlocal
