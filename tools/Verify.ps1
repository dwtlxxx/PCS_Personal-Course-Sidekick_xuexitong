param([string]$ProjectRoot)
$ErrorActionPreference = 'Continue'
if (-not $ProjectRoot) { $ProjectRoot = Split-Path -Parent $PSScriptRoot }
$ProjectRoot = (Resolve-Path -LiteralPath $ProjectRoot -ErrorAction Stop).Path
$log = New-Object System.Collections.Generic.List[string]
function Say($s) { $script:log.Add([string]$s); Write-Output $s }
$failed = 0; $checks = 0
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
Say ('PCS VERIFY ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Build.ps1') -ProjectRoot $ProjectRoot | ForEach-Object { Say $_ }
if ($LASTEXITCODE -ne 0) { Say 'RESULT FAIL build'; exit 1 }
$bin = Join-Path $ProjectRoot 'build\bin'; $core = Join-Path $bin 'Pcs.Core.dll'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xml.dll','/r:System.Xml.Linq.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationClient.dll','/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationTypes.dll','/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll',('/r:' + $core))
$testDir = Join-Path $ProjectRoot 'build\tests'; New-Item -ItemType Directory -Force -Path $testDir | Out-Null
Copy-Item -LiteralPath $core -Destination (Join-Path $testDir 'Pcs.Core.dll') -Force
 $expected = @{ 'VisionTests'=13; 'MethodTests'=36; 'AiTests'=55; 'StoreTests'=37; 'AnswerPipelineTests'=17; 'CoachTests'=16; 'CourseLoopTests'=15; 'CourseTests'=27; 'PreflightTests'=13; 'RecipeStorageTests'=16; 'AiErrorTests'=6 }
$totalPass = 0
foreach ($t in (Get-ChildItem (Join-Path $ProjectRoot 'tests') -Filter '*.cs' | Sort-Object Name)) {
  $name = [IO.Path]::GetFileNameWithoutExtension($t.Name)
  $exe = Join-Path $testDir ($name + '.exe')
  & $csc /nologo /target:exe /platform:x64 /optimize+ /utf8output ("/out:$exe") @refs $t.FullName | Out-Null
  if ($LASTEXITCODE -ne 0) { Say ('COMPILE FAIL ' + $name); $failed++; continue }
  $output = & $exe 2>&1
  $rc = $LASTEXITCODE
  $lines = @($output | ForEach-Object { [string]$_ })
  $pass = @($lines | Where-Object { $_ -match '^PASS ' }).Count
  $bad = @($lines | Where-Object { $_ -match '^FAIL ' }).Count
  $totalPass += $pass
  Say ('TEST ' + $name + ' exit=' + $rc + ' pass=' + $pass + ' fail=' + $bad)
  if ($rc -ne 0 -or $bad -gt 0) { $failed++; foreach ($fl in @($lines | Where-Object { $_ -match '^FAIL ' })) { Say ('  ' + $fl) } }
  if ($expected.ContainsKey($name) -and $pass -lt $expected[$name]) { Say ('  FAIL expected >= ' + $expected[$name] + ' for ' + $name); $failed++ }
}
Say ('core checks passed=' + $totalPass)
 if ($totalPass -lt 251) { Say 'FAIL core total < 251'; $failed++ }
$outDir = Join-Path $ProjectRoot 'build\selftest'
$report = Join-Path $outDir 'selftest-report.txt'
$start = Get-Date
& (Join-Path $bin 'PCS5.exe') --selftest $outDir | Out-Null
for ($i = 0; $i -lt 120; $i++) { if (Test-Path $report) { $fi = Get-Item $report; if ($fi.LastWriteTime -gt $start.AddSeconds(-2)) { break } }; Start-Sleep -Milliseconds 300 }
if (-not (Test-Path $report)) { Say 'FAIL selftest report missing'; $failed++ } else {
  $text = [IO.File]::ReadAllText($report, [Text.Encoding]::UTF8)
  foreach ($line in ($text -split "`n")) { if ($line -match '^TEXT-|^GEOM-|^FAIL |^checks=|^RESULT') { Say ('  ' + $line.TrimEnd()) } }
  if ($text -notmatch 'RESULT PASS') { Say 'FAIL selftest'; $failed++ }
  $cm = [regex]::Match($text, 'checks=(\d+)')
  if (-not $cm.Success) { Say 'FAIL selftest checks line missing'; $failed++ }
 elseif ([int]$cm.Groups[1].Value -lt 799) { Say ('FAIL UI assert floor: checks=' + $cm.Groups[1].Value + ' < 799'); $failed++ }
  $audit = @($text -split "`n" | Where-Object { $_ -match '^(TEXT-|GEOM-)' })
  if ($audit.Count -gt 0) { Say ('FAIL UI audit lines: ' + $audit.Count); foreach ($a in $audit) { Say ('  ' + $a.TrimEnd()) }; $failed++ }
  $crashes = @(Get-ChildItem (Join-Path $ProjectRoot 'build\bin') -Filter 'crash-*.log' -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -gt $start })
  if ($crashes.Count -gt 0) { Say ('FAIL crash logs during selftest: ' + $crashes.Count); $failed++ }
  $must = @('longgrass.png','workshop.png','answer.png','settings.png','demo-step0.png','demo-step1.png','demo-step2.png','demo-step3.png','demo-step4.png','demo-recognized.png','guide.png')
  $pngs = @(Get-ChildItem $outDir -Filter '*.png')
  Say ('app screenshots=' + $pngs.Count + ' expected=' + $must.Count)
  if ($pngs.Count -lt 11) { Say 'FAIL screenshots < 11'; $failed++ }
  foreach ($n in $must) {
    $f = Join-Path $outDir $n
    if (-not (Test-Path $f)) { Say ('FAIL missing screenshot ' + $n); $failed++ }
    elseif ((Get-Item $f).LastWriteTime -lt $start.AddSeconds(-2)) { Say ('FAIL stale screenshot ' + $n); $failed++ }
  }
}
# ---- sensitive scan (tools\Check-Sensitive.ps1): failure blocks overall RESULT ----
$sensitiveState = 'FAIL'
$sensitiveScript = Join-Path $PSScriptRoot 'Check-Sensitive.ps1'
if (-not (Test-Path -LiteralPath $sensitiveScript)) { Say 'FAIL sensitive scanner missing'; $failed++ } else {
  $scanLines = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $sensitiveScript -ProjectRoot $ProjectRoot 2>&1)
  $scanRc = $LASTEXITCODE
  foreach ($sl in $scanLines) { Say ('  ' + [string]$sl) }
  $scanText = ($scanLines | ForEach-Object { [string]$_ }) -join "`n"
  $sm = [regex]::Match($scanText, '(?m)^RESULT (PASS|FAIL)')
  $si = [regex]::Match($scanText, 'SENSITIVE SUMMARY files=(\d+) issues=(\d+) result=(PASS|FAIL)')
  if ($si.Success) { Say ('sensitive files=' + $si.Groups[1].Value + ' issues=' + $si.Groups[2].Value + ' result=' + $si.Groups[3].Value) }
  if ($scanRc -eq 0 -and $sm.Success -and $sm.Groups[1].Value -eq 'PASS') { $sensitiveState = 'PASS' }
  else { Say ('FAIL sensitive scan exit=' + $scanRc + ' result=' + $sm.Groups[1].Value); $failed++ }
}
$reportPath = Join-Path $ProjectRoot ('build\reports')
New-Item -ItemType Directory -Force -Path $reportPath | Out-Null
if ($failed -gt 0) { Say ('RESULT FAIL count=' + $failed + ' sensitive=' + $sensitiveState); $verifyExit = 1 } else { Say ('RESULT PASS sensitive=' + $sensitiveState); $verifyExit = 0 }
[IO.File]::WriteAllLines((Join-Path $reportPath ('verify-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.txt')), $log, (New-Object Text.UTF8Encoding($false)))
exit $verifyExit
