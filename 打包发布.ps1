# 打包发布.ps1 —— 产出可直接发给别人的 zip：
#   发布\星露谷存档转换器-日期.zip
# 内容：exe + 配置 + WebView2 运行库 + 「先运行我-解除锁定.bat」+ 使用说明
#
# 背景：exe 经过网络传输会带上 Mark-of-the-Web 标记，收件人第一次双击会弹
# SmartScreen 蓝屏警告。程序没法在启动前给自己解锁（拦截发生在进程启动之前），
# 所以随包附带一个 bat：先跑一次 Unblock-File 去掉标记，之后双击 exe 不再弹。
param(
    [switch]$SkipBuild      # 跳过编译（只重新打包）
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$publish = Join-Path $root '发布'
$stage = Join-Path $publish '星露谷存档转换器'

if (-not $SkipBuild) {
    & (Join-Path $root 'build.ps1') -KillRunning -NoRun
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

$exe = Join-Path $root '星露谷存档转换器.exe'
if (-not (Test-Path $exe)) { Write-Host '找不到 exe，先编译' -ForegroundColor Red; exit 1 }

# ---------- 生成解锁 bat（内容纯 ASCII：cmd 对非 GBK 编码的中文字符串会读错） ----------
$bat = @'
@echo off
rem First run: remove the Windows "downloaded from internet" mark on the exe,
rem so SmartScreen will not show the blue warning when launching the exe.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -Filter '*.exe' | Unblock-File"
for %%f in (*.exe) do start "" "%%f"
'@
# ---------- 使用说明 ----------
$readme = @"
星露谷存档转换器 —— 使用步骤

1. 把整个文件夹解压到任意位置（桌面就行）。

2. 双击「先运行我-解除锁定.bat」
   - 会弹一次"打开文件 - 安全警告"，点「运行」
   - 黑窗口一闪而过是正常的：它去掉了 Windows 给下载文件打的网络标记
   - 之后启动 exe 就不会再弹蓝色的 SmartScreen 警告了

3. 双击 星露谷存档转换器.exe 启动
   - 会弹一次 UAC（用户账户控制），点「是」——程序需要管理员权限
     才能写游戏目录（启停 mod、转换存档）

注意：管理员模式下 Windows 禁止把文件拖进程序窗口，
导入 zip 请用界面里的按钮。

卸载：直接删文件夹即可（绿色软件，无注册表无残留）。
"@

# ---------- 收拢文件 ----------
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Remove-Item (Join-Path $stage '*') -Force -ErrorAction SilentlyContinue

Copy-Item $exe $stage -Force
foreach ($f in @((Join-Path $root '星露谷存档转换器.exe.config'), (Join-Path $root 'src\app.config'))) {
    if (Test-Path $f) { Copy-Item $f (Join-Path $stage '星露谷存档转换器.exe.config') -Force; break }
}
foreach ($dll in @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')) {
    $p = Join-Path $root ('lib\' + $dll)
    if (Test-Path $p) { Copy-Item $p $stage -Force }
    else { Write-Host ('缺运行库：' + $p) -ForegroundColor Red; exit 1 }
}

$batPath = Join-Path $stage '先运行我-解除锁定.bat'
[System.IO.File]::WriteAllText($batPath, $bat, [System.Text.Encoding]::ASCII)
$readmePath = Join-Path $stage '使用说明.txt'
[System.IO.File]::WriteAllText($readmePath, $readme, (New-Object System.Text.UTF8Encoding($true)))

# ---------- 压缩 ----------
$zip = Join-Path $publish ('星露谷存档转换器-' + (Get-Date -Format 'yyyyMMdd') + '.zip')
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force

$size = '{0:N0} KB' -f ((Get-Item $zip).Length / 1KB)
Write-Host ('打包完成：' + $zip + '  (' + $size + ')') -ForegroundColor Green
Write-Host '发给别人的使用顺序：解压 -> 双击解锁 bat -> 双击 exe。' -ForegroundColor DarkGray
