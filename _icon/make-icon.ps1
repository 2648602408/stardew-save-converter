$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

$out = Join-Path $here 'icongen.exe'
$args = @(
    '/nologo', '/target:exe', '/optimize+',
    ("/out:" + $out),
    '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    (Join-Path $here 'IconGen.cs'),
    (Join-Path $root 'Logo.cs')
)
$o = & $csc $args 2>&1
if ($LASTEXITCODE -ne 0) { $o | ForEach-Object { Write-Host $_ }; exit 1 }

& $out $here (Join-Path $root 'app.ico')
