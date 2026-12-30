param([string]$Url,[int]$LauncherPid,[string]$Signal)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$temp=Join-Path $env:TEMP ('DesktopLauncher-'+[guid]::NewGuid())
$backup=Join-Path (Split-Path $root) ('DesktopLauncher-backup-'+[guid]::NewGuid())
$closed=$false
$target=Join-Path $root 'WidgeTribe.exe'
$pause=Join-Path $root 'update-paused.flag'
try {
 $app=Get-Process -Id $LauncherPid -ErrorAction Stop
 if($app.Path -ne $target -or $Signal -notmatch '^Local\\WidgeTribeUpdate[a-f0-9]{32}$'){throw 'Unexpected launcher'}
 $null=$app.Handle
 $ready=[Threading.EventWaitHandle]::OpenExisting($Signal)
 if($Url -notmatch '^https://github\.com/ritoguri/DesktopLauncher/releases/download/v\d+/DesktopLauncher-v\d+\.zip$'){throw 'Invalid release URL'}
 New-Item -ItemType Directory $temp | Out-Null
 [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
 Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile "$temp\release.zip"
 Expand-Archive -LiteralPath "$temp\release.zip" -DestinationPath "$temp\new"
 $new=Join-Path $temp 'new\DesktopLauncher'
 if(!(Test-Path "$new\Start.cmd") -or !(Test-Path "$new\Launcher.cs")){throw 'Invalid release package'}
 $exe=Join-Path $new 'WidgeTribe.exe'
 if(!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath "$new\Update.ps1")){throw 'Incomplete update'}
 $files=@(Get-ChildItem -LiteralPath $new -File)
 New-Item -Type Directory -Path $backup | Out-Null
 foreach($item in $files){
    $dest=Join-Path $root $item.Name
    if(Test-Path -LiteralPath $dest){Copy-Item -LiteralPath $dest -Destination $backup}
 }
 $data=Join-Path $env:LOCALAPPDATA 'DesktopLauncher'
 if(Test-Path -LiteralPath $data){Copy-Item -LiteralPath $data -Destination (Join-Path $backup 'UserData') -Recurse}
 $null=$ready.Set()
 if(!$app.WaitForExit(180000)){throw 'アプリの終了を確認できず、更新を中止しました。'}
 $closed=$true
 $app.Dispose()
 $ready.Dispose()
 $timer=[Diagnostics.Stopwatch]::StartNew()
 do {
   try { $handle=[IO.File]::Open($target,'Open','ReadWrite','None'); $handle.Dispose(); break }
   catch [IO.IOException] { if($timer.Elapsed.TotalSeconds -gt 15){throw}; Start-Sleep -Milliseconds 250 }
 } while($true)
 try {
   foreach($item in $files){ Copy-Item -LiteralPath $item.FullName -Destination $root -Force }
   Remove-Item -LiteralPath $pause -ErrorAction SilentlyContinue
   $started=Start-Process -FilePath $target -WorkingDirectory $root -PassThru
   if($started.WaitForExit(3500)){throw '更新後の起動に失敗しました。'}
   $closed=$false
 } catch {
   Get-ChildItem -LiteralPath $backup -File | Copy-Item -Destination $root -Force
   throw
 }
} catch {
 $reason=$_.Exception.Message
 if($closed){
   try { Set-Content -LiteralPath $pause -Value 'paused'; Start-Process -FilePath $target -WorkingDirectory $root } catch { $reason += $_.Exception.Message }
 }
 if($env:WIDGETRIBE_TEST -eq "1"){throw $reason}
 Add-Type -AssemblyName System.Windows.Forms
 [System.Windows.Forms.MessageBox]::Show($reason,'WidgeTribe 更新エラー') | Out-Null
} finally { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
