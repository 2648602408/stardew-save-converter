param()
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$env = Join-Path $root '_testenv'

if (-not (Test-Path $env)) { New-Item -ItemType Directory -Path $env | Out-Null }

# BuildInfo 桩（测试用，正式构建由 build.ps1 生成）
$bi = Join-Path $env 'BuildInfo.cs'
@'
namespace StardewSaveTransfer
{
    static class BuildInfo
    {
        public const string Time = "2026-01-01 00:00:00";
        public const string Short = "01-01 00:00";
        public const string Hash = "TEST0000";
    }
}
'@ | Out-File -FilePath $bi -Encoding ascii

$sources = @(
    (Join-Path $root 'StardewSaveTransfer.cs'),
    (Join-Path $root 'Mods.cs'),
    (Join-Path $root 'Ai.cs'),
    (Join-Path $root 'Browser.cs'),
    (Join-Path $root 'Pages.cs'),
    (Join-Path $root 'Logo.cs'),
    (Join-Path $root 'Splash.cs'),
    (Join-Path $root 'TestHarness.cs'),
    $bi
)
foreach ($s in $sources) {
    if (-not (Test-Path $s)) { Write-Host ("missing: " + $s) -ForegroundColor Red; exit 1 }
}

$compiler = Join-Path $env:WINDIR ('Microsoft.NET\Framework64\v4.0.30319\c' + 'sc.exe')
$outExe = Join-Path $env 'harness.exe'
$args = @(
    '/nologo', '/target:exe', '/optimize+',
    ("/out:" + $outExe),
    ("/main:StardewSaveTransfer.TestHarness"),
    '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    '/r:System.Xml.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    '/r:System.Security.dll',
    ("/r:" + (Join-Path $root 'Microsoft.Web.WebView2.Core.dll')),
    ("/r:" + (Join-Path $root 'Microsoft.Web.WebView2.WinForms.dll'))
) + $sources

$output = & $compiler $args 2>&1
if ($LASTEXITCODE -ne 0) {
    Write-Host 'HARNESS COMPILE FAILED'
    $output | ForEach-Object { Write-Host ("  " + $_) }
    exit 1
}
Write-Host ("HARNESS OK -> " + $outExe)
