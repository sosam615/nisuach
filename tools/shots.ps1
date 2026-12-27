# Renders docs\images\*.png from the real Windows forms with made-up demo text.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$exe = Join-Path $env:TEMP 'nisuach-shots.exe'
$src = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }) + (Join-Path $root 'tools\shots.cs')
& $csc /nologo /codepage:65001 /target:exe /main:Nisuach.Shots "/out:$exe" `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll /r:System.Security.dll `
  "/r:$fw\WPF\UIAutomationClient.dll" "/r:$fw\WPF\UIAutomationTypes.dll" "/r:$fw\WPF\WindowsBase.dll" $src
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& $exe (Join-Path $root 'docs\images') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Rendering failed' }
