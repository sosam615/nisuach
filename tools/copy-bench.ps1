$out = Join-Path $PSScriptRoot '..\bench-out'
New-Item -ItemType Directory -Force $out | Out-Null
$log = Join-Path $env:LOCALAPPDATA 'Nisuach\log.txt'
Get-Content $log -Tail 60 -Encoding UTF8 | Set-Content (Join-Path $out 'log-tail.txt') -Encoding UTF8
Select-String -Path $log -Pattern 'openrouter bench' | ForEach-Object { $_.Line } | Set-Content (Join-Path $out 'bench-log.txt') -Encoding UTF8
$b = Join-Path $env:APPDATA 'Nisuach\bench.txt'
if (Test-Path $b) { Copy-Item $b (Join-Path $out 'bench.txt') -Force; 'bench.txt copied' } else { 'no bench.txt yet' }
$pp = Join-Path $env:APPDATA 'Nisuach\bench-partial.txt'
if (Test-Path $pp) { Copy-Item $pp (Join-Path $out 'bench-partial.txt') -Force; 'partial copied' }
'bench lines in log: ' + (Get-Content (Join-Path $out 'bench-log.txt') | Measure-Object -Line).Lines
Get-Process Nisuach -ErrorAction SilentlyContinue | Select-Object Id, StartTime
