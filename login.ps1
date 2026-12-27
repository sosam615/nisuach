# Sign Nisuach in to your Claude subscription with a LONG-LIVED token (no more re-login every few days).
# Steps: 1) a link appears -> open it in your browser and approve  2) paste the code it shows here
#        3) paste the token it prints into the hidden prompt. The token is stored encrypted for this Windows user only.
Get-ChildItem env: | Where-Object { $_.Name -match '^(CLAUDE|ANTHROPIC)' } | ForEach-Object { Remove-Item "env:$($_.Name)" }
$claude = Get-ChildItem "$env:LOCALAPPDATA\Claude-Data" -Recurse -Filter claude.exe -ErrorAction SilentlyContinue |
  Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $claude) { $claude = "$env:USERPROFILE\.local\bin\claude.exe" }
Write-Host "Claude CLI: $claude"
& $claude setup-token
Write-Host ""
$sec = Read-Host "Paste the token printed above (hidden), then Enter" -AsSecureString
$tok = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
$tok = ($tok -replace '\s', '')
if ($tok.Length -lt 30) { Write-Host "No valid token received." -ForegroundColor Red; Start-Sleep 5; exit 1 }
Add-Type -AssemblyName System.Security
$dir = Join-Path $env:APPDATA 'Nisuach'
New-Item -ItemType Directory -Force $dir | Out-Null
$bytes = [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($tok), $null, 'CurrentUser')
[IO.File]::WriteAllBytes((Join-Path $dir 'token.dat'), $bytes)
# check that it works
$env:CLAUDE_CODE_OAUTH_TOKEN = $tok
$r = "reply with the single word OK" | & $claude -p --model claude-haiku-5-5 --tools "" --no-session-persistence 2>&1
Remove-Item env:CLAUDE_CODE_OAUTH_TOKEN
if ("$r" -match 'OK') { Write-Host "Connected. Nisuach is ready." -ForegroundColor Green } else { Write-Host "Saved, but the test failed: $r" -ForegroundColor Yellow }
# restart the app so it picks the token up
Get-Process Nisuach -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 1
$exe = Join-Path $env:LOCALAPPDATA 'Nisuach\Nisuach.exe'
if (Test-Path $exe) { Start-Process $exe }
Start-Sleep -Seconds 3
