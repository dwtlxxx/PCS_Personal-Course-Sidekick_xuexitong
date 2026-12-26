param([string]$ProjectRoot)
$ErrorActionPreference = 'Stop'
if (-not $ProjectRoot) { $ProjectRoot = Split-Path -Parent $PSScriptRoot }
$bin = Join-Path $ProjectRoot 'build\bin'
New-Item -ItemType Directory -Force -Path $bin | Out-Null
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$coreRefs = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xml.dll','/r:System.Xml.Linq.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationClient.dll','/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationTypes.dll','/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll')
$coreSrc = @(Get-ChildItem (Join-Path $ProjectRoot 'src\Pcs.Core') -Recurse -Filter '*.cs' | ForEach-Object { $_.FullName })
$coreOut = Join-Path $bin 'Pcs.Core.dll'
& $csc /nologo /target:library /platform:x64 /optimize+ /utf8output "/out:$coreOut" @coreRefs @coreSrc
if ($LASTEXITCODE -ne 0) { Write-Output 'CORE BUILD FAIL'; exit 1 }
Write-Output ('CORE BUILD OK bytes=' + (Get-Item $coreOut).Length + ' sources=' + $coreSrc.Count)
$appSrc = @(Get-ChildItem (Join-Path $ProjectRoot 'src\Pcs.App') -Recurse -Filter '*.cs' | ForEach-Object { $_.FullName })
$appRefs = $coreRefs + ('/r:' + $coreOut)
$appOut = Join-Path $bin 'PCS5.exe'
$appIcon = Join-Path $ProjectRoot 'src\Pcs.App\Assets\pcs.ico'
if (-not (Test-Path -LiteralPath $appIcon)) { Write-Output ('ICON MISSING ' + $appIcon); exit 1 }
$appResName = 'Pcs.App.pcs.ico'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /utf8output "/main:Pcs.Program" "/out:$appOut" "/win32icon:$appIcon" "/resource:$appIcon,$appResName" @appRefs @appSrc
if ($LASTEXITCODE -ne 0) { Write-Output 'APP BUILD FAIL'; exit 1 }
Write-Output ('APP BUILD OK bytes=' + (Get-Item $appOut).Length + ' sources=' + $appSrc.Count)
$ka = Join-Path $ProjectRoot 'distfiles\保活代码'
if (Test-Path $ka) { Copy-Item $ka (Join-Path $bin '保活代码') -Recurse -Force }
