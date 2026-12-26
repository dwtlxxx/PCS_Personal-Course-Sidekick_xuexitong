param([string]$ProjectRoot)
$ErrorActionPreference = 'Stop'
if (-not $ProjectRoot) { $ProjectRoot = Split-Path -Parent $PSScriptRoot }
$log = New-Object System.Collections.Generic.List[string]
function Say($s) { $script:log.Add([string]$s); Write-Output $s }
Say ('PCS DIST ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Build.ps1') -ProjectRoot $ProjectRoot | ForEach-Object { Say $_ }
if ($LASTEXITCODE -ne 0) { Say 'RESULT FAIL build'; exit 1 }
$dist = Join-Path $ProjectRoot 'dist\PCS-6.6.2'
# 旧目录整体移入 artifacts\_archive（可恢复），避免上一次运行产生的文件混进新包
if (Test-Path $dist) {
  $archive = Join-Path $ProjectRoot ('artifacts\_archive\dist-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
  New-Item -ItemType Directory -Force -Path (Split-Path -Parent $archive) | Out-Null
  Move-Item -LiteralPath $dist -Destination $archive -Force
  Say ('old dist moved to ' + $archive)
}
New-Item -ItemType Directory -Force -Path $dist | Out-Null
Copy-Item (Join-Path $ProjectRoot 'build\bin\PCS5.exe') $dist -Force
Copy-Item (Join-Path $ProjectRoot 'build\bin\Pcs.Core.dll') $dist -Force
Copy-Item (Join-Path $ProjectRoot 'Start.cmd') $dist -Force
Copy-Item (Join-Path $ProjectRoot 'distfiles\先读我.txt') $dist -Force
Copy-Item (Join-Path $ProjectRoot 'distfiles\打不开网页时点我.cmd') $dist -Force
Copy-Item (Join-Path $ProjectRoot 'distfiles\保活代码') $dist -Recurse -Force
$files = @(Get-ChildItem $dist -Recurse -File)
$bytes = ($files | Measure-Object Length -Sum).Sum
Say ('dist files=' + $files.Count + ' bytes=' + $bytes)
[IO.File]::WriteAllLines((Join-Path $dist 'build-report.txt'), $log, (New-Object Text.UTF8Encoding($false)))
$zip = Join-Path $ProjectRoot 'dist\PCS-6.6.2.zip'
if (Test-Path $zip) { Move-Item -LiteralPath $zip -Destination (Join-Path $ProjectRoot ('artifacts\_archive\zip-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.zip')) -Force }
Compress-Archive -Path $dist -DestinationPath $zip -CompressionLevel Optimal
Say ('zip=' + $zip + ' bytes=' + (Get-Item $zip).Length)
Say 'RESULT PASS'
