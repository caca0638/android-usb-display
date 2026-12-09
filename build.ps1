<#
.SYNOPSIS
    Compiles AndroidUsbDisplay.exe using Windows built-in C# compiler (zero external SDK required).
#>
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
