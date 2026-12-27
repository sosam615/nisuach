# Builds the Android app. Needs a JDK 17+ and the Android SDK (both come with Android Studio).
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $env:JAVA_HOME) { $env:JAVA_HOME = Join-Path $env:ProgramFiles 'Android\Android Studio\jbr' }
if (-not $env:ANDROID_HOME) { $env:ANDROID_HOME = Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
$gradle = (Get-Command gradle -ErrorAction SilentlyContinue).Source
if (-not $gradle) {
  $gradle = Get-ChildItem (Join-Path $env:USERPROFILE '.gradle\wrapper\dists\gradle-8.14*\*\*\bin\gradle.bat') -ErrorAction SilentlyContinue |
            Select-Object -First 1 -ExpandProperty FullName
}
if (-not $gradle) { throw 'Gradle 8.13 or newer was not found.' }
# Gradle prints warnings to stderr; they must not stop the script, only a bad exit code does.
$ErrorActionPreference = 'Continue'
& $gradle -p $here assembleDebug
if ($LASTEXITCODE -ne 0) { throw 'Android build failed' }
$ErrorActionPreference = 'Stop'
$out = Join-Path $here '..\dist'
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item (Join-Path $here 'app\build\outputs\apk\debug\app-debug.apk') (Join-Path $out 'Menaseh.apk') -Force
"Built " + (Resolve-Path (Join-Path $out 'Menaseh.apk'))
