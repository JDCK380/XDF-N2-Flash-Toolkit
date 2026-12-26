@echo off
setlocal
set "PROJ=%~dp0N2Studio.csproj"
if exist "D:\dotnet\dotnet.exe" (
  "D:\dotnet\dotnet.exe" --list-sdks | findstr /B "10." >nul 2>nul
  if not errorlevel 1 (
    set "DOTNET=D:\dotnet\dotnet.exe"
    goto :build
  )
)
where dotnet >nul 2>nul
if not errorlevel 1 (
  dotnet --list-sdks | findstr /B "10." >nul 2>nul
  if not errorlevel 1 (
    set "DOTNET=dotnet"
    goto :build
  )
)
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" (
  set "DOTNET=%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe"
  goto :build
)
echo [ERROR] .NET 10 SDK not found.
exit /b 2

:build
"%DOTNET%" build "%PROJ%" -c Release --nologo
exit /b %ERRORLEVEL%
