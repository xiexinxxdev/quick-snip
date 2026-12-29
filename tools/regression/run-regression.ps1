param(
    [string]$Exe = "",
    [switch]$IncludePerf,
    [switch]$IncludeUi,
    [switch]$UpdateVisual,
    [string]$VisualOut = "",
    [switch]$KeepTemp
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Exe) { $Exe = Join-Path $projectRoot "QuickSnip.exe" }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("quicksnip-regression-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tmp | Out-Null

function Invoke-Check([string]$file, [string[]]$runArgs, [string]$dataPath) {
    $oldData = $env:QS_DATA
    $env:QS_DATA = $dataPath
    try {
        $output = & $file @runArgs 2>&1
        $code = $LASTEXITCODE
        foreach ($line in $output) { Write-Host ([string]$line) }
        return $code
    } finally {
        $env:QS_DATA = $oldData
    }
}

$failed = 0
try {
    $copy = Join-Path $tmp "QuickSnip.exe"
    Copy-Item -LiteralPath $Exe -Destination $copy -Force
    $checks = @("RecoveryCheck", "PerfCheck", "BehaviorCheck")
    if ($IncludeUi) { $checks += "UiCheck"; $checks += "VisualCheck" }
    foreach ($name in $checks) {
        $source = Join-Path $PSScriptRoot ($name + ".cs")
        $target = Join-Path $tmp ($name + ".exe")
        & $csc /nologo /target:exe "/out:$target" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$copy" $source
        if ($LASTEXITCODE -ne 0) { throw "compile failed: $name" }
    }

    Write-Host "--- behavior"
    $dir = Join-Path $tmp "behavior"
    New-Item -ItemType Directory -Path $dir | Out-Null
    $data = Join-Path $dir "QuickSnip.data.json"
    $code = Invoke-Check (Join-Path $tmp "BehaviorCheck.exe") @() $data
    if ($code -ne 0) { $failed++ }

    if ($IncludeUi) {
        Write-Host "--- ui"
        $dir = Join-Path $tmp "ui"
        New-Item -ItemType Directory -Path $dir | Out-Null
        $data = Join-Path $dir "QuickSnip.data.json"
        $code = Invoke-Check (Join-Path $tmp "UiCheck.exe") @() $data
        if ($code -ne 0) { $failed++ }

        Write-Host "--- visual"
        $vdir = Join-Path $tmp "visual"
        New-Item -ItemType Directory -Path $vdir | Out-Null
        $vdata = Join-Path $vdir "QuickSnip.data.json"
        $vout = Join-Path $tmp "visual-out"
        if ($VisualOut -ne "") {
            if ([IO.Path]::IsPathRooted($VisualOut)) { $vout = $VisualOut }
            else { $vout = Join-Path (Get-Location).Path $VisualOut }
        }
        $baseline = Join-Path $projectRoot "tools\regression\visual-baseline"
        $up = if ($UpdateVisual) { "1" } else { "0" }
        $code = Invoke-Check (Join-Path $tmp "VisualCheck.exe") @($vout, $baseline, $up) $vdata
        if ($code -ne 0) { $failed++ }
    }

    foreach ($mode in @("recover", "nobackup", "search")) {
        Write-Host ("--- " + $mode)
        $dir = Join-Path $tmp $mode
        New-Item -ItemType Directory -Path $dir | Out-Null
        $data = Join-Path $dir "QuickSnip.data.json"
        $code = Invoke-Check (Join-Path $tmp "RecoveryCheck.exe") @($mode) $data
        if ($code -ne 0) { $failed++ }
    }

    if ($IncludePerf) {
        Write-Host "--- perf"
        $dir = Join-Path $tmp "perf"
        New-Item -ItemType Directory -Path $dir | Out-Null
        $data = Join-Path $dir "QuickSnip.data.json"
        $code = Invoke-Check (Join-Path $tmp "PerfCheck.exe") @($dir) $data
        if ($code -ne 0) { $failed++ }
    }
} finally {
    if ($KeepTemp) { Write-Host ("KEEP " + $tmp) }
    else { try { Remove-Item -LiteralPath $tmp -Recurse -Force } catch { } }
}

if ($failed -gt 0) {
    Write-Host ("REGRESSION FAILED (" + $failed + ")") -ForegroundColor Red
    exit 1
}
Write-Host "REGRESSION OK" -ForegroundColor Green
exit 0
