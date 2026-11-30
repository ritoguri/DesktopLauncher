@echo off
setlocal
set "LAUNCHER_CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%LAUNCHER_CSC%" set "LAUNCHER_CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%LAUNCHER_CSC%" (
  echo Microsoft .NET Framework 4.x compiler was not found.
  pause
  exit /b 1
)
if not exist "%~dp0DesktopLauncher-v13.exe" (
  "%LAUNCHER_CSC%" /nologo /codepage:65001 /target:winexe /out:"%~dp0DesktopLauncher-v13.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.Core.dll /r:System.Security.dll "%~dp0Launcher.cs" "%~dp0GoogleCalendar.cs"
  if errorlevel 1 (
    pause
    exit /b 1
  )
)
start "" "%~dp0DesktopLauncher-v13.exe"
