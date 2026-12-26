@echo off
chcp 65001 >nul
setlocal
set "PYTHONIOENCODING=utf-8"
set "PY=%LOCALAPPDATA%\Programs\Python\Python312\python.exe"
if not exist "%PY%" set "PY=python"
"%PY%" -u "%~dp0restore_stock_and_relock.py" %*
set "RC=%ERRORLEVEL%"
echo.
if "%RC%"=="0" (
    echo [DONE] Exit code: 0
) else (
    echo [FAILED] Exit code: %RC%
)
pause
exit /b %RC%
