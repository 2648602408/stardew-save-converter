# dev-watch.ps1 —— 源码变更自动编译并重启（开发用）
#
# 用法：
#   dev.bat            进入监视模式：改完任意 .cs 保存后自动编译、替换 exe、重启程序
#   dev.bat -Once      只编译一次，不监视
#   dev.bat -NoRun     监视模式但不自动启动程序
#
# 编译细节（备份策略 / BuildInfo / 固定 exe 名）统一由 build.ps1 负责。

param([switch]$Once, [switch]$NoRun)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$buildScript = Join-Path $root 'build.ps1'
if (-not (Test-Path $buildScript)) {
    Write-Host "找不到 build.ps1：$buildScript" -ForegroundColor Red
    exit 1
}
$exePath = Join-Path $root '星露谷存档转换器.exe'

$sources = @(
    (Join-Path $root 'StardewSaveTransfer.cs'),
    (Join-Path $root 'Mods.cs'),
    (Join-Path $root 'Ai.cs'),
    (Join-Path $root 'Browser.cs'),
    (Join-Path $root 'Pages.cs')
)
foreach ($s in $sources) {
    if (-not (Test-Path $s)) {
        Write-Host "找不到源码：$s" -ForegroundColor Red
        exit 1
    }
}

function Invoke-Build {
    Write-Host ''
    Write-Host ("[{0}] 开始编译…" -f (Get-Date -Format 'HH:mm:ss')) -ForegroundColor Yellow
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $buildScript -NoRun -KillRunning
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        Write-Host '编译失败，旧 exe 未改动' -ForegroundColor Red
        return $false
    }
    if (-not (Test-Path $exePath)) {
        Write-Host '编译成功但找不到 exe' -ForegroundColor Red
        return $false
    }
    $size = (Get-Item $exePath).Length
    Write-Host ("[{0}] 编译成功：{1} 字节" -f (Get-Date -Format 'HH:mm:ss'), $size) -ForegroundColor Green
    if (-not $NoRun) {
        Start-Process -FilePath $exePath
        Write-Host '已启动程序' -ForegroundColor Green
    }
    return $true
}

if ($Once) {
    if (Invoke-Build) { exit 0 } else { exit 1 }
}

# ---- 监视模式 ----
$last = @{}
foreach ($s in $sources) {
    $last[$s] = (Get-Item $s).LastWriteTimeUtc.Ticks
}
Write-Host '监视中：修改并保存任意 .cs 就会自动重编译（Ctrl+C 退出）' -ForegroundColor Cyan

while ($true) {
    Start-Sleep -Milliseconds 600
    $changed = $null
    foreach ($s in $sources) {
        $t = (Get-Item $s).LastWriteTimeUtc.Ticks
        if ($t -ne $last[$s]) {
            $last[$s] = $t
            $changed = $s
            break
        }
    }
    if ($changed) {
        # 编辑器保存时可能连续写多次，稍等再编译
        Start-Sleep -Milliseconds 350
        foreach ($s in $sources) { $last[$s] = (Get-Item $s).LastWriteTimeUtc.Ticks }
        [void](Invoke-Build)
    }
}
