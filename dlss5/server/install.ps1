# Puts the DLSS 5 server on this PC and starts it with Windows, in the background. Run again to update it. "install.ps1 -Remove" takes it away.
param([switch]$Remove, [string]$To = 'C:\QSBuild\dlss5')
$ErrorActionPreference = 'Stop'
$name = 'QuestShade DLSS 5 server'
$old = Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
if ($old) { Stop-ScheduledTask -TaskName $name; Unregister-ScheduledTask -TaskName $name -Confirm:$false; Start-Sleep 2 }
if ($Remove) { 'The DLSS 5 server is off and no longer starts with Windows.'; return }

New-Item -ItemType Directory -Force "$To\server" | Out-Null
foreach ($f in 'server.py', 'ear.py', 'render.py', 'faces.py', 'games.py', 'light.py', 'limits.py', 'lowrights.py', 'scene.py', 'overlay.py', 'overlay_bodycam.png', 'overlay_gopro.png', 'overlay_stamp.png') { Copy-Item "$PSScriptRoot\$f" "$To\server\$f" -Force }
& "$PSScriptRoot\build_faces.bat" "$To\run"
foreach ($f in "$To\py\Scripts\pythonw.exe", "$To\run\faces.exe", "$To\run\nvngx.dll", "$To\run\nvngx_dlssnr.dll", "$To\pc_key.txt") { if (-not (Test-Path $f)) { throw "Missing: $f" } }

if (-not (Test-Path "$To\run\sr\nvngx_dlss.dll")) { 'No run\sr\nvngx_dlss.dll: 720p videos stay 720p.' }

# Where Shutter's token is, so this PC can listen to Discord for him (ear.py). Only the path, never the token itself.
$token = Join-Path $PSScriptRoot '..\..\discord\token.txt'
if (Test-Path $token) { [IO.File]::WriteAllText("$To\shutter_token_path.txt", (Resolve-Path $token).Path) }

$me = "$env:USERDOMAIN\$env:USERNAME"
$run = New-ScheduledTaskAction -Execute "$To\py\Scripts\pythonw.exe" -Argument '-W ignore server.py' -WorkingDirectory "$To\server"
# When you sign in, and a look every 5 minutes: if it's still running nothing happens, if something stopped it, it comes back.
$when = @((New-ScheduledTaskTrigger -AtLogOn -User $me), (New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5)))
$how = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 6
$who = New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $name -Action $run -Trigger $when -Settings $how -Principal $who -Description 'Runs DLSS 5 on videos and photos QuestShade players send. Turn it off with the green 5 next to the clock.' | Out-Null
Start-ScheduledTask -TaskName $name
'The DLSS 5 server is on. It starts with Windows. Look for the green 5 next to the clock.'
