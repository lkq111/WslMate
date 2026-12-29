@echo off
setlocal
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] Could not find .NET Framework 4.x csc.exe at "%CSC%"
    exit /b 1
)

echo Building WslMate (WslTray.exe)...
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 ^
    /win32icon:"%~dp0app.ico" ^
    /out:"%~dp0WslTray.exe" ^
    /reference:System.dll ^
    /reference:System.Drawing.dll ^
    /reference:System.Windows.Forms.dll ^
    "%~dp0Core.cs" "%~dp0Controls.cs" "%~dp0MonitorForm.cs" "%~dp0WslTray.cs"

if errorlevel 1 (
    echo [ERROR] Build failed.
    exit /b 1
)

echo [OK] Built "%~dp0WslTray.exe"
exit /b 0
