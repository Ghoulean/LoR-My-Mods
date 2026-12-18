@echo off
rem Launches Library of Ruina (Steam app 1256670) through Steam.
rem
rem   launch_ruina.bat           start the vanilla game
rem   launch_ruina.bat mods      start "LOR With Mods" (LibraryOfRuina.exe -mod)
rem
rem Vanilla uses steam://launch/<appid>/option0, which starts the default launch option without
rem showing Steam's "choose how to launch" dialog. steam://launch/<appid>/option1 does NOT pick
rem "LOR With Mods" (tested: the game started without -mod), so the mods launch instead runs
rem steam.exe -applaunch with -mod appended, which is the same command line that option runs.
rem Either way Steam starts the game, so DRM, the overlay and playtime work as usual.

setlocal
set "APPID=1256670"

if "%~1"=="" goto :vanilla
if /i "%~1"=="mods"   goto :mods
if /i "%~1"=="mod"    goto :mods
if /i "%~1"=="-mod"   goto :mods
if /i "%~1"=="/mod"   goto :mods
if /i "%~1"=="--mod"  goto :mods
if /i "%~1"=="/?"     goto :usage
if /i "%~1"=="-h"     goto :usage
if /i "%~1"=="--help" goto :usage
echo Unknown option: %~1
goto :usage

:vanilla
echo Launching Library of Ruina (vanilla)...
start "" "steam://launch/%APPID%/option0"
exit /b 0

:mods
set "STEAMEXE="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Valve\Steam" /v SteamExe 2^>nul ^| "%SystemRoot%\System32\find.exe" /i "SteamExe"') do set "STEAMEXE=%%B"
if not defined STEAMEXE set "STEAMEXE=%ProgramFiles(x86)%\Steam\steam.exe"
if not exist "%STEAMEXE%" (
    echo Could not find steam.exe. Is Steam installed?
    exit /b 1
)
echo Launching Library of Ruina (with mods)...
start "" "%STEAMEXE%" -applaunch %APPID% -mod
exit /b 0

:usage
echo Usage: %~nx0 [mods]
echo   (no argument)  launch the vanilla game
echo   mods           launch with mods (LOR With Mods)
exit /b 1
