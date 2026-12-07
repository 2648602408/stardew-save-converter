# build.ps1 —— 编译星露谷存档转换器
# 由 build.bat（纯 ASCII 包装）和 dev-watch.ps1 调用。
#  - 固定输出到 星露谷存档转换器.exe
#  - 编译前把旧 exe 备份为 星露谷存档转换器.exe.bak-yyyyMMdd-HHmmss，只保留最近 3 份
#  - 生成 BuildInfo.cs（编译时间 + 源码哈希），显示在界面标题栏
#  - 失败时保留旧 exe，不覆盖
param(
    [switch]$NoRun,        # 编译后不启动程序
    [switch]$KillRunning   # 覆盖前结束正在运行的程序（dev-watch 用）
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $root '星露谷存档转换器.exe'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) {
    Write-Host '找不到 csc.exe（需要 .NET Framework 4.x）' -ForegroundColor Red
    exit 1
}

$srcDir = Join-Path $root 'src'
$libDir = Join-Path $root 'lib'
$sources = @(
    (Join-Path $srcDir 'StardewSaveTransfer.cs'),
    (Join-Path $srcDir 'Mods.cs'),
    (Join-Path $srcDir 'Ai.cs'),
    (Join-Path $srcDir 'Browser.cs'),
    (Join-Path $srcDir 'Pages.cs'),
    (Join-Path $srcDir 'Logo.cs'),
    (Join-Path $srcDir 'Splash.cs')
)
foreach ($s in $sources) {
    if (-not (Test-Path $s)) {
        Write-Host "找不到源码：$s" -ForegroundColor Red
        exit 1
    }
}

# WebView2 托管 DLL：内嵌浏览器用。缺了就不编译 Browser.cs 里的窗口会失败
$wvCore = Join-Path $libDir 'Microsoft.Web.WebView2.Core.dll'
$wvForms = Join-Path $libDir 'Microsoft.Web.WebView2.WinForms.dll'
if (-not (Test-Path $wvCore) -or -not (Test-Path $wvForms)) {
    Write-Host '缺少 WebView2 DLL（Microsoft.Web.WebView2.Core.dll / .WinForms.dll）' -ForegroundColor Red
    Write-Host '内嵌浏览器需要这三个文件与 exe 放在同一目录：' -ForegroundColor Yellow
    Write-Host '  Microsoft.Web.WebView2.Core.dll' -ForegroundColor Yellow
    Write-Host '  Microsoft.Web.WebView2.WinForms.dll' -ForegroundColor Yellow
    Write-Host '  WebView2Loader.dll' -ForegroundColor Yellow
    exit 1
}
$icon = Join-Path $srcDir 'app.ico'
if (-not (Test-Path $icon)) {
    Write-Host "找不到图标：$icon" -ForegroundColor Red
    exit 1
}

# 目标 exe：固定文件名；万一不存在，退回目录里最新的 exe
if (-not (Test-Path $exePath)) {
    $fallback = Get-ChildItem -Path $root -Filter '*.exe' -File |
        Where-Object { $_.Name -notlike '*.bak*' } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if (-not $fallback) {
        Write-Host '目录里没有 exe，无法确定输出文件名' -ForegroundColor Red
        exit 1
    }
    $exePath = $fallback.FullName
}

# 编译前备份旧 exe（时间戳，保留最近 3 份）
if (Test-Path $exePath) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $bak = $exePath + '.bak-' + $stamp
    Copy-Item -Path $exePath -Destination $bak -Force
    Get-ChildItem -Path $root -Filter '*.exe.bak-*' -File |
        Sort-Object LastWriteTime -Descending |
        Select-Object -Skip 3 |
        Remove-Item -Force -ErrorAction SilentlyContinue
    Write-Host ("备份：{0}" -f (Split-Path -Leaf $bak)) -ForegroundColor DarkGray
}

if ($KillRunning) {
    Get-Process -Name '星露谷存档转换器' -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 200
}

$buildDir = Join-Path $root '_build'
New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
$outExe = Join-Path $buildDir 'app.exe'

# 生成 BuildInfo.cs：编译时间 + 三个源码的 SHA256 前 8 位
$now = Get-Date
$hashBuilder = New-Object System.Text.StringBuilder
foreach ($s in $sources) {
    $h = (Get-FileHash -Path $s -Algorithm SHA256).Hash.Substring(0, 8)
    [void]$hashBuilder.Append($h)
}
$all = [System.Text.Encoding]::UTF8.GetBytes($hashBuilder.ToString())
$sha = [System.Security.Cryptography.SHA256]::Create()
$fullHash = ([System.BitConverter]::ToString($sha.ComputeHash($all))).Replace('-', '').Substring(0, 8)
$sha.Dispose()
$infoPath = Join-Path $buildDir 'BuildInfo.cs'
$info = @"
namespace StardewSaveTransfer
{
    static class BuildInfo
    {
        public const string Time = "$($now.ToString('yyyy-MM-dd HH:mm:ss'))";
        public const string Short = "$($now.ToString('MM-dd HH:mm'))";
        public const string Hash = "$fullHash";
    }
}
"@
[System.IO.File]::WriteAllText($infoPath, $info, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ("[{0}] 编译 {1} ..." -f (Get-Date -Format 'HH:mm:ss'), $fullHash) -ForegroundColor Yellow

$manifest = Join-Path $srcDir 'app.manifest'
$cscArgs = @(
    '/nologo', '/target:winexe', '/optimize+',
    "/out:$outExe",
    "/win32icon:$icon",
    # 同时作为托管资源嵌入，运行时按目标尺寸取最近的清晰帧（new Icon(exe,w,h) 不支持 PE）
    "/resource:$icon,app.ico",
    '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    '/r:System.Xml.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    '/r:System.Security.dll', '/r:System.Web.Extensions.dll',
    "/r:$wvCore", "/r:$wvForms"
) + $(if (Test-Path $manifest) { @("/win32manifest:$manifest") } else { @() }) + $sources + @($infoPath)

$output = & $csc $cscArgs 2>&1
$code = $LASTEXITCODE
if ($code -ne 0) {
    Write-Host '============================================' -ForegroundColor Red
    Write-Host ' Build FAILED - the old exe was not touched.' -ForegroundColor Red
    Write-Host '============================================' -ForegroundColor Red
    $output | ForEach-Object { Write-Host ("  " + $_) -ForegroundColor Red }
    Remove-Item $buildDir -Recurse -Force -ErrorAction SilentlyContinue
    exit 1
}

try {
    Copy-Item -Path $outExe -Destination $exePath -Force
    # 高 DPI 配置必须跟 exe 同名同目录，否则 WinForms 不启用缩放
    $cfg = Join-Path $srcDir 'app.config'
    if (Test-Path $cfg) {
        Copy-Item -Path $cfg -Destination ($exePath + '.config') -Force
    }
    # WebView2 运行库必须和 exe 放在同一目录：托管的那两个还能靠探测路径找，
    # 但原生 WebView2Loader.dll 只能按 exe 目录加载，缺了就一启动就崩在 BrowserPage。
    # 这里每次编译顺手补齐，避免根目录的 exe 变成"打不开"。
    foreach ($dllName in @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')) {
        $srcDll = Join-Path $libDir $dllName
        $dstDll = Join-Path $root $dllName
        if (-not (Test-Path $srcDll)) { continue }
        $needCopy = $true
        if (Test-Path $dstDll) {
            try { $needCopy = (Get-FileHash $srcDll -Algorithm SHA256).Hash -ne (Get-FileHash $dstDll -Algorithm SHA256).Hash }
            catch { $needCopy = $true }
        }
        if ($needCopy) {
            Copy-Item -Path $srcDll -Destination $dstDll -Force
            Write-Host ('补齐运行库：' + $dllName) -ForegroundColor DarkGray
        }
    }
} catch {
    Write-Host '============================================' -ForegroundColor Red
    Write-Host ' 编译成功，但替换 exe 失败（程序还在运行，或被占用）' -ForegroundColor Red
    Write-Host '============================================' -ForegroundColor Red
    Write-Host ('  原因：' + $_.Exception.Message) -ForegroundColor DarkGray
    # 保留产物：否则白编译一次，用户还得再来一遍
    Write-Host ('  新 exe 已保留：' + $outExe) -ForegroundColor Yellow
    # 一并保留配置文件，避免手动覆盖时漏掉导致高 DPI 失效
    $cfg = Join-Path $srcDir 'app.config'
    if (Test-Path $cfg) {
        Copy-Item -Path $cfg -Destination ($outExe + '.config') -Force
        Write-Host ('  配置文件：' + $outExe + '.config（覆盖 exe 时一起复制成 星露谷存档转换器.exe.config）') -ForegroundColor Yellow
    }
    Write-Host '  关闭程序后把这个文件复制并覆盖到：' -ForegroundColor Yellow
    Write-Host ('    ' + $exePath) -ForegroundColor Yellow
    Write-Host '  不用重新编译。' -ForegroundColor Yellow
    exit 1
}
Remove-Item $buildDir -Recurse -Force -ErrorAction SilentlyContinue

$size = (Get-Item $exePath).Length
Write-Host ("Build OK  {0} B  构建 {1}  {2}" -f $size, $now.ToString('MM-dd HH:mm'), $fullHash) -ForegroundColor Green

if (-not $NoRun) {
    Start-Process -FilePath $exePath
}
exit 0
