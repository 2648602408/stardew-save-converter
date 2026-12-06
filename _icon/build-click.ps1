$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $here 'clicktest.exe'
$files = @(
    '/nologo', '/target:exe', '/optimize+',
    ("/out:" + $out),
    '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    (Join-Path $here 'ClickTest.cs')
)
$o = & $csc $files 2>&1
if ($LASTEXITCODE -ne 0) { $o | ForEach-Object { Write-Host $_ }; exit 1 }
Write-Host 'CLICK OK'
