param([string]$Url,[int]$LauncherPid)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$temp=Join-Path $env:TEMP ('DesktopLauncher-'+[guid]::NewGuid())
$backup=Join-Path (Split-Path $root) ('DesktopLauncher-backup-'+[guid]::NewGuid())
try {
 if($Url -notmatch '^https://github\.com/ritoguri/DesktopLauncher/releases/download/v\d+/DesktopLauncher-v\d+\.zip$'){throw 'Invalid release URL'}
 New-Item -ItemType Directory $temp | Out-Null
 [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
 Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile "$temp\release.zip"
 Expand-Archive -LiteralPath "$temp\release.zip" -DestinationPath "$temp\new"
 $new=Join-Path $temp 'new\DesktopLauncher'
 if(!(Test-Path "$new\Start.cmd") -or !(Test-Path "$new\Launcher.cs")){throw 'Invalid release package'}
 $csc=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
 if(!(Test-Path $csc)){$csc=Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'}
 $version=[regex]::Match($Url,'DesktopLauncher-v(\d+)\.zip$').Groups[1].Value
 $exe=Join-Path $new "WidgeTribe.exe"
 $sources=@(Get-ChildItem $new -Filter *.cs | ForEach-Object {$_.FullName})
 & $csc /nologo /codepage:65001 /target:winexe "/win32icon:$new\App.ico" "/out:$exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.Core.dll /r:System.Security.dll /r:System.Web.Extensions.dll $sources
 if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
 Copy-Item $root $backup -Recurse
 $data=Join-Path $env:LOCALAPPDATA 'DesktopLauncher'
 if(Test-Path $data){Copy-Item $data (Join-Path $backup 'UserData') -Recurse}
 Stop-Process -Id $LauncherPid -ErrorAction SilentlyContinue
 Wait-Process -Id $LauncherPid -Timeout 15 -ErrorAction SilentlyContinue
 if(Get-Process -Id $LauncherPid -ErrorAction SilentlyContinue){throw "WidgeTribe is still running"}
 try { Copy-Item "$new\*" $root -Recurse -Force; Start-Process (Join-Path $root "WidgeTribe.exe") } catch { Copy-Item "$backup\*" $root -Recurse -Force; Start-Process (Join-Path $root 'Start.cmd'); throw }
 $key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
 if((Get-ItemProperty $key -Name DesktopLauncher -ErrorAction SilentlyContinue)){Set-ItemProperty $key -Name DesktopLauncher -Value ('"'+(Join-Path $root "WidgeTribe.exe")+'"')}
} catch { Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.MessageBox]::Show($_.Exception.Message,'WidgeTribe update') | Out-Null } finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }
