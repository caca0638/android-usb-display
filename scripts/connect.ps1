<#
.SYNOPSIS
    Android USB Display - Universal Auto-Connector, Self-Healer & Watchdog (Android 5.0 - 17+)
.DESCRIPTION
    Works across all Android brands, languages, screen sizes, and Android versions (API 21+):
      1) Auto-detects ADB and reads connected Android device model, Android version, and screen size.
      2) Auto-installs Artemis APK (minSdk 21) if not yet installed on the Android device.
      3) Detects any Android USB RNDIS or USB NCM adapter on Windows; automatically self-heals
         stalled 169.254.x.x (APIPA) leases by resetting USB Tethering via ADB.
      4) Uses language-independent Android Intents (AddComputerManually) & resource IDs to sync
         the current USB IP to Artemis and start the Virtual Display automatically.
      5) If pairing a brand-new Android device, prints the 4-digit PIN and opens Apollo's PIN page.
      6) Supports -Watch mode for plug-and-play auto-reconnect and -StatusOnly diagnostics.
#>
[CmdletBinding()]
param(
    [switch]$Watch,
    [switch]$StatusOnly,
    [switch]$NoPause
)

$ErrorActionPreference = "Continue"
$scriptDir = Split-Path -Parent $PSCommandPath
$rootDir   = Split-Path -Parent $scriptDir
$dlDir     = Join-Path $rootDir "downloads"

function Find-Adb {
    $cmd = Get-Command adb -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe",
        (Join-Path $dlDir "platform-tools\adb.exe"),
        (Join-Path $rootDir "platform-tools\adb.exe"),
        (Join-Path $scriptDir "platform-tools\adb.exe"),
        "C:\platform-tools\adb.exe",
        "$env:USERPROFILE\.android\platform-tools\adb.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

function Get-AndroidUsbAdapter {
    return Get-NetAdapter | Where-Object {
        $_.Status -eq "Up" -and
        $_.InterfaceDescription -match "NDIS|NCM|RNDIS|USB.*Ethernet|Android|SAMSUNG|Xiaomi|HUAWEI|OnePlus|Google.*USB|Mobile.*Network" -and
        $_.InterfaceDescription -notmatch "Realtek|Intel|ExpressVPN|TAP|TUN|Hyper-V|VMware|VirtualBox|Bluetooth"
    } | Select-Object -First 1
}

function Get-ValidUsbIp($adapter) {
    if (-not $adapter) { return $null }
    $ipObj = Get-NetIPAddress -InterfaceIndex $adapter.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
             Where-Object { $_.IPAddress -notlike "169.254.*" -and $_.IPAddress -notlike "127.*" } |
             Select-Object -First 1
    if ($ipObj) { return $ipObj.IPAddress }
    return $null
}

function Get-CenterFromBounds($boundsStr) {
    if ($boundsStr -match "\[(\d+),(\d+)\]\[(\d+),(\d+)\]") {
        return @(
            [int](([int]$Matches[1] + [int]$Matches[3]) / 2),
            [int](([int]$Matches[2] + [int]$Matches[4]) / 2)
        )
    }
    return $null
}

function Get-UiXml($adb, $remoteName) {
    & $adb shell uiautomator dump "/sdcard/$remoteName" 2>$null | Out-Null
    $raw = & $adb shell cat "/sdcard/$remoteName" 2>$null
    if (-not $raw) { return $null }
    try { return [xml]$raw } catch { return $null }
}

function Try-HealUsbTethering($adb) {
    Write-Host "[HEAL] USB IP missing or stuck on 169.254 (APIPA) - refreshing USB Tethering..." -ForegroundColor Yellow
    & $adb shell am start -a android.settings.TETHER_SETTINGS 2>$null | Out-Null
    Start-Sleep -Seconds 1
    $doc = Get-UiXml $adb "aud_teth.xml"
    if ($doc) {
        $usbText = $doc.SelectNodes("//node[contains(@text,'USB')]") | Select-Object -First 1
        if ($usbText -and $usbText.bounds -match "\[(\d+),(\d+)\]\[(\d+),(\d+)\]") {
            $uMidY = ([int]$Matches[2] + [int]$Matches[4]) / 2
            $switches = $doc.SelectNodes("//node[@checkable='true']")
            $best = $null; $bestDist = 99999
            foreach ($sw in $switches) {
                $c = Get-CenterFromBounds $sw.bounds
                if ($c) {
                    $dist = [math]::Abs($c[1] - $uMidY)
                    if ($dist -lt $bestDist -and $dist -lt 180) {
                        $bestDist = $dist
                        $best = $sw
                    }
                }
            }
            if ($best) {
                $sc = Get-CenterFromBounds $best.bounds
                if ($best.checked -eq "true") {
                    & $adb shell input tap $sc[0] $sc[1]
                    Start-Sleep -Seconds 3
                    & $adb shell input tap $sc[0] $sc[1]
                    Start-Sleep -Seconds 4
                } else {
                    & $adb shell input tap $sc[0] $sc[1]
                    Start-Sleep -Seconds 4
                }
                return $true
            }
        }
    }
    return $false
}

function Connect-Once {
    $adb = Find-Adb

    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "  Android USB Display - Universal Connector" -ForegroundColor White
    Write-Host "============================================================" -ForegroundColor Cyan

    # VPN conflict check
    $vpnUp = Get-NetAdapter | Where-Object { $_.InterfaceDescription -match "VPN|TAP|TUN|WireGuard" -and $_.Status -eq "Up" }
    if ($vpnUp) {
        Write-Host "[WARN] Active VPN detected ($($vpnUp.InterfaceDescription -join ', '))." -ForegroundColor Yellow
        Write-Host "       Ensure 'Allow local network access' is enabled in your VPN." -ForegroundColor Yellow
    }

    # 1. Detect ADB device & auto-install Artemis if missing
    $adbReady = $false
    if ($adb) {
        $devs = & $adb devices 2>$null
        if ($devs -match "\tdevice$") {
            $adbReady = $true
            $brand = (& $adb shell getprop ro.product.manufacturer 2>$null).Trim()
            $model = (& $adb shell getprop ro.product.model 2>$null).Trim()
            $ver   = (& $adb shell getprop ro.build.version.release 2>$null).Trim()
            $sdk   = (& $adb shell getprop ro.build.version.sdk 2>$null).Trim()
            $size  = (& $adb shell wm size 2>$null | Select-Object -First 1)
            Write-Host "[DEVICE] $brand $model | Android $ver (API $sdk) | $size" -ForegroundColor Cyan

            if (-not $StatusOnly) {
                $hasArtemis = (& $adb shell pm path com.limelight.noir 2>$null)
                $apkFile = Get-ChildItem -Path $dlDir -Filter "artemis-*.apk" -ErrorAction SilentlyContinue | Select-Object -First 1
                if (-not $hasArtemis -and $apkFile) {
                    Write-Host "[INSTALL] Installing Artemis ($($apkFile.Name)) onto device..." -ForegroundColor Yellow
                    $instOut = (& $adb install -r $apkFile.FullName 2>&1) -join " "
                    if ($LASTEXITCODE -ne 0 -or $instOut -notmatch "Success") {
                        Write-Host "[WARN] Automatic ADB install blocked by device (e.g. Xiaomi 'Install via USB' disabled)." -ForegroundColor Yellow
                        Write-Host "       Copy and install manually: $($apkFile.FullName)" -ForegroundColor Yellow
                    } else {
                        Write-Host "[OK] Artemis installed automatically." -ForegroundColor Green
                    }
                }
            }
        }
    }

    # 2. Detect USB RNDIS / NCM adapter & heal APIPA if needed
    $usbAdapter = Get-AndroidUsbAdapter
    $usbIp = Get-ValidUsbIp $usbAdapter

    if (-not $usbIp -and $adbReady -and -not $StatusOnly) {
        Try-HealUsbTethering $adb | Out-Null
        $usbAdapter = Get-AndroidUsbAdapter
        $usbIp = Get-ValidUsbIp $usbAdapter
    }

    if (-not $usbIp) {
        Write-Host "[WAITING] No valid USB Tethering IP found." -ForegroundColor Yellow
        Write-Host "          Enable 'USB Tethering' on your Android device and try again." -ForegroundColor Gray
        return $null
    }

    $metric = (Get-NetIPInterface -InterfaceIndex $usbAdapter.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).InterfaceMetric
    $wifiIf = Get-NetIPInterface -AddressFamily IPv4 | Where-Object { $_.InterfaceAlias -like "*Wi-Fi*" -and $_.ConnectionState -eq "Connected" } | Select-Object -First 1
    Write-Host "[OK] USB Link : $($usbAdapter.Name) | IP: $usbIp | Metric: $metric" -ForegroundColor Green
    if ($wifiIf -and $metric -lt $wifiIf.InterfaceMetric) {
        Write-Host "[WARN] USB Metric ($metric) is lower than Wi-Fi ($($wifiIf.InterfaceMetric)). Run 1-Install-and-Optimize.bat once." -ForegroundColor Yellow
    }

    # 3. Check ApolloService
    $svc = Get-Service -Name "ApolloService" -ErrorAction SilentlyContinue
    if (-not $svc -or $svc.Status -ne "Running") {
        $st = if ($svc) { $svc.Status } else { "Not Installed" }
        Write-Host "[WARN] ApolloService is '$st'. Run 1-Install-and-Optimize.bat first." -ForegroundColor Red
        return $null
    }
    Write-Host "[OK] Apollo   : Running (https://localhost:47990)" -ForegroundColor Green

    if ($StatusOnly) { return $usbIp }

    if (-not $adbReady) {
        $apkFile = Get-ChildItem -Path $dlDir -Filter "artemis-*.apk" -ErrorAction SilentlyContinue | Select-Object -First 1
        Write-Host ""
        Write-Host "  >>> ADD THIS USB IP IN ARTEMIS: $usbIp <<<" -ForegroundColor Black -BackgroundColor Green
        if ($apkFile) {
            Write-Host "  (If Artemis is not installed on your Android yet, copy: $($apkFile.FullName))" -ForegroundColor Gray
        }
        Write-Host ""
        return $usbIp
    }

    # 4. Direct Intent to AddComputerManually (works across Android 5.0-17+ & any language)
    Write-Host "[1/3] Syncing wired USB IP ($usbIp) to Artemis..." -ForegroundColor Cyan
    & $adb shell am force-stop com.limelight.noir 2>$null
    Start-Sleep -Milliseconds 400
    & $adb shell am start -n "com.limelight.noir/com.limelight.preferences.AddComputerManually" 2>$null | Out-Null
    Start-Sleep -Seconds 1

    $dAdd = Get-UiXml $adb "aud_add.xml"
    if ($dAdd) {
        $edit = $dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/hostTextView']")
        $ok   = $dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/addPcButton']")
        if ($edit) {
            $ec = Get-CenterFromBounds $edit.bounds
            & $adb shell input tap $ec[0] $ec[1]
            Start-Sleep -Milliseconds 250
            & $adb shell input text $usbIp
            Start-Sleep -Milliseconds 250
            & $adb shell input keyevent 111
            Start-Sleep -Milliseconds 250
        }
        if ($ok) {
            $oc = Get-CenterFromBounds $ok.bounds
            & $adb shell input tap $oc[0] $oc[1]
            Start-Sleep -Seconds 3
        }
    }

    # 5. Select host card on PcView
    Write-Host "[2/3] Opening host PC..." -ForegroundColor Cyan
    $dPc = Get-UiXml $adb "aud_pc.xml"
    $pcImg = if ($dPc) { $dPc.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/grid_image']") } else { $null }
    if (-not $pcImg) {
        & $adb shell am start -n "com.limelight.noir/com.limelight.PcView" 2>$null | Out-Null
        Start-Sleep -Seconds 2
        $dPc = Get-UiXml $adb "aud_pc2.xml"
        $pcImg = if ($dPc) { $dPc.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/grid_image']") } else { $null }
    }
    if ($pcImg) {
        $pcC = Get-CenterFromBounds $pcImg.bounds
        & $adb shell input tap $pcC[0] $pcC[1]
        Start-Sleep -Seconds 2
    }

    # 6. Detect pairing PIN for brand-new devices, or start Virtual Display stream
    $dApp = Get-UiXml $adb "aud_app.xml"
    if ($dApp) {
        $msgNode = $dApp.SelectSingleNode("//node[@resource-id='android:id/message']")
        if ($msgNode -and $msgNode.text -match "\b(\d{4})\b") {
            $pin = $Matches[1]
            Write-Host ""
            Write-Host "  >>> NEW DEVICE PAIRING PIN: $pin <<<" -ForegroundColor Black -BackgroundColor Yellow
            Write-Host "  Opening Apollo PIN page (https://localhost:47990/pin)..." -ForegroundColor Cyan
            Start-Process "https://localhost:47990/pin"
            return $usbIp
        }
        $appImg = $dApp.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/grid_image']")
        if ($appImg) {
            Write-Host "[3/3] Starting Virtual Display monitor..." -ForegroundColor Cyan
            $ac = Get-CenterFromBounds $appImg.bounds
            & $adb shell input tap $ac[0] $ac[1]
            Start-Sleep -Seconds 3
            Write-Host "[OK] Connected! ($usbIp)" -ForegroundColor Green
            return $usbIp
        }
    }

    Write-Host "[INFO] Artemis is open - tap your monitor profile to start." -ForegroundColor Yellow
    return $usbIp
}

if ($Watch) {
    Write-Host "=== WATCHDOG ACTIVE (Auto-connects when USB cable is plugged in | Ctrl+C to stop) ===" -ForegroundColor Cyan
    $lastIp = $null
    while ($true) {
        $ad = Get-AndroidUsbAdapter
        $curIp = Get-ValidUsbIp $ad
        if ($curIp -and $curIp -ne $lastIp) {
            Write-Host "`n[$(Get-Date -Format 'HH:mm:ss')] USB link detected ($curIp) -> Connecting..." -ForegroundColor Green
            $res = Connect-Once
            if ($res) { $lastIp = $curIp }
        } elseif (-not $curIp -and $lastIp) {
            Write-Host "[$(Get-Date -Format 'HH:mm:ss')] USB cable disconnected. Waiting..." -ForegroundColor DarkGray
            $lastIp = $null
        }
        Start-Sleep -Seconds 4
    }
} else {
    Connect-Once | Out-Null
    if (-not $NoPause) {
        Write-Host ""
        Read-Host "Press Enter to close" | Out-Null
    }
}
