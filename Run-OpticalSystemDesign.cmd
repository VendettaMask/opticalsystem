@echo off
setlocal
rem Use Windows PowerShell's own modules even when called from PowerShell 7.
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules"
set "POWERSHELL_EXE=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
set "WORKSPACE_ENTRY=%~dp0..\Start-OpticalSystemDesign.ps1"
set "LOCAL_ENTRY=%~dp0scripts\local-desktop.ps1"
rem A pre-created per-user scratch directory opts this checkout into local
rem temporary storage. Never touch the caller's existing temp files.
if exist "%~dp0artifacts\desktop-temp\%USERNAME%\" (
    set "TEMP=%~dp0artifacts\desktop-temp\%USERNAME%"
    set "TMP=%~dp0artifacts\desktop-temp\%USERNAME%"
)

if "%~1"=="" goto start
if /i "%~1"=="--check" goto verify
echo Usage: Run-OpticalSystemDesign.cmd [--check] 1>&2
exit /b 2

:start
if not exist "%WORKSPACE_ENTRY%" goto local_start
"%POWERSHELL_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%WORKSPACE_ENTRY%"
set "OPTICAL_START_EXIT=%ERRORLEVEL%"
goto start_done

:local_start
if not exist "%LOCAL_ENTRY%" goto missing
"%POWERSHELL_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%LOCAL_ENTRY%" -Action Start -ShowErrors
set "OPTICAL_START_EXIT=%ERRORLEVEL%"
goto start_done

:start_done
if not "%OPTICAL_START_EXIT%"=="0" (
    echo.
    echo Build or launch failed. No fallback program was started.
    pause
)
exit /b %OPTICAL_START_EXIT%

:verify
if not exist "%WORKSPACE_ENTRY%" goto local_verify
"%POWERSHELL_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%WORKSPACE_ENTRY%" -VerifyOnly
exit /b %ERRORLEVEL%

:local_verify
if not exist "%LOCAL_ENTRY%" goto missing
"%POWERSHELL_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%LOCAL_ENTRY%" -Action Verify
exit /b %ERRORLEVEL%

:missing
echo No verified launch entry was found. Configure scripts/set-local-desktop.ps1 in the active checkout. 1>&2
if "%~1"=="" (
    set "OPTICAL_START_EXIT=1"
    goto start_done
)
exit /b 1
