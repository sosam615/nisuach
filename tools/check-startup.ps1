$run = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue).Nisuach
'Run entry: ' + $run
$exe = Join-Path $env:LOCALAPPDATA 'Nisuach\Nisuach.exe'
'exe exists: ' + (Test-Path $exe)
$ok = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' -ErrorAction SilentlyContinue).Nisuach
if ($ok) { 'StartupApproved first byte: ' + $ok[0] + ' (2 = enabled, 3 = disabled)' } else { 'StartupApproved: no entry (enabled by default)' }
Get-Process Nisuach -ErrorAction SilentlyContinue | ForEach-Object { 'running since ' + $_.StartTime }
