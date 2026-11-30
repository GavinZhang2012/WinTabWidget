# Builds bin\WinTabWidget.exe with the C# compiler that comes with Windows.
# Run:  powershell -ExecutionPolicy Bypass -File build.ps1   (or Ctrl+Shift+B in Cursor)
$ErrorActionPreference = "Stop"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Get-ChildItem "$PSScriptRoot\src\*.cs" | ForEach-Object { $_.FullName }
$out = "$PSScriptRoot\bin\WinTabWidget.exe"

New-Item -ItemType Directory -Force "$PSScriptRoot\bin" | Out-Null
Get-Process WinTabWidget -ErrorAction SilentlyContinue | Stop-Process -Force  # the exe is locked while it runs

# The logo is the exe's icon (/win32icon) and is also packed inside it for the tray and windows (/resource).
# To change it, edit tools\MakeLogo.cs and run tools\make-logo.ps1.
$logo = "$PSScriptRoot\assets\logo.ico"
& $csc /nologo /target:winexe /optimize+ /platform:x64 /utf8output /codepage:65001 `
    /win32icon:$logo "/resource:$logo,WinTabWidget.logo.ico" `
    /out:$out /r:System.Windows.Forms.dll /r:System.Drawing.dll $src
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $out"
