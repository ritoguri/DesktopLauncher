param([string]$Version)
$ErrorActionPreference='Stop'
$root=Join-Path $env:RUNNER_TEMP '旧 開発版'
New-Item -Type Directory $root | Out-Null
Copy-Item .\dist\DesktopLauncher\* $root
Set-Content "$root\shift-card.wav" 'sample'
Set-Content "$root\WidgeTribe.exe" 'old'
[Reflection.Assembly]::LoadFile("$pwd\dist\WidgeTribe-Repair-v$Version.exe") | Out-Null
[Repair]::Install($root)
$hash=(Get-FileHash .\dist\DesktopLauncher\WidgeTribe.exe).Hash
if((Get-FileHash "$root\WidgeTribe.exe").Hash -ne $hash){throw 'Repair failed'}
$exe="$root\WidgeTribe.exe"
Remove-Item -LiteralPath $exe
Add-Type -TypeDefinition 'using System.Threading; public class WaitingApp { public static void Main(string[] args){using(var ready=EventWaitHandle.OpenExisting(args[0])){ready.WaitOne(30000);}}}' -OutputAssembly $exe -OutputType WindowsApplication
$signal='Local\WidgeTribeUpdate'+[guid]::NewGuid().ToString('N')
$wait=New-Object Threading.EventWaitHandle($false,[Threading.EventResetMode]::ManualReset,$signal)
$old=Start-Process $exe -ArgumentList $signal -PassThru
$zipPath="$pwd\dist\DesktopLauncher-v$Version.zip"
function Invoke-WebRequest {param([switch]$UseBasicParsing,$Uri,$OutFile) Copy-Item -LiteralPath $zipPath -Destination $OutFile}
& "$root\Update.ps1" -Url "https://github.com/ritoguri/DesktopLauncher/releases/download/v$Version/DesktopLauncher-v$Version.zip" -LauncherPid $old.Id -Signal $signal
if(!$old.HasExited -or (Get-FileHash $exe).Hash -ne $hash -or (Get-Content "$root\shift-card.wav") -ne 'sample'){throw 'Update failed'}
$running=@(Get-Process WidgeTribe | Where-Object {$_.Path -eq $exe})
if($running.Count -ne 1){throw 'Restart failed'}
$running[0].Kill()
$wait.Dispose()
