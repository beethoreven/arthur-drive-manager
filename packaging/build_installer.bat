@echo off
setlocal

rem Builds the ArthurDrive installer: packaging\dist\ArthurDrive-Setup-<version>.exe
rem   1. dotnet publish the manager (self-contained, win-x64, Release) into staging\app
rem   2. rebuild arthur-drive-host with PyInstaller (venv synced first), run its
rem      smoke test, copy it into staging\app\host
rem   3. start the assembled app once (smoke_test_manager.py): it must bring up
rem      the bundled service and exit cleanly on --exit
rem   4. Inno Setup (ISCC.exe) packs staging\app into the installer
rem
rem Every step really rebuilds (never "only if missing"): a packaging script must
rem not ship stale output under a fresh-looking file name.
rem
rem Written in plain ASCII with single-line "if ... goto" checks: cmd.exe reads
rem batch files in the console code page (non-ASCII text is unreliable), and the
rem classic batch parser handles multi-line parenthesized blocks unreliably.
rem Paths are normalized with %%~f first: un-normalized "..\.." segments made
rem "if exist" misbehave silently.
rem
rem Optional environment variables:
rem   HOST_REPO                 the arthur-drive-host folder (default: next to this repo)
rem   MANAGER_TARGET_FRAMEWORK  build the manager for another framework, e.g.
rem                             net8.0-windows while the .NET 10 SDK is not installed.
rem                             The installer name then ends in -<framework>-test:
rem                             for trying the installer out only, not for handing out.

set "SCRIPT_DIR=%~dp0"
for %%I in ("%SCRIPT_DIR%..") do set "MANAGER_REPO=%%~fI"
if not defined HOST_REPO set "HOST_REPO=%MANAGER_REPO%\..\arthur-drive-host"
for %%I in ("%HOST_REPO%") do set "HOST_REPO=%%~fI"
set "STAGING=%SCRIPT_DIR%staging"
set "STAGING_APP=%STAGING%\app"
set "DIST=%SCRIPT_DIR%dist"
set "HOST_PY=%HOST_REPO%\.venv\Scripts\python.exe"
set "HOST_EXE=%HOST_REPO%\dist\arthur-drive-host\arthur-drive-host.exe"

echo ==^> Cleaning staging and dist (forcing a fresh build)
if exist "%STAGING%" rmdir /s /q "%STAGING%"
if exist "%DIST%" rmdir /s /q "%DIST%"
if exist "%STAGING%" goto clean_failed
if exist "%DIST%" goto clean_failed

echo.
echo ==^> [1/4] dotnet publish (self-contained, win-x64, Release)
where dotnet >nul 2>nul
if errorlevel 1 goto no_dotnet
set "TFM_ARG="
set "OUTPUT_SUFFIX="
if defined MANAGER_TARGET_FRAMEWORK set "TFM_ARG=-p:ManagerTargetFramework=%MANAGER_TARGET_FRAMEWORK%"
if defined MANAGER_TARGET_FRAMEWORK set "OUTPUT_SUFFIX=-%MANAGER_TARGET_FRAMEWORK%-test"
if defined MANAGER_TARGET_FRAMEWORK echo WARNING: building for %MANAGER_TARGET_FRAMEWORK% instead of the project default. Test installer only.
dotnet publish "%MANAGER_REPO%\src\ArthurDriveManager\ArthurDriveManager.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false %TFM_ARG% -o "%STAGING_APP%" -nologo
if errorlevel 1 goto publish_failed

echo.
echo ==^> [2/4] arthur-drive-host: sync the venv, PyInstaller, smoke test
echo Using %HOST_REPO%
if not exist "%HOST_PY%" goto no_host_venv
"%HOST_PY%" -c "import sys; sys.exit(0 if sys.version_info[:2] == (3, 12) else 1)"
if errorlevel 1 goto host_wrong_python
rem PyInstaller bundles the package versions installed in the venv, not the ones
rem in the requirements files: sync first, so a version bump there (a security
rem fix, say) really reaches the installer. Everything is pinned, so a venv that
rem already matches downloads nothing.
"%HOST_PY%" -m pip install --disable-pip-version-check -r "%HOST_REPO%\requirements-build.txt"
if errorlevel 1 goto host_sync_failed

rem Antivirus real-time scanning sometimes grabs the freshly written exe while
rem PyInstaller is still finishing it (FileNotFoundError / PermissionError):
rem retry the whole build a few times before giving up.
set "ATTEMPT=0"
:host_build_attempt
set /a ATTEMPT+=1
echo PyInstaller attempt %ATTEMPT%/3
if exist "%HOST_REPO%\build" rmdir /s /q "%HOST_REPO%\build"
if exist "%HOST_REPO%\dist" rmdir /s /q "%HOST_REPO%\dist"
pushd "%HOST_REPO%"
"%HOST_PY%" -m PyInstaller packaging\arthur-drive-host.spec --noconfirm
set "BUILD_RC=%errorlevel%"
popd
if "%BUILD_RC%"=="0" goto host_build_done
if %ATTEMPT% LSS 3 goto host_build_attempt
goto host_build_failed
:host_build_done

"%HOST_PY%" "%HOST_REPO%\packaging\smoke_test.py" "%HOST_EXE%"
if errorlevel 1 goto host_smoke_failed
mkdir "%STAGING_APP%\host"
xcopy "%HOST_REPO%\dist\arthur-drive-host\*" "%STAGING_APP%\host\" /e /i /y /q >nul
if errorlevel 1 goto host_copy_failed
if not exist "%STAGING_APP%\host\arthur-drive-host.exe" goto host_copy_failed

echo.
echo ==^> [3/4] Smoke test of the assembled app (manager + bundled service)
rem A successful build does not prove the app starts (a missing runtime file, the
rem service not found under host\). It runs with a temporary LOCALAPPDATA, so it
rem never touches this PC's real settings or a manager that is already running.
"%HOST_PY%" "%SCRIPT_DIR%smoke_test_manager.py" "%STAGING_APP%\ArthurDriveManager.exe"
if errorlevel 1 goto manager_smoke_failed

echo.
echo ==^> [4/4] Inno Setup
set "ISCC="
if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC goto no_iscc
set "ISCC_DEFINES="
if defined OUTPUT_SUFFIX set "ISCC_DEFINES=/DOutputSuffix=%OUTPUT_SUFFIX%"
"%ISCC%" %ISCC_DEFINES% "%SCRIPT_DIR%installer.iss"
if errorlevel 1 goto iscc_failed

echo.
echo ==^> Done. The installer is in %DIST%
dir /b "%DIST%\*.exe"
exit /b 0

:clean_failed
echo Cannot remove the old staging or dist folder - is a file in it still open?
exit /b 1
:no_dotnet
echo dotnet not found - install the .NET 10 SDK first (winget install Microsoft.DotNet.SDK.10)
exit /b 1
:publish_failed
echo dotnet publish failed, see the output above.
exit /b 1
:no_host_venv
echo Cannot find %HOST_PY%
echo Set up the arthur-drive-host venv first (see its README), or set HOST_REPO.
exit /b 1
:host_wrong_python
echo The arthur-drive-host venv is not Python 3.12 - recreate it per its README.
exit /b 1
:host_sync_failed
echo Syncing the arthur-drive-host venv failed, see pip's output above.
echo Stopping here: packaging without the sync could ship outdated packages.
exit /b 1
:host_build_failed
echo PyInstaller failed 3 times. If the errors mention files that cannot be opened,
echo antivirus scanning is the usual cause - exclude %HOST_REPO% from it and rerun.
exit /b 1
:host_smoke_failed
echo The packaged service failed its smoke test, see the output above.
exit /b 1
:host_copy_failed
echo Copying the packaged service into staging\app\host failed.
exit /b 1
:manager_smoke_failed
echo The packaged manager failed its smoke test, see the output above.
exit /b 1
:no_iscc
echo Cannot find ISCC.exe - install Inno Setup 6 first (winget install --id JRSoftware.InnoSetup)
exit /b 1
:iscc_failed
echo Inno Setup failed, see the output above.
exit /b 1
