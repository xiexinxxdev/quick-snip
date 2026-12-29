param([switch]$SkipTest, [string]$Version = "")

# 发布打包：干净目录 + zip + SHA-256。
# 发布包只放运行时真正需要的文件：QuickSnip.exe、使用说明.md、LICENSE。
# 数据文件、日志、screenshots、tools 和源码都不会进包。
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$build = Join-Path $root "build.ps1"
$exe = Join-Path $root "QuickSnip.exe"

if ($Version -eq "") {
    $program = [IO.File]::ReadAllText((Join-Path $root "src\Program.cs"))
    $m = [regex]::Match($program, 'Version\s*=\s*"([^"]+)"')
    if (-not $m.Success) { throw "无法从 src\Program.cs 读取版本号，请用 -Version 指定" }
    $Version = $m.Groups[1].Value
}

if ($SkipTest) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File $build
} else {
    & powershell -NoProfile -ExecutionPolicy Bypass -File $build -Test
}
if ($LASTEXITCODE -ne 0) { throw "构建或回归测试失败，已中止发布" }

$distRoot = Join-Path $root "dist"
$name = "QuickSnip-v$Version-win-x64"
$outDir = Join-Path $distRoot $name
$zip = Join-Path $distRoot ($name + ".zip")
if (Test-Path $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }
if (Test-Path $zip) { Remove-Item -LiteralPath $zip -Force }
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

Copy-Item -LiteralPath $exe -Destination (Join-Path $outDir "QuickSnip.exe") -Force
foreach ($f in @("使用说明.md", "LICENSE")) {
    $src = Join-Path $root $f
    if (-not (Test-Path -LiteralPath $src)) { throw "发布缺少文件：$f" }
    Copy-Item -LiteralPath $src -Destination (Join-Path $outDir $f) -Force
}

Compress-Archive -Path (Join-Path $outDir "*") -DestinationPath $zip -CompressionLevel Optimal -Force

$exeHash = (Get-FileHash -LiteralPath (Join-Path $outDir "QuickSnip.exe") -Algorithm SHA256).Hash
$zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
$lines = @(
    $name + ".zip  " + $zipHash,
    "QuickSnip.exe  " + $exeHash
)
$sumFile = Join-Path $distRoot "SHA256SUMS.txt"
[IO.File]::WriteAllLines($sumFile, $lines, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ""
Write-Host ("发布包目录：" + $outDir)
Write-Host ("发布 zip：" + $zip + "  (" + [math]::Round((Get-Item $zip).Length / 1KB) + " KB)")
Write-Host ("SHA-256 列表：" + $sumFile)
Write-Host ("QuickSnip.exe  SHA-256: " + $exeHash)
Write-Host ("zip            SHA-256: " + $zipHash)