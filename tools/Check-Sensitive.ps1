param([string]$ProjectRoot)

# PCS 敏感信息扫描（只读，不改任何文件）。
# 入口: powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\Check-Sensitive.ps1 -ProjectRoot <root>
# 本文件必须保存为 UTF-8 with BOM：PowerShell 5.1 读无 BOM 的中文脚本会乱码。
$ErrorActionPreference = 'Stop'
if (-not $ProjectRoot) { $ProjectRoot = Split-Path -Parent $PSScriptRoot }
$ProjectRoot = (Resolve-Path -LiteralPath $ProjectRoot -ErrorAction Stop).Path
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }

$script:Findings = New-Object System.Collections.Generic.List[object]
$script:Seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$script:ScannedFiles = 0

function Get-RelPath([string]$full) {
  if ($full.StartsWith($ProjectRoot, [StringComparison]::OrdinalIgnoreCase)) {
    $r = $full.Substring($ProjectRoot.Length)
    return $r.TrimStart([char[]]@('\', '/'))
  }
  return $full
}

function Add-Finding([string]$kind, [string]$rel, [int]$lineNo, [string]$summary) {
  $key = $kind + '|' + $rel + '|' + $lineNo
  if ($script:Seen.Add($key)) {
    $script:Findings.Add([pscustomobject]@{ Kind = $kind; Rel = $rel; Line = $lineNo; Summary = $summary })
  }
}

function Mask-Head([string]$s) {
  if ($null -eq $s) { return '' }
  if ($s.Length -le 8) { return $s.Substring(0, [Math]::Min(2, $s.Length)) + '…（' + $s.Length + ' 字符）' }
  return $s.Substring(0, 6) + '…（' + $s.Length + ' 字符）'
}
function Mask-Email([string]$a) {
  $i = $a.LastIndexOf('@')
  if ($i -lt 0) { return $a }
  $l = $a.Substring(0, $i)
  $d = $a.Substring($i + 1)
  if ($l.Length -le 2) { return $l.Substring(0, 1) + '***@' + $d }
  return $l.Substring(0, 2) + '***@' + $d
}
function Mask-Phone([string]$s) {
  $d = ($s -replace '[^0-9]', '')
  if ($d.Length -lt 7) { return $d }
  return $d.Substring(0, 3) + '****' + $d.Substring($d.Length - 4)
}
function Mask-Id([string]$s) {
  if ($s.Length -lt 8) { return '***' }
  return $s.Substring(0, 6) + '********' + $s.Substring($s.Length - 4)
}

# 明显的占位/示例值：xxxx、你的密钥、your key、sk-test、SECRET-TEST-KEY 等
function Test-PlaceholderText([string]$s) {
  if ($null -eq $s) { return $true }
  $t = $s.Trim().ToLowerInvariant()
  if ($t.Length -lt 4) { return $true }
  if ($t -match 'xxxx|你的|请填|示例|例如|样例|占位|placeholder|changeme|redacted|已隐藏|hidden') { return $true }
  if ($t -match '(^|[^a-z])(example|sample|dummy|fake|mock|your)([^a-z]|$)') { return $true }
  if ($t -match '(^|[^a-z])(test|demo)([^a-z]|$)') { return $true }
  if ($t -match '^([a-z0-9])\1+$') { return $true }
  if ($t -match '^[a-z]+[-_][0-9]+$') { return $true }
  return $false
}

function Test-PlaceholderEmail([string]$a) {
  $x = $a.ToLowerInvariant()
  $at = $x.LastIndexOf('@')
  if ($at -lt 1) { return $true }
  $l = $x.Substring(0, $at)
  $d = $x.Substring($at + 1)
  if ($d -match '(^|\.)(example\.(com|org|net)|example|test|invalid|localhost|local|domain\.com|email\.com|yourdomain\.com|xxx\.com|abc\.com|test\.com|sample\.com)$') { return $true }
  if ($l -match '^(your|you|name|user|username|email|mail|test|example|sample|foo|bar|xxx|abc|noreply|no-reply)') { return $true }
  return $false
}

function Test-PlaceholderPhone([string]$s) {
  $d = ($s -replace '[^0-9]', '')
  if ($d.Length -gt 11) { $d = $d.Substring($d.Length - 11) }
  if ($d.Length -ne 11) { return $true }
  $b = $d.Substring(3)
  if ($b -match '^(\d)\1{7}$') { return $true }
  if ($b -eq '00000000' -or $b -eq '12345678' -or $b -eq '87654321' -or $b -eq '88888888' -or $b -eq '00138000' -or $b -eq '11111111') { return $true }
  return $false
}

function Test-IdCard18([string]$id) {
  if ($id.Length -ne 18) { return $false }
  $w = @(7, 9, 10, 5, 8, 4, 2, 1, 6, 3, 7, 9, 10, 5, 8, 4, 2)
  $sum = 0
  for ($i = 0; $i -lt 17; $i++) {
    $c = $id.Substring($i, 1)
    if ($c -notmatch '^[0-9]$') { return $false }
    $sum += ([int]$c) * $w[$i]
  }
  $map = '10X98765432'
  return ($id.Substring(17, 1).ToUpperInvariant() -eq $map.Substring($sum % 11, 1))
}

function Test-PlaceholderPath([string]$seg) {
  if ($null -eq $seg) { return $false }
  $s = $seg.Trim().ToLowerInvariant()
  if ($s -eq '') { return $false }
  return ($s -match '^(x{3,}|<.*>|%.*%|your|example|sample|placeholder|test|gone$|user$|username$|user1$|default|public|all users$|defaultuser0$|你的|用户名|占位)')
}

# ---------------------------------------------------------------- 文本模式
$patterns = @(
  # API key / token（sk-、ghp_、AKIA、Bearer、Google/Slack、PEM 私钥）
  @{ Key = 'api'; Kind = 'api-key'; Rx = '(?<![A-Za-z0-9_-])sk-(?:proj-|ant-|svcacct-|admin-)?[A-Za-z0-9_-]{20,}' },
  @{ Key = 'api'; Kind = 'api-key'; Rx = '(?<![A-Za-z0-9_])(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})' },
  @{ Key = 'api'; Kind = 'api-key'; Rx = '(?<![A-Za-z0-9])(?:AKIA|ASIA)[0-9A-Z]{16}(?![0-9A-Z])' },
  @{ Key = 'api'; Kind = 'api-key'; Rx = '(?<![A-Za-z0-9])Bearer[ \t]+[A-Za-z0-9._~+/\-]{20,}={0,2}' },
  @{ Key = 'api'; Kind = 'api-key'; Rx = 'AIza[0-9A-Za-z_\-]{30,}' },
  @{ Key = 'api'; Kind = 'api-key'; Rx = 'xox[baprs]\-[0-9A-Za-z\-]{10,}' },
  @{ Key = 'api'; Kind = 'api-key'; Rx = '-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----' },

  # password / 密码 赋值（带引号的字面量）
  @{ Key = 'assign'; Kind = 'secret-assign'; Rx = '(?i)(?<![A-Za-z0-9_])(?:password|passwd|pwd|passphrase|secret|api[_-]?key|apikey|access[_-]?token|auth[_-]?token|secret[_-]?key|token|密码|口令)\s*["'']?\s*(?:=|:|：)\s*["'']([^"''\r\n]{4,})["'']' },

  # password / 密码 赋值（不带引号的 ASCII 字面量）
  @{ Key = 'assign'; Kind = 'secret-assign'; Rx = '(?i)(?<![A-Za-z0-9_])(?:password|passwd|pwd|passphrase|密码|口令)\s*(?:=|:|：)\s*([A-Za-z0-9!@#$%^&*_\-+=./]{4,})(?![A-Za-z0-9_$.(])' },

  # 邮箱
  @{ Key = 'email'; Kind = 'email'; Rx = '(?<![A-Za-z0-9._%+\-])[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}' },

  # 中国大陆手机号
  @{ Key = 'phone'; Kind = 'phone'; Rx = '(?<![0-9])(?:\+?86[ \-]?)?1[3-9][0-9]{9}(?![0-9])' },

  # 身份证号（18 位，校验码验证）
  @{ Key = 'id18'; Kind = 'id-card'; Rx = '(?<![0-9A-Za-z])[1-9][0-9]{5}(?:19|20)[0-9]{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12][0-9]|3[01])[0-9]{3}[0-9Xx](?![0-9A-Za-z])' },

  # 身份证号（15 位旧号）
  @{ Key = 'id15'; Kind = 'id-card'; Rx = '(?<![0-9A-Za-z])[1-9][0-9]{5}[0-9]{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12][0-9]|3[01])[0-9]{3}(?![0-9A-Za-z])' },

  # 个人绝对路径：C:\Users\<name>、Documents and Settings\<name>
  @{ Key = 'path-user'; Kind = 'personal-path'; Rx = '(?i)(?<![A-Za-z0-9])[A-Z]:[\\/]+(?:Users|Documents and Settings)[\\/]+([^\\/\s"''<>|，。；;]+)' },

  # 个人绝对路径：任意盘符的 Desktop 目录
  @{ Key = 'path-desktop'; Kind = 'personal-path'; Rx = '(?i)(?<![A-Za-z0-9])[A-Z]:[\\/]+Desktop(?:[\\/]+[^\s"''<>|，。；;]*)?' }
)

# ---------------------------------------------------------------- 文本文件范围
$utf8 = New-Object System.Text.UTF8Encoding($false)
$textExt = @('.cs', '.md', '.txt', '.ps1', '.cmd', '.bat', '.js', '.json', '.jsonl', '.ini', '.xml', '.config', '.html', '.htm', '.css', '.yml', '.yaml')
$script:ScanFiles = New-Object System.Collections.Generic.List[object]
$script:ScanSeen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)

function Add-ScanFile([System.IO.FileInfo]$fi) {
  if ($script:ScanSeen.Add($fi.FullName)) { $script:ScanFiles.Add($fi) }
}
function Add-TextScope([string]$relDir) {
  $dir = Join-Path $ProjectRoot $relDir
  if (-not (Test-Path -LiteralPath $dir)) { return }
  Get-ChildItem -LiteralPath $dir -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object {
    if ($textExt -contains $_.Extension.ToLowerInvariant()) { Add-ScanFile $_ }
  }
}

Write-Output ('PCS SENSITIVE SCAN ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
Write-Output ('root=' + $ProjectRoot)

try {
  foreach ($d in @('src', 'docs', 'distfiles', 'tools', 'tests', 'dist', 'build\bin')) { Add-TextScope $d }
  Get-ChildItem -LiteralPath $ProjectRoot -File -Force -ErrorAction SilentlyContinue | ForEach-Object {
    if ($textExt -contains $_.Extension.ToLowerInvariant()) { Add-ScanFile $_ }
  }

  foreach ($fi in $script:ScanFiles) {
    $text = $null
    try { $text = [IO.File]::ReadAllText($fi.FullName, [Text.Encoding]::UTF8) } catch { continue }
    if ($text.IndexOf([char]0) -ge 0) { continue }
    $rel = Get-RelPath $fi.FullName
    $lines = [regex]::Split($text, '\r\n|\n|\r')
    for ($li = 0; $li -lt $lines.Length; $li++) {
      $line = $lines[$li]
      if ($line.Length -eq 0) { continue }
      foreach ($p in $patterns) {
        $ms = [regex]::Matches($line, $p.Rx)
        if ($ms.Count -eq 0) { continue }
        foreach ($m in $ms) {
          $skip = $false
          $summary = ''
          if ($p.Key -eq 'api') {
            if (Test-PlaceholderText $m.Value) { $skip = $true }
            else { $summary = '疑似 API key/令牌（已脱敏）：' + (Mask-Head $m.Value) }
          }
          elseif ($p.Key -eq 'assign') {
            $val = $m.Groups[1].Value
            if (Test-PlaceholderText $val) { $skip = $true }
            elseif ($val -match '[\$\(\)\[\]\{\}\+\?\*]') { $skip = $true }
            else { $summary = '疑似硬编码密码/密钥赋值（已脱敏）：' + (Mask-Head $val) }
          }
          elseif ($p.Key -eq 'email') {
            if (Test-PlaceholderEmail $m.Value) { $skip = $true }
            else { $summary = '疑似邮箱：' + (Mask-Email $m.Value) }
          }
          elseif ($p.Key -eq 'phone') {
            if (Test-PlaceholderPhone $m.Value) { $skip = $true }
            else { $summary = '疑似手机号：' + (Mask-Phone $m.Value) }
          }
          elseif ($p.Key -eq 'id18') {
            if (-not (Test-IdCard18 $m.Value)) { $skip = $true }
            else { $summary = '疑似身份证号：' + (Mask-Id $m.Value) }
          }
          elseif ($p.Key -eq 'id15') {
            $summary = '疑似 15 位身份证号：' + (Mask-Id $m.Value)
          }
          elseif ($p.Key -eq 'path-user') {
            if (Test-PlaceholderPath $m.Groups[1].Value) { $skip = $true }
            else { $summary = '个人绝对路径（含用户名）：' + $m.Value }
          }
          elseif ($p.Key -eq 'path-desktop') {
            $rest = ($m.Value -replace '^[A-Za-z]:[\\/]+Desktop[\\/]*', '')
            $seg = @($rest -split '[\\/]')[0]
            if ($seg -and (Test-PlaceholderPath $seg)) { $skip = $true }
            else { $summary = '个人绝对路径（桌面）：' + $m.Value }
          }
          if (-not $skip) { Add-Finding $p.Kind $rel ($li + 1) $summary }
        }
      }
    }
    $script:ScannedFiles++
  }

  # -------------------------------------------- 交付目录（build\bin / dist / zip）数据残留
  $deliveryDirs = @('build\bin', 'build\dist-selftest', 'dist')
  $badDirRx = '^(个人配置|运行记录|quizdom|quizcalib.*|browser-profile.*)$'
  $badFileRx = '(?i)(\.(log|jsonl|trace|ini)$)|^(sync-trace\.txt|browser-session\.ini)$'
  $debugExeRx = '^(?i:probe\d*|jsdump\d*|visual-harness|VisualHarness)\.exe$'

  foreach ($d in $deliveryDirs) {
    $full = Join-Path $ProjectRoot $d
    if (-not (Test-Path -LiteralPath $full)) { continue }
    $items = @(Get-ChildItem -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue)
    $flaggedDirs = New-Object System.Collections.Generic.List[string]
    foreach ($it in @($items | Where-Object { $_.PSIsContainer })) {
      $rel = Get-RelPath $it.FullName
      $covered = $false
      foreach ($fd in $flaggedDirs) { if ($rel.StartsWith($fd + '\', [StringComparison]::OrdinalIgnoreCase)) { $covered = $true; break } }
      if ($covered) { continue }
      if ($it.Name -match $badDirRx) {
        Add-Finding 'build-data' $rel 0 ('交付目录不应带运行数据目录：' + $it.Name)
        $flaggedDirs.Add($rel)
      }
      elseif ($rel -ieq 'build\bin\data') {
        Add-Finding 'build-data' $rel 0 '交付目录不应带历史运行数据目录 data（含浏览器资料/启动日志）'
        $flaggedDirs.Add($rel)
      }
    }
    foreach ($it in @($items | Where-Object { -not $_.PSIsContainer })) {
      $rel = Get-RelPath $it.FullName
      $covered = $false
      foreach ($fd in $flaggedDirs) { if ($rel.StartsWith($fd + '\', [StringComparison]::OrdinalIgnoreCase)) { $covered = $true; break } }
      if ($covered) { continue }
      if ($it.Name -match $badFileRx) { Add-Finding 'build-data' $rel 0 ('交付目录不应带运行日志/配置：' + $it.Name) }
      elseif ($it.Name -match $debugExeRx) { Add-Finding 'build-debug' $rel 0 ('交付目录不应带调试残留：' + $it.Name) }
    }
  }

  try { Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop } catch { }
  $zipDir = Join-Path $ProjectRoot 'dist'
  if (Test-Path -LiteralPath $zipDir) {
    $zips = @(Get-ChildItem -LiteralPath $zipDir -Filter '*.zip' -File -ErrorAction SilentlyContinue)
    foreach ($zf in $zips) {
      try {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($zf.FullName)
        try {
          foreach ($e in $zip.Entries) {
            $ename = $e.FullName.Replace('\', '/')
            $zrel = (Get-RelPath $zf.FullName) + '!' + $ename
            foreach ($sg in @($ename -split '/')) {
              if ($sg -match $badDirRx) { Add-Finding 'build-data' $zrel 0 ('zip 内含运行数据目录：' + $sg); break }
            }
            if ($ename -match $badFileRx) { Add-Finding 'build-data' $zrel 0 'zip 内含运行日志/配置' }
          }
        } finally { $zip.Dispose() }
      } catch {
        Add-Finding 'scan-error' (Get-RelPath $zf.FullName) 0 ('zip 读取失败：' + $_.Exception.Message)
      }
    }
  }

  Write-Output ('SENSITIVE SCOPE text-files=' + $script:ScannedFiles + ' content=src,docs,distfiles,tools,tests,dist,build\bin,root delivery=build\bin,build\dist-selftest,dist,dist\*.zip')
  $ordered = @($script:Findings | Sort-Object Rel, Line, Kind)
  foreach ($f in $ordered) {
    $loc = $f.Rel
    if ($f.Line -gt 0) { $loc = $loc + ':' + $f.Line }
    Write-Output ('SENSITIVE ISSUE [' + $f.Kind + '] ' + $loc + ' ' + $f.Summary)
  }
  if ($script:Findings.Count -gt 0) {
    Write-Output ('SENSITIVE SUMMARY files=' + $script:ScannedFiles + ' issues=' + $script:Findings.Count + ' result=FAIL')
    Write-Output ('RESULT FAIL count=' + $script:Findings.Count)
    exit 1
  }
  Write-Output ('SENSITIVE SUMMARY files=' + $script:ScannedFiles + ' issues=0 result=PASS')
  Write-Output 'RESULT PASS'
  exit 0
}
catch {
  Write-Output ('SENSITIVE ERROR ' + $_.Exception.Message)
  Write-Output 'RESULT FAIL error=1'
  exit 2
}
