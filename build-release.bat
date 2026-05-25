@echo off
setlocal EnableDelayedExpansion
title GuIlty Account Manager — Release Builder

set "PROJECT_DIR=%~dp0GuIlty Account Manager"
set "PROJECT_FILE=%PROJECT_DIR%\GuIlty Account Manager.csproj"
set "PUBLISH_DIR=%~dp0dist\publish"
set "INSTALLER_DIR=%~dp0dist\installer"

echo.
echo  ================================================
echo   GuIlty Account Manager — Release Build
echo  ================================================
echo.

:: ── 1. Verify dotnet is installed ────────────────────────────────────────────
where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERROR] dotnet not found. Install .NET 8 SDK from:
    echo         https://dotnet.microsoft.com/download/dotnet/8.0
    pause & exit /b 1
)

:: ── 2. Clean previous output ─────────────────────────────────────────────────
echo [1/4] Cleaning previous build...
if exist "%PUBLISH_DIR%" rmdir /s /q "%PUBLISH_DIR%"
if exist "%INSTALLER_DIR%" rmdir /s /q "%INSTALLER_DIR%"
mkdir "%PUBLISH_DIR%"
mkdir "%INSTALLER_DIR%"

:: ── 3. Publish — self-contained, 64-bit, no debug symbols ───────────────────
echo [2/4] Publishing (this takes ~60 seconds)...
dotnet publish "%PROJECT_FILE%" ^
    -c Release ^
    -r win-x64 ^
    --self-contained true ^
    -o "%PUBLISH_DIR%" ^
    /p:DebugType=none ^
    /p:DebugSymbols=false ^
    /p:Optimize=true ^
    /p:GenerateDocumentationFile=false ^
    --nologo

if errorlevel 1 (
    echo.
    echo [ERROR] Publish failed. Fix build errors above then retry.
    pause & exit /b 1
)
echo        Publish succeeded.

:: ── 4. Remove leftover debug/dev files from publish output ───────────────────
echo [3/4] Stripping debug artifacts...
del /q "%PUBLISH_DIR%\*.pdb"    2>nul
del /q "%PUBLISH_DIR%\*.xml"    2>nul
del /q "%PUBLISH_DIR%\*.json"   2>nul

:: ── 5. Compile installer (optional — requires Inno Setup 6) ──────────────────
echo [4/4] Building installer...
set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"

if exist "%ISCC%" (
    "%ISCC%" "%~dp0installer.iss"
    if errorlevel 1 (
        echo [WARNING] Inno Setup compiler returned an error.
    ) else (
        echo.
        echo  ✓ Installer created in: dist\installer\
    )
) else (
    echo [INFO] Inno Setup 6 not found — skipping installer.
    echo        Install from: https://jrsoftware.org/isdl.php
    echo        Then re-run this script, or manually run installer.iss
)

echo.
echo  ================================================
echo   Build complete!
echo   Published files : dist\publish\
echo   Installer       : dist\installer\
echo  ================================================
echo.
pause
