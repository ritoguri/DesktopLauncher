@echo off
setlocal
set "LAUNCHER_CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%LAUNCHER_CSC%" set "LAUNCHER_CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%LAUNCHER_CSC%" (
  echo Microsoft .NET Framework 4.x compiler was not found.
  pause
  exit /b 1
)
if not exist "%~dp0Consolidate-v39.exe" (
  "%LAUNCHER_CSC%" /nologo /codepage:65001 /target:winexe "/win32icon:%~dp0App.ico" /out:"%~dp0Consolidate-v39.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.Core.dll /r:System.Security.dll "%~dp0Launcher.cs" "%~dp0GoogleCalendar.cs" "%~dp0Extras.cs" "%~dp0LayerBar.cs" "%~dp0ClockEditing.cs" "%~dp0Update.cs" "%~dp0V19.cs" "%~dp0ShiftAlerts.cs" "%~dp0Weather.cs" "%~dp0DesktopTools.cs" "%~dp0Pomodoro.cs" /r:System.Web.Extensions.dll
  if errorlevel 1 (
    pause
    exit /b 1
  )
)
start "" "%~dp0Consolidate-v39.exe"
