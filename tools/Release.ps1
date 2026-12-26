param([string]$ProjectRoot)
$ErrorActionPreference = 'Stop'
if (-not $ProjectRoot) { $ProjectRoot = Split-Path -Parent $PSScriptRoot }
$log = New-Object System.Collections.Generic.List[string]
function Say($s) { $script:log.Add([string]$s); Write-Output $s }
Say ('PCS RELEASE ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Verify.ps1') -ProjectRoot $ProjectRoot | ForEach-Object { Say $_ }
if ($LASTEXITCODE -ne 0) { Say 'RESULT FAIL verify'; exit 1 }
$stamp = Get-Date -Format 'HHmmss'
$out = Join-Path $ProjectRoot ('artifacts\PCS-6.6.2-' + $stamp)
New-Item -ItemType Directory -Force -Path $out | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $out 'docs') | Out-Null
Copy-Item (Join-Path $ProjectRoot 'build\bin\PCS5.exe') $out -Force
Copy-Item (Join-Path $ProjectRoot 'build\bin\Pcs.Core.dll') $out -Force
Copy-Item (Join-Path $ProjectRoot 'Start.cmd') $out -Force
Get-ChildItem (Join-Path $ProjectRoot 'docs') -Filter '*.md' | ForEach-Object { Copy-Item $_.FullName (Join-Path $out 'docs') -Force }
$files = @(Get-ChildItem $out -Recurse -File)
$bytes = ($files | Measure-Object Length -Sum).Sum
$exe = Get-Item (Join-Path $out 'PCS5.exe')
Say ('package files=' + $files.Count + ' bytes=' + $bytes + ' exe=' + $exe.Length)
[IO.File]::WriteAllLines((Join-Path $out '验证报告.txt'), $log, (New-Object Text.UTF8Encoding($false)))
$zip = Join-Path $ProjectRoot ('artifacts\PCS-6.6.2-portable-' + $stamp + '.zip')
Compress-Archive -Path $out -DestinationPath $zip -CompressionLevel Optimal
Say ('zip=' + (Get-Item $zip).Length + ' bytes')
Say 'RESULT PASS'
