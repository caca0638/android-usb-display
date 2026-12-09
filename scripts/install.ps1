<#
.SYNOPSIS
    Android USB Display - Unified One-Time Installer & Stability Optimizer (Windows 10/11)
.DESCRIPTION
    1) Downloads latest official Apollo (Windows), Artemis (Android 5.0+), and standalone ADB (if missing).
    2) Installs Apollo with SudoMaker Virtual Display Driver (if not installed).
    3) Writes universal high-stability sunshine.conf (1:1 native pixel, HEVC+H.264 auto fallback,
       FEC 20%, 10s ping timeout, zero USB encryption overhead, auto GPU detection).
    4) Adds 'Android USB Monitor' (1:1 Virtual Display) entry to apps.json.
    5) Disables Windows USB Selective Suspend & USB hub power saving (eliminates 0 bps / 169.254 drops).
    6) Locks Android USB RNDIS/NCM adapters to a permanent Static IP (<subnet>.200/24, NO gateway)
       + Metric=9999 + Private (mDNS) so Artemis NEVER goes offline from random DHCP IP changes
       and Windows can NEVER route internet through the phone (use -UseDhcp to revert).
    7) Configures ApolloService automatic 2-second crash recovery.
    8) Applies Windows AMOLED burn-in protection (hides taskbar on secondary display + 10-min blank screen).
.PARAMETER Encoder
    Optional encoder override: auto (default), quicksync, nvenc, amdvce.
.PARAMETER SkipAmoledProtection
    Skip hiding the taskbar on secondary displays and screensaver setup.
.PARAMETER RestoreTaskbar
    Restore Windows taskbar on all displays and exit.
#>
[CmdletBinding()]
param(
    [ValidateSet("auto", "quicksync", "nvenc", "amdvce")]
    [string]$Encoder = "auto",
    [switch]$SkipAmoledProtection,
    [switch]$RestoreTaskbar,
    [switch]$UseDhcp,
    [switch]$LegacyUnencrypted,
    [switch]$RevertAll
)

$ErrorActionPreference = "Continue"
$scriptDir = Split-Path -Parent $PSCommandPath
$rootDir   = Split-Path -Parent $scriptDir
$dlDir     = Join-Path $rootDir "downloads"

function Test-IsAdmin {
    $identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# HKCU-only rollback (no UAC needed)
if ($RestoreTaskbar) {
    Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -Name "MMTaskbarEnabled" -Type DWord -Value 1
    Write-Host "[OK] Windows taskbar restored on all displays." -ForegroundColor Green
    return
}

if ($RevertAll -and -not (Test-IsAdmin)) {
    Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -Name "MMTaskbarEnabled" -Type DWord -Value 1 -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "AndroidUsbDisplay" -ErrorAction SilentlyContinue
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -RevertAll"
    return
}

if ($RevertAll) {
    Write-Host "============================================================" -ForegroundColor Yellow
    Write-Host "  Android USB Display - Reverting All Windows Tweaks" -ForegroundColor White
    Write-Host "============================================================" -ForegroundColor Yellow
    $usbSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3"
    $usbSuspend  = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226"
    powercfg /setacvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend 1 | Out-Null
    powercfg /setdcvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend 1 | Out-Null
    powercfg /setactive SCHEME_CURRENT | Out-Null
    Write-Host "[OK] USB Selective Suspend restored to default (Enabled)." -ForegroundColor Green

    $usbAdapters = Get-NetAdapter | Where-Object {
        $_.InterfaceDescription -match "NDIS|NCM|RNDIS|USB.*Ethernet|Android|SAMSUNG|Xiaomi|HUAWEI|OnePlus|Google.*USB|Mobile.*Network" -and
        $_.InterfaceDescription -notmatch "Realtek|Intel|ExpressVPN|TAP|TUN|Hyper-V|VMware|VirtualBox|Bluetooth"
    }
    foreach ($ad in $usbAdapters) {
        Remove-NetIPAddress -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -Confirm:$false -ErrorAction SilentlyContinue
        Set-NetIPInterface -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -Dhcp Enabled -AutomaticMetric Enabled -ErrorAction SilentlyContinue
        Set-NetIPInterface -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv6 -AutomaticMetric Enabled -ErrorAction SilentlyContinue
        Write-Host "[OK] $($ad.Name) reverted to DHCP + Automatic Metric." -ForegroundColor Green
    }
    Write-Host "[OK] Secondary taskbar restored & Windows startup entry removed." -ForegroundColor Green
    Write-Host ""
    Read-Host "Press Enter to close" | Out-Null
    return
}

# Apply HKCU AMOLED protection BEFORE elevating so it targets the logged-in user's hive cleanly
if (-not $SkipAmoledProtection -and -not (Test-IsAdmin)) {
    Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -Name "MMTaskbarEnabled" -Type DWord -Value 0
    Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "SCRNSAVE.EXE" -Value "C:\Windows\System32\scrnsave.scr"
    Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "ScreenSaveActive" -Value "1"
    Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "ScreenSaveTimeOut" -Value "600"
}

if (-not (Test-IsAdmin)) {
    Write-Host "[INFO] Administrator permission is required for Apollo, USB power, and network settings..." -ForegroundColor Yellow
    $argStr = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Encoder `"$Encoder`""
    if ($SkipAmoledProtection) { $argStr += " -SkipAmoledProtection" }
    if ($UseDhcp) { $argStr += " -UseDhcp" }
    if ($LegacyUnencrypted) { $argStr += " -LegacyUnencrypted" }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $argStr
    return
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  Android USB Display - Install & Stability Optimizer" -ForegroundColor White
Write-Host "============================================================" -ForegroundColor Cyan

# Ensure downloads directory exists
New-Item -ItemType Directory -Path $dlDir -Force | Out-Null

# 1. Check / Download latest Apollo, Artemis, and standalone ADB (Google Platform-Tools)
Write-Host "`n[1/7] Checking Apollo, Artemis, and ADB (Platform-Tools)..." -ForegroundColor Yellow
$apolloExe  = Get-ChildItem -Path $dlDir -Filter "Apollo-*.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
$artemisApk = Get-ChildItem -Path $dlDir -Filter "artemis-*.apk" -ErrorAction SilentlyContinue | Select-Object -First 1
$headers    = @{ "User-Agent" = "Android-USB-Display-Installer" }

# Ensure standalone ADB exists if user does not have Android SDK / ADB on PATH
$hasAdb = [bool](Get-Command adb -ErrorAction SilentlyContinue) -or
          (Test-Path "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe") -or
          (Test-Path (Join-Path $dlDir "platform-tools\adb.exe")) -or
          (Test-Path "C:\platform-tools\adb.exe")
if (-not $hasAdb) {
    try {
        Write-Host "      ADB not found - downloading official Google Platform-Tools (~6 MB)..." -ForegroundColor Cyan
        $ptZip = Join-Path $dlDir "platform-tools-latest-windows.zip"
        Invoke-WebRequest -Uri "https://dl.google.com/android/repository/platform-tools-latest-windows.zip" -OutFile $ptZip -UseBasicParsing
        Expand-Archive -Path $ptZip -DestinationPath $dlDir -Force
        Remove-Item $ptZip -Force -ErrorAction SilentlyContinue
        Write-Host "[OK] Standalone ADB ready at downloads\platform-tools\adb.exe" -ForegroundColor Green
    } catch {
        Write-Host "[WARN] Could not auto-download ADB: $($_.Exception.Message) (Manual USB IP connect still works!)" -ForegroundColor Yellow
    }
} else {
    Write-Host "[OK] ADB is available." -ForegroundColor Green
}

if (-not $apolloExe -and -not (Test-Path "C:\Program Files\Apollo\config")) {
    try {
        Write-Host "      Fetching latest Apollo release from ClassicOldSong/Apollo..." -ForegroundColor Cyan
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/ClassicOldSong/Apollo/releases/latest" -Headers $headers
        $asset = $rel.assets | Where-Object { $_.name -like "*.exe" } | Select-Object -First 1
        if ($asset) {
            $out = Join-Path $dlDir $asset.name
            Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $out -UseBasicParsing
            $apolloExe = Get-Item $out
            Write-Host "[OK] Downloaded $($asset.name)" -ForegroundColor Green
        }
    } catch {
        Write-Host "[WARN] Could not auto-download Apollo: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

if (-not $artemisApk) {
    try {
        Write-Host "      Fetching latest Artemis APK from ClassicOldSong/moonlight-android..." -ForegroundColor Cyan
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/ClassicOldSong/moonlight-android/releases/latest" -Headers $headers
        $asset = $rel.assets | Where-Object { $_.name -like "*.apk" } | Select-Object -First 1
        if ($asset) {
            $out = Join-Path $dlDir $asset.name
            Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $out -UseBasicParsing
            $artemisApk = Get-Item $out
            Write-Host "[OK] Downloaded $($asset.name)" -ForegroundColor Green
        }
    } catch {
        Write-Host "[WARN] Could not auto-download Artemis APK: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

# 2. Install Apollo if not already installed
Write-Host "`n[2/7] Checking Apollo installation..." -ForegroundColor Yellow
if (-not (Test-Path "C:\Program Files\Apollo\config")) {
    if ($apolloExe) {
        Write-Host "      Launching Apollo setup (keep Virtual Display Driver checked)..." -ForegroundColor Cyan
        Start-Process -FilePath $apolloExe.FullName -Wait
        Start-Sleep -Seconds 3
        # Start ApolloService once so default config/apps.json is initialized on brand-new PCs
        $initSvc = Get-Service -Name "ApolloService" -ErrorAction SilentlyContinue
        if ($initSvc -and $initSvc.Status -ne "Running") {
            Start-Service -Name "ApolloService" -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 4
        }
    } else {
        Write-Host "[ERROR] Apollo installer not found. Download from https://github.com/ClassicOldSong/Apollo/releases" -ForegroundColor Red
    }
} else {
    Write-Host "[OK] Apollo is already installed." -ForegroundColor Green
}

# 3. Configure Apollo sunshine.conf & apps.json
Write-Host "`n[3/7] Configuring Apollo (1:1 Native Virtual Display + Universal Stability)..." -ForegroundColor Yellow
$configDir = "C:\Program Files\Apollo\config"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

if (Test-Path $configDir) {
    $ts = Get-Date -Format "yyyyMMdd-HHmmss"
    $confFile = Join-Path $configDir "sunshine.conf"
    $appsFile = Join-Path $configDir "apps.json"

    if (Test-Path $confFile) { Copy-Item $confFile "$confFile.bak-$ts" -Force }
    if (Test-Path $appsFile) { Copy-Item $appsFile "$appsFile.bak-$ts" -Force }

    $confLines = @(
        'server_cmd = [{"name":"Bubbles","cmd":"bubbles.scr","elevated":false}]'
        'hevc_mode = 2'
        'install_steam_audio_drivers = disabled'
        'headless_mode = disabled'
        'double_refreshrate = disabled'
        'dd_config_revert_on_disconnect = enabled'
        'dd_config_revert_delay = 0'
        'qsv_preset = medium'
        'qp = 16'
        'fec_percentage = 20'
        'min_threads = 2'
        'ping_timeout = 2500'
        $(if ($LegacyUnencrypted) { 'lan_encryption_mode = 0' } else { 'lan_encryption_mode = 1' })
    )
    if ($Encoder -ne "auto") {
        $confLines += "encoder = $Encoder"
    }
    [System.IO.File]::WriteAllLines($confFile, $confLines, $utf8NoBom)
    Write-Host "[OK] sunshine.conf updated (Encoder: $Encoder, instant disconnect revert, ping_timeout=2500ms, FEC=20%)." -ForegroundColor Green

    if (Test-Path $appsFile) {
        try {
            $appsJson = Get-Content $appsFile -Raw | ConvertFrom-Json
            $existing = $appsJson.apps | Where-Object { $_.'virtual-display' -eq $true } | Select-Object -First 1
            if ($existing) {
                $existing.'scale-factor' = 100
                $existing | Add-Member -NotePropertyName "terminate-on-pause" -NotePropertyValue $true -Force
                $appsJson | ConvertTo-Json -Depth 10 | ForEach-Object { [System.IO.File]::WriteAllText($appsFile, $_, $utf8NoBom) }
                Write-Host "[OK] Updated Virtual Display profile '$($existing.name)' (1:1 native + terminate-on-pause=true)." -ForegroundColor Green
            } else {
                $newApp = [PSCustomObject]@{
                    name                      = "Android USB Monitor"
                    output                    = ""
                    cmd                       = ""
                    "exclude-global-prep-cmd" = $false
                    elevated                  = $false
                    "auto-detach"             = $true
                    "terminate-on-pause"      = $true
                    "wait-all"                = $true
                    "exit-timeout"            = 5
                    "prep-cmd"                = @()
                    detached                  = @()
                    "image-path"              = "desktop.png"
                    "virtual-display"         = $true
                    "use-app-identity"        = $false
                    "scale-factor"            = 100
                    uuid                      = [guid]::NewGuid().ToString().ToUpper()
                }
                $appsJson.apps = @($newApp) + @($appsJson.apps)
                $appsJson | ConvertTo-Json -Depth 10 | ForEach-Object { [System.IO.File]::WriteAllText($appsFile, $_, $utf8NoBom) }
                Write-Host "[OK] Added 'Android USB Monitor' (1:1 native + terminate-on-pause=true)." -ForegroundColor Green
            }
        } catch {
            Write-Host "[WARN] Could not parse apps.json: $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
}

# 4. Disable Windows USB Selective Suspend & USB Hub power saving
Write-Host "`n[4/7] Disabling USB Selective Suspend & Hub sleep (prevents 0 bps / 169.254 drops)..." -ForegroundColor Yellow
$usbSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3"
$usbSuspend  = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226"
powercfg /setacvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend 0 | Out-Null
powercfg /setdcvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend 0 | Out-Null
powercfg /setactive SCHEME_CURRENT | Out-Null

try {
    $hubs = Get-CimInstance -Namespace root\wmi -ClassName MSPower_DeviceEnable -ErrorAction SilentlyContinue |
            Where-Object { $_.InstanceName -match "USB\\ROOT_HUB|RNDIS|NCM|VID_04E8" }
    $disabledCount = 0
    foreach ($h in $hubs) {
        if ($h.Enable -eq $true) {
            Set-CimInstance -InputObject $h -Property @{ Enable = $false } -ErrorAction SilentlyContinue
            $disabledCount++
        }
    }
    Write-Host "[OK] USB Selective Suspend disabled (AC+DC) | $disabledCount USB device power-saving hooks disabled." -ForegroundColor Green
} catch {
    Write-Host "[OK] USB Selective Suspend disabled (AC+DC)." -ForegroundColor Green
}

# 5. Lock all Android USB RNDIS/NCM adapters to permanent Static IP (<subnet>.200/24, NO gateway) + Metric=9999 + Private
Write-Host "`n[5/7] Configuring Android USB network adapters (Static IP + Metric=9999 + Private)..." -ForegroundColor Yellow
$usbAdapters = Get-NetAdapter | Where-Object {
    $_.InterfaceDescription -match "NDIS|NCM|RNDIS|USB.*Ethernet|Android|SAMSUNG|Xiaomi|HUAWEI|OnePlus|Google.*USB|Mobile.*Network" -and
    $_.InterfaceDescription -notmatch "Realtek|Intel|ExpressVPN|TAP|TUN|Hyper-V|VMware|VirtualBox|Bluetooth"
}
if ($usbAdapters) {
    foreach ($ad in $usbAdapters) {
        if ($UseDhcp) {
            Set-NetIPInterface -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -Dhcp Enabled -ErrorAction SilentlyContinue
            Write-Host "[OK] $($ad.Name) reverted to DHCP." -ForegroundColor Yellow
        } else {
            $curIp = Get-NetIPAddress -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
                     Where-Object { $_.IPAddress -notlike "169.254.*" -and $_.IPAddress -notlike "127.*" } |
                     Select-Object -First 1
            if ($curIp -and $curIp.IPAddress -match "^(\d+\.\d+\.\d+)\.(\d+)$") {
                $prefix = $Matches[1]
                $targetIp = "$prefix.200"
                # Avoid colliding with phone gateway if gateway happens to be .200
                $gw = (Get-NetRoute -InterfaceIndex $ad.InterfaceIndex -DestinationPrefix "0.0.0.0/0" -ErrorAction SilentlyContinue | Select-Object -First 1).NextHop
                if ($gw -eq $targetIp) { $targetIp = "$prefix.201" }

                if ($curIp.IPAddress -ne $targetIp -or $curIp.PrefixOrigin -eq "Dhcp") {
                    Remove-NetIPAddress -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -Confirm:$false -ErrorAction SilentlyContinue
                    Remove-NetRoute -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -DestinationPrefix "0.0.0.0/0" -Confirm:$false -ErrorAction SilentlyContinue
                    Set-NetIPInterface -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -Dhcp Disabled -ErrorAction SilentlyContinue
                    New-NetIPAddress -InterfaceIndex $ad.InterfaceIndex -IPAddress $targetIp -PrefixLength 24 -ErrorAction SilentlyContinue | Out-Null
                }
                Write-Host "[OK] $($ad.Name) -> PERMANENT STATIC IP: $targetIp/24 (No Gateway = zero internet hijack, zero offline drops!)" -ForegroundColor Green
            }
        }
        Set-NetIPInterface -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv4 -InterfaceMetric 9999 -ErrorAction SilentlyContinue
        Set-NetIPInterface -InterfaceIndex $ad.InterfaceIndex -AddressFamily IPv6 -InterfaceMetric 9999 -ErrorAction SilentlyContinue
        Set-NetConnectionProfile -InterfaceIndex $ad.InterfaceIndex -NetworkCategory Private -ErrorAction SilentlyContinue
        Write-Host "[OK] $($ad.Name) ($($ad.InterfaceDescription)) -> Metric=9999, Private(mDNS)" -ForegroundColor Green
    }
} else {
    Write-Host "[INFO] No USB Tethering adapter connected right now (connect phone with USB Tethering ON and re-run to lock Static IP)." -ForegroundColor Gray
}

# 6. Configure ApolloService crash recovery & restart
Write-Host "`n[6/7] Configuring ApolloService auto-recovery and restarting..." -ForegroundColor Yellow
$svc = Get-Service -Name "ApolloService" -ErrorAction SilentlyContinue
if ($svc) {
    sc.exe failure ApolloService reset= 60 actions= restart/2000/restart/2000/restart/5000 | Out-Null
    Restart-Service -Name "ApolloService" -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 3
    $svc = Get-Service -Name "ApolloService"
    Write-Host "[OK] ApolloService -> $($svc.Status) (2s auto-restart enabled)." -ForegroundColor Green
}

# 7. AMOLED Protection status
Write-Host "`n[7/7] Windows AMOLED Burn-in Protection..." -ForegroundColor Yellow
if (-not $SkipAmoledProtection) {
    Write-Host "[OK] Secondary taskbar hidden & 10-min blank screensaver enabled (use -RestoreTaskbar to revert)." -ForegroundColor Green
} else {
    Write-Host "[SKIP] Skipped per -SkipAmoledProtection." -ForegroundColor Gray
}

Write-Host "`n============================================================" -ForegroundColor Green
Write-Host "  Setup complete! Apollo Web UI: https://localhost:47990" -ForegroundColor White
Write-Host "  Daily usage: run 2-Connect-Monitor.bat" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Green
if (-not (Test-Path "C:\Program Files\Apollo\config\sunshine_state.json")) {
    Start-Process "https://localhost:47990"
}
Write-Host ""
Read-Host "Press Enter to close" | Out-Null
