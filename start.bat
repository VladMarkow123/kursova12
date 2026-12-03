@echo off
chcp 65001 >nul
cd /d "%~dp0"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DN=%LOCALAPPDATA%\khronika-dotnet"
set "ZIP=%TEMP%\dotnet-sdk-khronika.zip"
if exist "%DN%\sdk" goto localdotnet
echo [1/3] Zavantazhuyu .NET SDK (blyzko 300 MB), zachekaite...
if exist "%ZIP%" del "%ZIP%"
curl.exe -fL --retry 3 -o "%ZIP%" https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip
if errorlevel 1 (
  echo Ne vdalos zavantazhyty. Perevirte internet. Kod pomylky vyshche.
  pause
  exit /b 1
)
echo [2/3] Rozpakovuyu u %DN% ...
if not exist "%DN%" mkdir "%DN%"
tar.exe -xf "%ZIP%" -C "%DN%"
if errorlevel 1 (
  echo Ne vdalos rozpakuvaty.
  pause
  exit /b 1
)
if not exist "%DN%\sdk" (
  echo Pislya rozpakuvannya nemaye papky sdk.
  dir "%DN%"
  pause
  exit /b 1
)
:localdotnet
set "DOTNET_ROOT=%DN%"
set "DOTNET_MULTILEVEL_LOOKUP=0"
set "PATH=%DN%;%PATH%"
dotnet --version
echo [3/3] Zbirka (pershyi raz zaymaye kilka khvylyn)...
dotnet restore --configfile "%~dp0nuget.config"
if errorlevel 1 (
  echo Pomylka zavantazhennya paketiv.
  pause
  exit /b 1
)
dotnet build --no-restore
if errorlevel 1 (
  echo Pomylka zbirky.
  pause
  exit /b 1
)
echo === Zapusk. Sait: http://localhost:5291. Zupynyty: Ctrl+C ===
start "" http://localhost:5291
set "ASPNETCORE_ENVIRONMENT=Development"
set "Khronika__DataSource=Fixtures"
cd /d "%~dp0src\Hosts\Khronika.Web"
dotnet "bin\Debug\net10.0\Khronika.Web.dll" --urls http://localhost:5291
pause
