# Builds and installs Nisuach to %LOCALAPPDATA%\Nisuach, adds it to Windows startup,
# creates Desktop + Start Menu shortcuts and launches it.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $root 'build.ps1')

$dest = Join-Path $env:LOCALAPPDATA 'Nisuach'
New-Item -ItemType Directory -Force $dest | Out-Null

Get-Process Nisuach -ErrorAction SilentlyContinue | Stop-Process -Force
Get-CimInstance Win32_Process -Filter "Name='claude.exe'" | Where-Object { $_.CommandLine -like '*Nisuach*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 400
Copy-Item (Join-Path $root 'dist\Nisuach.exe') $dest -Force
Copy-Item (Join-Path $root 'dist\login.ps1') $dest -Force
$exe = Join-Path $dest 'Nisuach.exe'

# start with Windows
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Nisuach' -Value "`"$exe`""

# shortcuts named in Hebrew ("מנסח")
$name = -join ([char[]](0x05DE, 0x05E0, 0x05E1, 0x05D7))
$shell = New-Object -ComObject WScript.Shell
$places = @([Environment]::GetFolderPath('Desktop'), (Join-Path ([Environment]::GetFolderPath('Programs')) ''))
foreach ($dir in $places) {
  $lnk = $shell.CreateShortcut((Join-Path $dir "$name.lnk"))
  $lnk.TargetPath = $exe
  $lnk.WorkingDirectory = $dest
  $lnk.IconLocation = "$exe,0"
  $lnk.Description = 'Nisuach - rewrite text with Claude Haiku (Ctrl+Alt+Space)'
  $lnk.Save()
}

Start-Process $exe -ArgumentList '--first-run'
Write-Host "Installed to $dest and started."
