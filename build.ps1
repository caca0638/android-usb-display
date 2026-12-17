<#
.SYNOPSIS
    Compiles AndroidUsbDisplay.exe using Windows built-in C# compiler (zero external SDK required).
    Use -Package to build dist\AndroidUsbDisplay-win-x64.zip with the full directory structure.
#>
[CmdletBinding()]
param(
    [switch]$Package
)

$ErrorActionPreference = "Stop"

$rootDir = Split-Path -Parent $PSCommandPath
$csc     = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir  = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$outExe  = Join-Path $rootDir "AndroidUsbDisplay.exe"

if (-not (Test-Path $csc)) {
    throw "Windows built-in C# compiler not found at $csc"
}

$sources = @(
    (Join-Path $rootDir "src\Program.cs"),
    (Join-Path $rootDir "src\Core\Models.cs"),
    (Join-Path $rootDir "src\Core\AppSettings.cs"),
    (Join-Path $rootDir "src\Core\Strings.cs"),
    (Join-Path $rootDir "src\Core\DisplayMonitor.cs"),
    (Join-Path $rootDir "src\Core\NetworkManager.cs"),
    (Join-Path $rootDir "src\Core\AdbClient.cs"),
    (Join-Path $rootDir "src\Core\ApolloController.cs"),
    (Join-Path $rootDir "src\UI\TrayManager.cs"),
    (Join-Path $rootDir "src\UI\MainWindow.cs")
)

$refs = @(
    "System.dll",
    "System.Core.dll",
    "System.Xml.dll",
    "System.Drawing.dll",
    "System.Windows.Forms.dll",
    "System.ServiceProcess.dll",
    "System.Xaml.dll",
    (Join-Path $wpfDir "PresentationCore.dll"),
    (Join-Path $wpfDir "PresentationFramework.dll"),
    (Join-Path $wpfDir "WindowsBase.dll")
)

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/codepage:65001",
    "/utf8output",
    "/out:$outExe"
)
foreach ($r in $refs) { $argsList += "/reference:$r" }
$argsList += $sources

Write-Host "Building AndroidUsbDisplay.exe..." -ForegroundColor Cyan
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $outExe
Write-Host "[OK] Built $($fi.Name) ($([math]::Round($fi.Length / 1KB, 1)) KB)" -ForegroundColor Green

if ($Package) {
    $distDir    = Join-Path $rootDir "dist"
    $stageDir   = Join-Path $distDir "stage"
    $zipPath    = Join-Path $distDir "AndroidUsbDisplay-win-x64.zip"
    $sumsPath   = Join-Path $distDir "SHA256SUMS.txt"

    if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
    if (Test-Path $zipPath)  { Remove-Item $zipPath -Force }
    New-Item -ItemType Directory -Path (Join-Path $stageDir "scripts") -Force | Out-Null

    $rootFiles = @(
        "AndroidUsbDisplay.exe",
        "Start-AndroidUsbDisplay.bat",
        "README.md",
        "README.tr.md",
        "SECURITY.md",
        "LICENSE"
    )
    foreach ($rf in $rootFiles) {
        $srcFile = Join-Path $rootDir $rf
        if (-not (Test-Path $srcFile)) { throw "Required package file missing: $rf" }
        Copy-Item $srcFile -Destination $stageDir -Force
    }

    $scriptFiles = @("install.ps1", "connect.ps1")
    foreach ($sf in $scriptFiles) {
        $srcFile = Join-Path $rootDir "scripts\$sf"
        if (-not (Test-Path $srcFile)) { throw "Required script file missing: scripts\$sf" }
        Copy-Item $srcFile -Destination (Join-Path $stageDir "scripts") -Force
    }

    Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $zipPath -Force
    Remove-Item $stageDir -Recurse -Force

    $zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLower()
    $exeHash = (Get-FileHash -Path $outExe -Algorithm SHA256).Hash.ToLower()
    @(
        "$zipHash  AndroidUsbDisplay-win-x64.zip"
        "$exeHash  AndroidUsbDisplay.exe"
    ) | Set-Content -Path $sumsPath -Encoding ASCII

    $zfi = Get-Item $zipPath
    Write-Host "[OK] Packaged $($zfi.Name) ($([math]::Round($zfi.Length / 1KB, 1)) KB)" -ForegroundColor Green
    Write-Host "[OK] SHA256SUMS.txt written to $sumsPath" -ForegroundColor Green
}
