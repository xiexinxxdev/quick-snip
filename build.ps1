param([switch]$IconOnly, [switch]$Test, [switch]$Perf, [switch]$Ui, [switch]$UpdateVisual, [string]$VisualOut = "")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out  = Join-Path $root "QuickSnip.exe"
$ico  = Join-Path $root "app.ico"

if (-not (Test-Path $ico)) {
    & $csc /nologo /target:exe /out:"$root\tools\MakeIcon.exe" "$root\tools\MakeIcon.cs" /r:System.Drawing.dll
    & "$root\tools\MakeIcon.exe" "$ico"
}

if ($IconOnly) { exit 0 }

$srcs = Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName }

# 徽章/特殊成就位图必须内嵌（BadgeData 用 GetManifestResourceStream 读，缺失会回退矢量画法）
$res = @()
foreach ($r in @("badges.png", "specials.png", "app.ico")) {
    $p = (Resolve-Path (Join-Path $root $r)).Path
    $res += ("/resource:" + $p + "," + $r)
}

$manifest = Join-Path $root "src\app.manifest"
$cargs = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/unsafe',('/win32icon:' + $ico),('/win32manifest:' + $manifest),('/out:' + $out),'/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll') + $res + $srcs
& $csc @cargs
if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FAILED" -ForegroundColor Red; exit 1 }
Write-Host ("BUILD OK -> " + $out + "  (" + [math]::Round((Get-Item $out).Length/1KB) + " KB)") -ForegroundColor Green
if ($Test) {
    $reg = Join-Path $root "tools\regression\run-regression.ps1"
    $regArgs = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $reg, "-Exe", $out)
    if ($Perf) { $regArgs += "-IncludePerf" }
    if ($Ui) { $regArgs += "-IncludeUi" }
    if ($UpdateVisual) { $regArgs += "-UpdateVisual" }
    if ($VisualOut -ne "") { $regArgs += @("-VisualOut", $VisualOut) }
    & powershell @regArgs
    if ($LASTEXITCODE -ne 0) { Write-Host "REGRESSION FAILED" -ForegroundColor Red; exit 1 }
}
