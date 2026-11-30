# Rebuilds assets\logo.ico and assets\logo.png from tools\MakeLogo.cs.
# Run:  powershell -ExecutionPolicy Bypass -File tools\make-logo.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$exe = Join-Path $env:TEMP "WinTabMakeLogo.exe"
& $csc /nologo /out:$exe /r:System.Drawing.dll "$PSScriptRoot\MakeLogo.cs"
if ($LASTEXITCODE -ne 0) { throw "Couldn't build the logo tool" }
& $exe "$root\assets"
Remove-Item $exe
