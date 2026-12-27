# Builds benchmarks\openrouter-under-0.5-<date>.md from bench-out\bench.txt (+ live prices) and archives the raw answers.
$root = Split-Path $PSScriptRoot -Parent
$src  = Join-Path $root 'bench-out\bench.txt'
$dest = Join-Path $root 'benchmarks'
New-Item -ItemType Directory -Force $dest | Out-Null
$lines = Get-Content $src -Encoding UTF8
$date = (Get-Date).ToString('yyyy-MM-dd')
Copy-Item $src (Join-Path $dest "raw-answers-$date.txt") -Force
$prices = @{}
try { (Invoke-RestMethod https://openrouter.ai/api/v1/models).data | ForEach-Object { $prices[$_.id] = $_ } } catch {}

# Models whose Hebrew->Hebrew answer was judged bad or risky by reading it (see raw answers).
$badHe = @{
 'mistralai/mistral-small-24b-instruct-2501' = 'דקדוק שבור בעברית ("בגלל הילד חולה")';
 'microsoft/phi-4' = 'ענה במקום לנסח'; 'rekaai/reka-edge' = 'עברית שבורה, המציא תוכן';
 'meta-llama/llama-3.1-8b-instruct' = 'ענה במקום לנסח'; 'meta-llama/llama-3.2-3b-instruct' = 'עברית שבורה';
 'qwen/qwen-2.5-72b-instruct' = 'אותיות לטיניות בתוך המילים'; 'qwen/qwen3.5-flash-02-23' = 'מדפיס את החשיבה שלו';
 'google/gemma-3-4b-it' = 'מוסיף תו > בתחילת התשובה'; 'google/gemma-3-27b-it' = 'שינה את התוכן (הוסיף התנצלות)';
 'qwen/qwen3-14b' = 'הוסיף אימוג׳י ושינה ניסוח'; 'qwen/qwen3-30b-a3b-instruct-2507' = 'שינה את המשמעות ("להישאר")';
 'inclusionai/ling-3.1-flash' = 'טעות ("למחרת")'; 'qwen/qwen3.7-flash' = 'סידר מחדש, פחות טבעי'
}
$rows = @(); $id = $null; $en = $null; $he = $null; $ents = @()
for ($i = 0; $i -lt $lines.Count; $i++) {
  $l = $lines[$i]
  if ($l -match '^=== (\S+)\s+en=(\S+?)s?\s+he=(\S+?)s?$') {
    $ents += [pscustomobject]@{ id = $Matches[1]; en = $Matches[2]; he = $Matches[3]; enText = $lines[$i+1]; heText = $lines[$i+2] }
  }
}
foreach ($e in $ents) {
  $ok = ($e.en -notmatch 'FAIL') -and ($e.he -notmatch 'FAIL')
  $a = $null; $b = $null; $avg = $null
  if ($ok) { $a = [double]::Parse($e.en, [Globalization.CultureInfo]::InvariantCulture); $b = [double]::Parse($e.he, [Globalization.CultureInfo]::InvariantCulture); $avg = [math]::Round(($a + $b) / 2, 1) }
  $notes = @()
  if ($ok) {
    if ($e.enText -notmatch 'Thursday') { $notes += 'בדוא״ל שינה את היום (חמישי)' }
    if ($e.enText -notmatch 'Dan') { $notes += 'איבד את השם דני' }
    if ($e.enText -match 'hope this message finds') { $notes += 'הוסיף משפטי נימוס' }
    if ($badHe.ContainsKey($e.id)) { $notes += 'עברית: ' + $badHe[$e.id] }
  } else { $notes += $e.enText.Substring(5) }
  $p = $prices[$e.id]
  $inM = $null; $outM = $null; $per1k = $null; $vis = ''
  if ($p) {
    $inM = [double]$p.pricing.prompt * 1e6; $outM = [double]$p.pricing.completion * 1e6
    $per1k = [math]::Round((2000 * $inM + 400 * $outM) / 1000, 2)
    $vis = if ($p.architecture.input_modalities -contains 'image') { 'כן' } else { 'לא' }
  }
  $rows += [pscustomobject]@{ id = $e.id; ok = $ok; avg = $avg; en = $a; he = $b; inM = $inM; outM = $outM; per1k = $per1k; vis = $vis; notes = ($notes -join '; '); clean = ($ok -and $notes.Count -eq 0) }
}
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("# בנצ'מרק OpenRouter – מודלים עד `$0.5 למיליון טוקנים ($date)")
[void]$sb.AppendLine()
[void]$sb.AppendLine("נמדד מתוך מנסח עם מפתח המשתמש. שתי משימות לכל מודל, טקסט בלבד, 6 בקשות במקביל, ספקים שלא שומרים תוכן: (1) מייל מעברית לאנגלית, (2) הודעת וואטסאפ מעברית לעברית. הטקסטים המצאה. זמנים בשניות; הם רועשים (אותו מודל יכול לקבל 2 או 20 שניות), לכן שווה להסתכל על הסדר הכללי ולא על עשיריות. המחיר: הערכה ל-1,000 ניסוחים (2000 טוקני קלט + 400 פלט).")
[void]$sb.AppendLine()
[void]$sb.AppendLine("## מודלים נקיים (ללא בעיות שזוהו), מהמהיר לאיטי")
[void]$sb.AppendLine()
[void]$sb.AppendLine('| מודל | ממוצע | מייל | עברית | $ ל-1,000 | רואה מסך |')
[void]$sb.AppendLine('|---|---|---|---|---|---|')
foreach ($r in ($rows | Where-Object { $_.clean } | Sort-Object avg)) {
  [void]$sb.AppendLine("| $($r.id) | $($r.avg) | $($r.en) | $($r.he) | $($r.per1k) | $($r.vis) |")
}
[void]$sb.AppendLine()
[void]$sb.AppendLine("## מודלים עם בעיה (נקראו התשובות)")
[void]$sb.AppendLine()
[void]$sb.AppendLine('| מודל | ממוצע | $ ל-1,000 | הערה |')
[void]$sb.AppendLine('|---|---|---|---|')
foreach ($r in ($rows | Where-Object { $_.ok -and -not $_.clean } | Sort-Object avg)) {
  [void]$sb.AppendLine("| $($r.id) | $($r.avg) | $($r.per1k) | $($r.notes) |")
}
[void]$sb.AppendLine()
[void]$sb.AppendLine("## נכשלו")
[void]$sb.AppendLine()
foreach ($r in ($rows | Where-Object { -not $_.ok })) { [void]$sb.AppendLine("- $($r.id): $($r.notes)") }
[void]$sb.AppendLine()
[void]$sb.AppendLine("התשובות המלאות: raw-answers-$date.txt באותה תיקייה.")
[System.IO.File]::WriteAllText((Join-Path $dest "openrouter-under-0.5-$date.md"), $sb.ToString(), (New-Object System.Text.UTF8Encoding($true)))
"clean=" + @($rows | Where-Object { $_.clean }).Count + " flagged=" + @($rows | Where-Object { $_.ok -and -not $_.clean }).Count + " failed=" + @($rows | Where-Object { -not $_.ok }).Count
