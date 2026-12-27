Get-Content (Join-Path $env:APPDATA 'Nisuach\settings.ini') -Encoding UTF8 | Where-Object { $_ -notmatch 'key|token' }
