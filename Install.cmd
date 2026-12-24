@echo off
setlocal
cd /d "%~dp0"

set VERSION=1.0.1
set PUBLISH=%~dp0publish
set RELEASES=%~dp0Releases

echo Publishing OSYSWorkbench %VERSION%...
dotnet publish "%~dp0src\OSYSWorkbench.App\OSYSWorkbench.App.csproj" -c Release -r win-x64 --self-contained true -o "%PUBLISH%"
if errorlevel 1 exit /b 1

set "VPK=vpk"
where vpk >nul 2>nul
if errorlevel 1 (
  if exist "%USERPROFILE%\.dotnet\tools\vpk.exe" (
    set "VPK=%USERPROFILE%\.dotnet\tools\vpk.exe"
  ) else (
    echo Installing Velopack pack tool...
    dotnet tool install -g vpk --version 1.2.161
    set "VPK=%USERPROFILE%\.dotnet\tools\vpk.exe"
  )
)

echo Packing installer...
"%VPK%" pack --packId OSYSWorkbench --packVersion %VERSION% --packDir "%PUBLISH%" --mainExe OSYSWorkbench.exe --runtime win-x64 --icon "%~dp0src\OSYSWorkbench.App\Assets\OSYSWorkbench.ico" --outputDir "%RELEASES%"
if errorlevel 1 exit /b 1

echo Starting OSYSWorkbench-win-Setup.exe
start "" "%RELEASES%\OSYSWorkbench-win-Setup.exe"
endlocal
