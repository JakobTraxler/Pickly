@echo off
setlocal
cd /d "%~dp0"

echo ============================================
echo  Pickly 2.0 - Build
echo ============================================

rem .NET SDK suchen: zuerst die Installation per dotnet-install (%LOCALAPPDATA%\Microsoft\dotnet),
rem dann der normale Windows-Pfad.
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

if exist "publish\Pickly.exe" del /q "publish\Pickly.exe"

echo.
echo [1/2] Kompilieren und veroeffentlichen (Release, ReadyToRun, win-x64) ...
"%DOTNET%" publish "src\UltraFastRawCuller.App\UltraFastRawCuller.App.csproj" -c Release -r win-x64 --self-contained true -o "publish"

if not exist "publish\Pickly.exe" (
    echo.
    echo [FEHLER] Der Build ist fehlgeschlagen - bitte einen Screenshot der Meldungen oben an Claude schicken.
    echo.
    pause
    exit /b 1
)

echo.
echo [2/2] Fertig:  %~dp0publish\Pickly.exe
echo.
start "" "%~dp0publish\Pickly.exe"
endlocal
