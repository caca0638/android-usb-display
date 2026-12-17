<#
.SYNOPSIS
    Android USB Display - Stateful Installer, Optimizer & Reliable Revert Engine (Windows 10/11)
.DESCRIPTION
    - Shows and targets ONLY the selected Android USB tethering adapter (never modifies unrelated NICs).
    - Preserves all existing user settings in Apollo sunshine.conf and apps.json (non-destructive merge).
    - Captures first-ever original state before modifying anything:
        * Machine state: %ProgramData%\AndroidUsbDisplay\install-backup.json
        * User HKCU state: %LOCALAPPDATA%\AndroidUsbDisplay\user-backup.json
    - -RevertAll restores from those saved original state snapshots instead of hardcoded guesses.
    - Writes a detailed per-step execution report to %ProgramData%\AndroidUsbDisplay\last-run-report.json
      so ApolloController accurately reports UAC cancel, partial failure, or full completion.
#>
[CmdletBinding()]
param(
    [ValidateSet("auto", "quicksync", "nvenc", "amdvce")]
    [string]$Encoder = "auto",
    [string]$AdapterName = "",
    [string]$UserBackupPath = "",
    [switch]$SkipAmoledProtection,
    [switch]$RestoreTaskbar,
    [switch]$UseDhcp,
    [switch]$LegacyUnencrypted,
    [switch]$RevertAll,
    [switch]$NoPause
)

$ErrorActionPreference = "Continue"
$scriptDir = Split-Path -Parent $PSCommandPath
$rootDir   = Split-Path -Parent $scriptDir
$dlDir     = Join-Path $rootDir "downloads"

$machineStateDir = Join-Path $env:ProgramData "AndroidUsbDisplay"
$machineBackup   = Join-Path $machineStateDir "install-backup.json"
$reportFile      = Join-Path $machineStateDir "last-run-report.json"

if ([string]::IsNullOrWhiteSpace($UserBackupPath)) {
    $UserBackupPath = Join-Path (Join-Path $env:LOCALAPPDATA "AndroidUsbDisplay") "user-backup.json"
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Test-IsAdmin {
    $identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Write-JsonFile($path, $obj) {
    $parent = Split-Path -Parent $path
    if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $json = $obj | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText($path, $json, $utf8NoBom)
}

function Read-JsonFile($path) {
    if (-not (Test-Path $path)) { return $null }
    try { return (Get-Content -Path $path -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { return $null }
}

function Get-RegistryValueInfo($regPath, $name) {
    try {
        $item = Get-ItemProperty -Path $regPath -Name $name -ErrorAction Stop
        return [PSCustomObject]@{ Existed = $true; Value = $item.$name }
    } catch {
        return [PSCustomObject]@{ Existed = $false; Value = $null }
    }
}

function Save-UserHkcuBackupIfNeeded($path) {
    if (Test-Path $path) { return (Read-JsonFile $path) }
    $advPath  = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
    $deskPath = "HKCU:\Control Panel\Desktop"
    $runPath  = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"

    $backup = [PSCustomObject]@{
        CapturedAt        = (Get-Date).ToString("o")
        MMTaskbarEnabled  = Get-RegistryValueInfo $advPath "MMTaskbarEnabled"
        ScrnsaveExe       = Get-RegistryValueInfo $deskPath "SCRNSAVE.EXE"
        ScreenSaveActive  = Get-RegistryValueInfo $deskPath "ScreenSaveActive"
        ScreenSaveTimeOut = Get-RegistryValueInfo $deskPath "ScreenSaveTimeOut"
        RunEntry          = Get-RegistryValueInfo $runPath "AndroidUsbDisplay"
    }
    Write-JsonFile $path $backup
    return $backup
}

function Restore-UserHkcuFromBackup($path) {
    $advPath  = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
    $deskPath = "HKCU:\Control Panel\Desktop"
    $runPath  = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
    $backup   = Read-JsonFile $path

    if ($backup) {
        if ($backup.MMTaskbarEnabled.Existed) {
            Set-ItemProperty -Path $advPath -Name "MMTaskbarEnabled" -Type DWord -Value ([int]$backup.MMTaskbarEnabled.Value) -ErrorAction SilentlyContinue
        } else {
            Remove-ItemProperty -Path $advPath -Name "MMTaskbarEnabled" -ErrorAction SilentlyContinue
        }

        foreach ($pair in @(
            @{ Key = "SCRNSAVE.EXE";      Info = $backup.ScrnsaveExe },
            @{ Key = "ScreenSaveActive";  Info = $backup.ScreenSaveActive },
            @{ Key = "ScreenSaveTimeOut"; Info = $backup.ScreenSaveTimeOut }
        )) {
            if ($pair.Info -and $pair.Info.Existed) {
                Set-ItemProperty -Path $deskPath -Name $pair.Key -Value ([string]$pair.Info.Value) -ErrorAction SilentlyContinue
            } else {
                Remove-ItemProperty -Path $deskPath -Name $pair.Key -ErrorAction SilentlyContinue
            }
        }

        if ($backup.RunEntry -and $backup.RunEntry.Existed) {
            Set-ItemProperty -Path $runPath -Name "AndroidUsbDisplay" -Value ([string]$backup.RunEntry.Value) -ErrorAction SilentlyContinue
        } else {
            Remove-ItemProperty -Path $runPath -Name "AndroidUsbDisplay" -ErrorAction SilentlyContinue
        }
        return "Restored HKCU taskbar, screensaver, and startup from saved backup."
    } else {
        Set-ItemProperty -Path $advPath -Name "MMTaskbarEnabled" -Type DWord -Value 1 -ErrorAction SilentlyContinue
        Remove-ItemProperty -Path $runPath -Name "AndroidUsbDisplay" -ErrorAction SilentlyContinue
        return "No prior HKCU backup found; restored secondary taskbar=1 and removed startup entry."
    }
}

function Get-CandidateUsbAdapters {
    return @(Get-NetAdapter | Where-Object {
        $_.InterfaceDescription -match "NDIS|NCM|RNDIS|USB.*Ethernet|Android|SAMSUNG|Xiaomi|HUAWEI|OnePlus|Google.*USB|Mobile.*Network" -and
        $_.InterfaceDescription -notmatch "Realtek|Intel|ExpressVPN|TAP|TUN|WireGuard|Hyper-V|VMware|VirtualBox|Bluetooth"
    } | Sort-Object @{ Expression = { if ($_.Status -eq "Up") { 0 } else { 1 } } }, Name)
}

function Select-TargetUsbAdapter($preferredName, $allowPrompt) {
    $candidates = Get-CandidateUsbAdapters
    if ($candidates.Count -eq 0) { return $null }

    if (-not [string]::IsNullOrWhiteSpace($preferredName)) {
        $exact = $candidates | Where-Object { $_.Name -eq $preferredName } | Select-Object -First 1
        if ($exact) { return $exact }
    }

    if ($candidates.Count -eq 1) {
        return $candidates[0]
    }

    if (-not $allowPrompt) {
        return ($candidates | Where-Object { $_.Status -eq "Up" } | Select-Object -First 1)
    }

    Write-Host "`nMultiple USB tethering adapters found:" -ForegroundColor Yellow
    for ($i = 0; $i -lt $candidates.Count; $i++) {
        $c = $candidates[$i]
        $ip = (Get-NetIPAddress -InterfaceIndex $c.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1).IPAddress
        Write-Host ("  [{0}] {1} | {2} | Status={3} | IP={4}" -f ($i + 1), $c.Name, $c.InterfaceDescription, $c.Status, $ip) -ForegroundColor White
    }
    $choice = Read-Host "Select adapter number to configure (1-$($candidates.Count), or 0 to skip)"
    $idx = 0
    if ([int]::TryParse($choice, [ref]$idx) -and $idx -ge 1 -and $idx -le $candidates.Count) {
        return $candidates[$idx - 1]
    }
    return $null
}

function Get-UsbSelectiveSuspendIndices {
    $usbSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3"
    $usbSuspend  = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226"
    $out = (& powercfg /query SCHEME_CURRENT $usbSubgroup $usbSuspend 2>$null) -join "`n"
    $ac = 1; $dc = 1
    if ($out -match "Current AC Power Setting Index:\s*0x([0-9a-fA-F]+)") { $ac = [Convert]::ToInt32($Matches[1], 16) }
    if ($out -match "Current DC Power Setting Index:\s*0x([0-9a-fA-F]+)") { $dc = [Convert]::ToInt32($Matches[1], 16) }
    return [PSCustomObject]@{ AcIndex = $ac; DcIndex = $dc }
}

# === HKCU-only rollback (no UAC needed) ===
if ($RestoreTaskbar) {
    $msg = Restore-UserHkcuFromBackup $UserBackupPath
    Write-Host "[OK] $msg" -ForegroundColor Green
    return
}

# === Self-elevation if launched directly without Administrator rights ===
if (-not (Test-IsAdmin)) {
    Write-Host "[INFO] Administrator permission is required. Requesting UAC..." -ForegroundColor Yellow
    $argParts = @(
        "-NoProfile", "-ExecutionPolicy", "Bypass",
        "-File", "`"$PSCommandPath`"",
        "-Encoder", "`"$Encoder`"",
        "-UserBackupPath", "`"$UserBackupPath`""
    )
    if (-not [string]::IsNullOrWhiteSpace($AdapterName)) { $argParts += @("-AdapterName", "`"$AdapterName`"") }
    if ($SkipAmoledProtection) { $argParts += "-SkipAmoledProtection" }
    if ($UseDhcp)              { $argParts += "-UseDhcp" }
    if ($LegacyUnencrypted)    { $argParts += "-LegacyUnencrypted" }
    if ($RevertAll)            { $argParts += "-RevertAll" }
    if ($NoPause)              { $argParts += "-NoPause" }

    try {
        $proc = Start-Process powershell.exe -Verb RunAs -ArgumentList ($argParts -join " ") -Wait -PassThru
        # Only update logged-in user's HKCU AFTER elevated work succeeded!
        if ($proc.ExitCode -eq 0) {
            if ($RevertAll) {
                Restore-UserHkcuFromBackup $UserBackupPath | Out-Null
            } elseif (-not $SkipAmoledProtection) {
                Save-UserHkcuBackupIfNeeded $UserBackupPath | Out-Null
                Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -Name "MMTaskbarEnabled" -Type DWord -Value 0 -ErrorAction SilentlyContinue
                Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "SCRNSAVE.EXE" -Value "C:\Windows\System32\scrnsave.scr" -ErrorAction SilentlyContinue
                Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "ScreenSaveActive" -Value "1" -ErrorAction SilentlyContinue
                Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "ScreenSaveTimeOut" -Value "600" -ErrorAction SilentlyContinue
            }
        }
        exit $proc.ExitCode
    } catch {
        Write-Host "[CANCELLED] UAC was cancelled or failed. No changes were made." -ForegroundColor Yellow
        exit 1223
    }
}

# === ELEVATED EXECUTION ===
New-Item -ItemType Directory -Path $machineStateDir -Force | Out-Null
$completedSteps = New-Object System.Collections.ArrayList
$failedSteps    = New-Object System.Collections.ArrayList
$skippedSteps   = New-Object System.Collections.ArrayList
$selectedAdapterNameForReport = ""

function Add-StepResult($list, $stepName, $detail) {
    [void]$list.Add([PSCustomObject]@{ Step = $stepName; Detail = $detail })
}

function Save-RunReport($mode) {
    $overall = if ($failedSteps.Count -eq 0) { "Succeeded" } elseif ($completedSteps.Count -gt 0) { "Partial" } else { "Failed" }
    $rep = [PSCustomObject]@{
        Mode            = $mode
        Status          = $overall
        Timestamp       = (Get-Date).ToString("o")
        SelectedAdapter = $selectedAdapterNameForReport
        CompletedSteps  = @($completedSteps)
        FailedSteps     = @($failedSteps)
        SkippedSteps    = @($skippedSteps)
    }
    Write-JsonFile $reportFile $rep
    return $rep
}

# ============================================================
# REVERT MODE (-RevertAll): Restores from saved backup snapshot
# ============================================================
if ($RevertAll) {
    Write-Host "============================================================" -ForegroundColor Yellow
    Write-Host "  Android USB Display - Stateful Revert" -ForegroundColor White
    Write-Host "============================================================" -ForegroundColor Yellow

    $backup = Read-JsonFile $machineBackup

    # 1. Restore USB Selective Suspend
    try {
        $usbSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3"
        $usbSuspend  = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226"
        $ac = if ($backup -and $backup.UsbSelectiveSuspend) { [int]$backup.UsbSelectiveSuspend.AcIndex } else { 1 }
        $dc = if ($backup -and $backup.UsbSelectiveSuspend) { [int]$backup.UsbSelectiveSuspend.DcIndex } else { 1 }
        powercfg /setacvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend $ac | Out-Null
        powercfg /setdcvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend $dc | Out-Null
        powercfg /setactive SCHEME_CURRENT | Out-Null
        Write-Host "[OK] USB Selective Suspend restored (AC=$ac, DC=$dc)." -ForegroundColor Green
        Add-StepResult $completedSteps "Power" "USB Selective Suspend restored (AC=$ac, DC=$dc)"
    } catch {
        Write-Host "[FAIL] Power restore: $($_.Exception.Message)" -ForegroundColor Red
        Add-StepResult $failedSteps "Power" $_.Exception.Message
    }

    # 2. Restore USB Hub / Device power management
    try {
        $restoredHubs = 0
        if ($backup -and $backup.UsbPowerDevices) {
            foreach ($dev in $backup.UsbPowerDevices) {
                $inst = Get-CimInstance -Namespace root\wmi -ClassName MSPower_DeviceEnable -ErrorAction SilentlyContinue |
                        Where-Object { $_.InstanceName -eq $dev.InstanceName } | Select-Object -First 1
                if ($inst) {
                    Set-CimInstance -InputObject $inst -Property @{ Enable = [bool]$dev.OriginalEnable } -ErrorAction SilentlyContinue
                    $restoredHubs++
                }
            }
        }
        Write-Host "[OK] Restored power-saving state on $restoredHubs recorded USB devices." -ForegroundColor Green
        Add-StepResult $completedSteps "UsbHubPower" "Restored $restoredHubs recorded USB devices"
    } catch {
        Add-StepResult $failedSteps "UsbHubPower" $_.Exception.Message
    }

    # 3. Restore ONLY the recorded target USB adapter (IP/DHCP/Route/Metric/Profile)
    try {
        $targetAd = $null
        if ($backup -and $backup.Adapter -and $backup.Adapter.Name) {
            $targetAd = Get-NetAdapter -Name $backup.Adapter.Name -ErrorAction SilentlyContinue
        }
        if (-not $targetAd) {
            $targetAd = Select-TargetUsbAdapter $AdapterName (-not $NoPause)
        }

        if ($targetAd) {
            $selectedAdapterNameForReport = $targetAd.Name
            $adBak = if ($backup -and $backup.Adapter) { $backup.Adapter } else { $null }

            Remove-NetIPAddress -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -Confirm:$false -ErrorAction SilentlyContinue
            Remove-NetRoute -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -DestinationPrefix "0.0.0.0/0" -Confirm:$false -ErrorAction SilentlyContinue

            if ($adBak -and $adBak.OriginalDhcp -eq "Disabled" -and $adBak.OriginalIPv4) {
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -Dhcp Disabled -ErrorAction SilentlyContinue
                $newIpArgs = @{
                    InterfaceIndex = $targetAd.InterfaceIndex
                    IPAddress      = $adBak.OriginalIPv4
                    PrefixLength   = [int]$adBak.OriginalPrefixLength
                }
                if (-not [string]::IsNullOrWhiteSpace($adBak.OriginalGateway)) {
                    $newIpArgs["DefaultGateway"] = $adBak.OriginalGateway
                }
                New-NetIPAddress @newIpArgs -ErrorAction SilentlyContinue | Out-Null
            } else {
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -Dhcp Enabled -ErrorAction SilentlyContinue
            }

            if ($adBak -and $adBak.OriginalAutoMetricV4 -eq "Disabled" -and $adBak.OriginalMetricV4) {
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -InterfaceMetric ([int]$adBak.OriginalMetricV4) -ErrorAction SilentlyContinue
            } else {
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -AutomaticMetric Enabled -ErrorAction SilentlyContinue
            }

            if ($adBak -and $adBak.OriginalAutoMetricV6 -eq "Disabled" -and $adBak.OriginalMetricV6) {
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv6 -InterfaceMetric ([int]$adBak.OriginalMetricV6) -ErrorAction SilentlyContinue
            } else {
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv6 -AutomaticMetric Enabled -ErrorAction SilentlyContinue
            }

            if ($adBak -and $adBak.OriginalDns -and @($adBak.OriginalDns).Count -gt 0) {
                Set-DnsClientServerAddress -InterfaceIndex $targetAd.InterfaceIndex -ServerAddresses @($adBak.OriginalDns) -ErrorAction SilentlyContinue
            } else {
                Set-DnsClientServerAddress -InterfaceIndex $targetAd.InterfaceIndex -ResetServerAddresses -ErrorAction SilentlyContinue
            }

            if ($adBak -and $adBak.OriginalNetworkCategory) {
                Set-NetConnectionProfile -InterfaceIndex $targetAd.InterfaceIndex -NetworkCategory $adBak.OriginalNetworkCategory -ErrorAction SilentlyContinue
            }

            Write-Host "[OK] Adapter '$($targetAd.Name)' restored from saved backup." -ForegroundColor Green
            Add-StepResult $completedSteps "NetworkAdapter" "Restored '$($targetAd.Name)' to original IP/DHCP/metric/profile"
        } else {
            Write-Host "[SKIP] Target USB adapter is not currently connected." -ForegroundColor Yellow
            Add-StepResult $skippedSteps "NetworkAdapter" "USB adapter not currently connected"
        }
    } catch {
        Write-Host "[FAIL] Adapter restore: $($_.Exception.Message)" -ForegroundColor Red
        Add-StepResult $failedSteps "NetworkAdapter" $_.Exception.Message
    }

    # 4. Restore Apollo sunshine.conf & apps.json from original snapshot if present
    try {
        $configDir = "C:\Program Files\Apollo\config"
        if ($backup -and $backup.Apollo -and (Test-Path $configDir)) {
            $restoredApollo = @()
            if ($backup.Apollo.OriginalConfBackup -and (Test-Path $backup.Apollo.OriginalConfBackup)) {
                Copy-Item -Path $backup.Apollo.OriginalConfBackup -Destination (Join-Path $configDir "sunshine.conf") -Force
                $restoredApollo += "sunshine.conf"
            }
            if ($backup.Apollo.OriginalAppsBackup -and (Test-Path $backup.Apollo.OriginalAppsBackup)) {
                Copy-Item -Path $backup.Apollo.OriginalAppsBackup -Destination (Join-Path $configDir "apps.json") -Force
                $restoredApollo += "apps.json"
            }
            if ($restoredApollo.Count -gt 0) {
                Restart-Service -Name "ApolloService" -Force -ErrorAction SilentlyContinue
                Write-Host "[OK] Restored Apollo config: $($restoredApollo -join ', ')" -ForegroundColor Green
                Add-StepResult $completedSteps "ApolloConfig" "Restored $($restoredApollo -join ', ')"
            } else {
                Add-StepResult $skippedSteps "ApolloConfig" "No original Apollo config snapshot found"
            }
        } else {
            Add-StepResult $skippedSteps "ApolloConfig" "Apollo not installed or no backup recorded"
        }
    } catch {
        Write-Host "[FAIL] Apollo restore: $($_.Exception.Message)" -ForegroundColor Red
        Add-StepResult $failedSteps "ApolloConfig" $_.Exception.Message
    }

    # 5. Restore HKCU (if running directly as admin in same user context)
    try {
        $hkcuMsg = Restore-UserHkcuFromBackup $UserBackupPath
        Write-Host "[OK] $hkcuMsg" -ForegroundColor Green
        Add-StepResult $completedSteps "UserDisplayPrefs" $hkcuMsg
    } catch {
        Add-StepResult $failedSteps "UserDisplayPrefs" $_.Exception.Message
    }

    $rep = Save-RunReport "Revert"
    Write-Host "`nRevert finished -> Status: $($rep.Status) (Completed: $($completedSteps.Count), Failed: $($failedSteps.Count), Skipped: $($skippedSteps.Count))" -ForegroundColor Cyan
    if (-not $NoPause) { Read-Host "Press Enter to close" | Out-Null }
    if ($failedSteps.Count -gt 0) { exit 1 } else { exit 0 }
}

# ============================================================
# INSTALL / OPTIMIZE MODE
# ============================================================
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  Android USB Display - Stateful Install & Optimizer" -ForegroundColor White
Write-Host "============================================================" -ForegroundColor Cyan

$existingBackup = Read-JsonFile $machineBackup
$backupDirty = $false
if (-not $existingBackup) {
    $existingBackup = [PSCustomObject]@{
        CapturedAt          = (Get-Date).ToString("o")
        UsbSelectiveSuspend = $null
        UsbPowerDevices     = @()
        Adapter             = $null
        Apollo              = $null
    }
    $backupDirty = $true
}

New-Item -ItemType Directory -Path $dlDir -Force | Out-Null

# 1. Check / Download Apollo, Artemis, and standalone ADB (offline-first if already present)
Write-Host "`n[1/7] Checking Apollo, Artemis, and standalone ADB..." -ForegroundColor Yellow
$apolloExe  = Get-ChildItem -Path $dlDir -Filter "Apollo-*.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
$artemisApk = Get-ChildItem -Path $dlDir -Filter "artemis-*.apk" -ErrorAction SilentlyContinue | Select-Object -First 1
$headers    = @{ "User-Agent" = "Android-USB-Display-Installer" }

try {
    $hasAdb = [bool](Get-Command adb -ErrorAction SilentlyContinue) -or
              (Test-Path "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe") -or
              (Test-Path (Join-Path $dlDir "platform-tools\adb.exe")) -or
              (Test-Path "C:\platform-tools\adb.exe")
    if (-not $hasAdb) {
        Write-Host "      Downloading standalone Google Platform-Tools (~6 MB)..." -ForegroundColor Cyan
        $ptZip = Join-Path $dlDir "platform-tools-latest-windows.zip"
        Invoke-WebRequest -Uri "https://dl.google.com/android/repository/platform-tools-latest-windows.zip" -OutFile $ptZip -UseBasicParsing -ErrorAction Stop
        Expand-Archive -Path $ptZip -DestinationPath $dlDir -Force
        Remove-Item $ptZip -Force -ErrorAction SilentlyContinue
        Write-Host "[OK] Standalone ADB installed to downloads\platform-tools\adb.exe" -ForegroundColor Green
    } else {
        Write-Host "[OK] ADB available." -ForegroundColor Green
    }

    if (-not $apolloExe -and -not (Test-Path "C:\Program Files\Apollo\config")) {
        Write-Host "      Fetching latest Apollo release..." -ForegroundColor Cyan
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/ClassicOldSong/Apollo/releases/latest" -Headers $headers -ErrorAction Stop
        $asset = $rel.assets | Where-Object { $_.name -like "*.exe" } | Select-Object -First 1
        if ($asset) {
            $out = Join-Path $dlDir $asset.name
            Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $out -UseBasicParsing -ErrorAction Stop
            $apolloExe = Get-Item $out
            Write-Host "[OK] Downloaded $($asset.name)" -ForegroundColor Green
        }
    }

    if (-not $artemisApk) {
        Write-Host "      Fetching latest Artemis APK..." -ForegroundColor Cyan
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/ClassicOldSong/moonlight-android/releases/latest" -Headers $headers -ErrorAction Stop
        $asset = $rel.assets | Where-Object { $_.name -like "*.apk" } | Select-Object -First 1
        if ($asset) {
            $out = Join-Path $dlDir $asset.name
            Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $out -UseBasicParsing -ErrorAction Stop
            $artemisApk = Get-Item $out
            Write-Host "[OK] Downloaded $($asset.name)" -ForegroundColor Green
        }
    }
    Add-StepResult $completedSteps "Dependencies" "Apollo, Artemis, and ADB verified"
} catch {
    Write-Host "[WARN] Download check failed (offline?): $($_.Exception.Message)" -ForegroundColor Yellow
    Add-StepResult $failedSteps "Dependencies" $_.Exception.Message
}

# 2. Install Apollo if missing
Write-Host "`n[2/7] Checking Apollo installation..." -ForegroundColor Yellow
try {
    if (-not (Test-Path "C:\Program Files\Apollo\config")) {
        if ($apolloExe) {
            Write-Host "      Launching Apollo setup (keep Virtual Display Driver checked)..." -ForegroundColor Cyan
            $apProc = Start-Process -FilePath $apolloExe.FullName -Wait -PassThru
            Start-Sleep -Seconds 3
            $initSvc = Get-Service -Name "ApolloService" -ErrorAction SilentlyContinue
            if ($initSvc -and $initSvc.Status -ne "Running") {
                Start-Service -Name "ApolloService" -ErrorAction SilentlyContinue
                Start-Sleep -Seconds 4
            }
            if (Test-Path "C:\Program Files\Apollo\config") {
                Add-StepResult $completedSteps "ApolloInstall" "Apollo installed"
            } else {
                Add-StepResult $failedSteps "ApolloInstall" "Apollo setup did not create config directory (exit=$($apProc.ExitCode))"
            }
        } else {
            Write-Host "[FAIL] Apollo installer missing and Apollo not installed." -ForegroundColor Red
            Add-StepResult $failedSteps "ApolloInstall" "Apollo installer missing"
        }
    } else {
        Write-Host "[OK] Apollo already installed." -ForegroundColor Green
        Add-StepResult $completedSteps "ApolloInstall" "Apollo already installed"
    }
} catch {
    Add-StepResult $failedSteps "ApolloInstall" $_.Exception.Message
}

# 3. Non-destructive merge of Apollo sunshine.conf & apps.json (preserves existing user keys!)
Write-Host "`n[3/7] Updating Apollo config (preserving existing user settings)..." -ForegroundColor Yellow
$configDir = "C:\Program Files\Apollo\config"
if (Test-Path $configDir) {
    try {
        $confFile = Join-Path $configDir "sunshine.conf"
        $appsFile = Join-Path $configDir "apps.json"

        # Save FIRST-EVER original backups into ProgramData (never clobbered on re-runs)
        if (-not $existingBackup.Apollo) {
            $origConfBak = Join-Path $machineStateDir "sunshine.conf.orig"
            $origAppsBak = Join-Path $machineStateDir "apps.json.orig"
            if (Test-Path $confFile) { Copy-Item $confFile $origConfBak -Force }
            if (Test-Path $appsFile) { Copy-Item $appsFile $origAppsBak -Force }
            $existingBackup.Apollo = [PSCustomObject]@{
                OriginalConfBackup = if (Test-Path $origConfBak) { $origConfBak } else { $null }
                OriginalAppsBackup = if (Test-Path $origAppsBak) { $origAppsBak } else { $null }
            }
            $backupDirty = $true
        }

        # Non-destructive line-by-line merge for sunshine.conf
        $lines = if (Test-Path $confFile) { @(Get-Content -Path $confFile -Encoding UTF8) } else { @() }
        $managedKeys = [ordered]@{
            "hevc_mode"                      = "2"
            "install_steam_audio_drivers"    = "disabled"
            "headless_mode"                  = "disabled"
            "double_refreshrate"             = "disabled"
            "dd_config_revert_on_disconnect" = "enabled"
            "dd_config_revert_delay"         = "0"
            "qsv_preset"                     = "medium"
            "qp"                             = "16"
            "fec_percentage"                 = "20"
            "min_threads"                    = "2"
            "ping_timeout"                   = "2500"
            "lan_encryption_mode"            = $(if ($LegacyUnencrypted) { "0" } else { "1" })
        }
        if ($Encoder -ne "auto") {
            $managedKeys["encoder"] = $Encoder
        }

        foreach ($k in $managedKeys.Keys) {
            $v = $managedKeys[$k]
            $pat = "^\s*$([regex]::Escape($k))\s*="
            $matched = $false
            for ($i = 0; $i -lt $lines.Count; $i++) {
                if ($lines[$i] -match $pat) {
                    $lines[$i] = "$k = $v"
                    $matched = $true
                }
            }
            if (-not $matched) {
                $lines = @($lines) + @("$k = $v")
            }
        }
        [System.IO.File]::WriteAllLines($confFile, [string[]]$lines, $utf8NoBom)

        # Non-destructive merge for apps.json
        if (Test-Path $appsFile) {
            $appsJson = Get-Content -Path $appsFile -Raw -Encoding UTF8 | ConvertFrom-Json
            $existingApp = $appsJson.apps | Where-Object { $_.'virtual-display' -eq $true } | Select-Object -First 1
            if ($existingApp) {
                $existingApp | Add-Member -NotePropertyName "scale-factor" -NotePropertyValue 100 -Force
                $existingApp | Add-Member -NotePropertyName "terminate-on-pause" -NotePropertyValue $true -Force
                $existingApp | Add-Member -NotePropertyName "auto-detach" -NotePropertyValue $true -Force
                Write-Host "[OK] Preserved & updated Virtual Display profile '$($existingApp.name)'." -ForegroundColor Green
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
                Write-Host "[OK] Added 'Android USB Monitor' profile while preserving existing apps." -ForegroundColor Green
            }
            [System.IO.File]::WriteAllText($appsFile, ($appsJson | ConvertTo-Json -Depth 10), $utf8NoBom)
        }
        Add-StepResult $completedSteps "ApolloConfig" "Merged sunshine.conf (encrypted=$(-not $LegacyUnencrypted), ping_timeout=2500) & apps.json"
    } catch {
        Write-Host "[FAIL] Apollo config update: $($_.Exception.Message)" -ForegroundColor Red
        Add-StepResult $failedSteps "ApolloConfig" $_.Exception.Message
    }
} else {
    Add-StepResult $skippedSteps "ApolloConfig" "Apollo config directory not found"
}

# 4. Save original USB power state & disable USB Selective Suspend + Hub sleep
Write-Host "`n[4/7] Disabling USB Selective Suspend & Hub power saving..." -ForegroundColor Yellow
try {
    $usbSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3"
    $usbSuspend  = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226"

    if (-not $existingBackup.UsbSelectiveSuspend) {
        $existingBackup.UsbSelectiveSuspend = Get-UsbSelectiveSuspendIndices
        $backupDirty = $true
    }

    powercfg /setacvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend 0 | Out-Null
    powercfg /setdcvalueindex SCHEME_CURRENT $usbSubgroup $usbSuspend 0 | Out-Null
    powercfg /setactive SCHEME_CURRENT | Out-Null

    $hubs = Get-CimInstance -Namespace root\wmi -ClassName MSPower_DeviceEnable -ErrorAction SilentlyContinue |
            Where-Object { $_.InstanceName -match "USB\\ROOT_HUB|RNDIS|NCM|VID_04E8" }
    $recordedNames = @($existingBackup.UsbPowerDevices | ForEach-Object { $_.InstanceName })
    $disabledCount = 0
    foreach ($h in $hubs) {
        if ($h.Enable -eq $true) {
            if ($recordedNames -notcontains $h.InstanceName) {
                $existingBackup.UsbPowerDevices = @($existingBackup.UsbPowerDevices) + @(
                    [PSCustomObject]@{ InstanceName = $h.InstanceName; OriginalEnable = $true }
                )
                $recordedNames += $h.InstanceName
                $backupDirty = $true
            }
            Set-CimInstance -InputObject $h -Property @{ Enable = $false } -ErrorAction SilentlyContinue
            $disabledCount++
        }
    }
    Write-Host "[OK] USB Selective Suspend disabled (AC+DC) | $disabledCount USB device power hooks disabled." -ForegroundColor Green
    Add-StepResult $completedSteps "UsbPower" "USB Selective Suspend disabled, $disabledCount USB devices adjusted"
} catch {
    Write-Host "[FAIL] USB power config: $($_.Exception.Message)" -ForegroundColor Red
    Add-StepResult $failedSteps "UsbPower" $_.Exception.Message
}

# 5. Show & target ONLY the selected USB Tethering adapter
Write-Host "`n[5/7] Configuring selected Android USB tethering adapter..." -ForegroundColor Yellow
try {
    $targetAd = Select-TargetUsbAdapter $AdapterName (-not $NoPause)
    if ($targetAd) {
        $selectedAdapterNameForReport = $targetAd.Name
        Write-Host "      Target Adapter : $($targetAd.Name) ($($targetAd.InterfaceDescription))" -ForegroundColor Cyan

        # Capture first-ever original state for THIS selected adapter
        if (-not $existingBackup.Adapter -or $existingBackup.Adapter.Name -ne $targetAd.Name) {
            $ifV4 = Get-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue
            $ifV6 = Get-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv6 -ErrorAction SilentlyContinue
            $ipV4 = Get-NetIPAddress -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
                    Where-Object { $_.IPAddress -notlike "169.254.*" -and $_.IPAddress -notlike "127.*" } | Select-Object -First 1
            $gwV4 = (Get-NetRoute -InterfaceIndex $targetAd.InterfaceIndex -DestinationPrefix "0.0.0.0/0" -ErrorAction SilentlyContinue | Select-Object -First 1).NextHop
            $dns  = (Get-DnsClientServerAddress -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses
            $prof = (Get-NetConnectionProfile -InterfaceIndex $targetAd.InterfaceIndex -ErrorAction SilentlyContinue).NetworkCategory

            $existingBackup.Adapter = [PSCustomObject]@{
                Name                    = $targetAd.Name
                InterfaceDescription    = $targetAd.InterfaceDescription
                MacAddress              = $targetAd.MacAddress
                OriginalDhcp            = if ($ifV4) { $ifV4.Dhcp.ToString() } else { "Enabled" }
                OriginalIPv4            = if ($ipV4) { $ipV4.IPAddress } else { $null }
                OriginalPrefixLength    = if ($ipV4) { [int]$ipV4.PrefixLength } else { 24 }
                OriginalGateway         = $gwV4
                OriginalDns             = if ($dns) { @($dns) } else { @() }
                OriginalMetricV4        = if ($ifV4) { [int]$ifV4.InterfaceMetric } else { $null }
                OriginalAutoMetricV4    = if ($ifV4) { $ifV4.AutomaticMetric.ToString() } else { "Enabled" }
                OriginalMetricV6        = if ($ifV6) { [int]$ifV6.InterfaceMetric } else { $null }
                OriginalAutoMetricV6    = if ($ifV6) { $ifV6.AutomaticMetric.ToString() } else { "Enabled" }
                OriginalNetworkCategory = if ($prof) { $prof.ToString() } else { "Public" }
            }
            $backupDirty = $true
        }

        if ($UseDhcp) {
            Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -Dhcp Enabled -ErrorAction Stop
            Write-Host "[OK] '$($targetAd.Name)' set to DHCP." -ForegroundColor Yellow
            Add-StepResult $completedSteps "NetworkAdapter" "Set '$($targetAd.Name)' to DHCP"
        } else {
            $curIp = Get-NetIPAddress -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
                     Where-Object { $_.IPAddress -notlike "169.254.*" -and $_.IPAddress -notlike "127.*" } | Select-Object -First 1
            if ($curIp -and $curIp.IPAddress -match "^(\d+\.\d+\.\d+)\.(\d+)$") {
                $prefix = $Matches[1]
                $targetIp = "$prefix.200"
                $gw = (Get-NetRoute -InterfaceIndex $targetAd.InterfaceIndex -DestinationPrefix "0.0.0.0/0" -ErrorAction SilentlyContinue | Select-Object -First 1).NextHop
                if ($gw -eq $targetIp) { $targetIp = "$prefix.201" }

                if ($curIp.IPAddress -ne $targetIp -or $curIp.PrefixOrigin -eq "Dhcp" -or -not [string]::IsNullOrEmpty($gw)) {
                    Remove-NetIPAddress -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -Confirm:$false -ErrorAction SilentlyContinue
                    Remove-NetRoute -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -DestinationPrefix "0.0.0.0/0" -Confirm:$false -ErrorAction SilentlyContinue
                    Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -Dhcp Disabled -ErrorAction Stop
                    New-NetIPAddress -InterfaceIndex $targetAd.InterfaceIndex -IPAddress $targetIp -PrefixLength 24 -ErrorAction Stop | Out-Null
                }
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv4 -InterfaceMetric 9999 -ErrorAction SilentlyContinue
                Set-NetIPInterface -InterfaceIndex $targetAd.InterfaceIndex -AddressFamily IPv6 -InterfaceMetric 9999 -ErrorAction SilentlyContinue
                Set-NetConnectionProfile -InterfaceIndex $targetAd.InterfaceIndex -NetworkCategory Private -ErrorAction SilentlyContinue
                Write-Host "[OK] '$($targetAd.Name)' -> Static $targetIp/24 (No Gateway, Metric=9999, Private)." -ForegroundColor Green
                Add-StepResult $completedSteps "NetworkAdapter" "'$($targetAd.Name)' -> Static $targetIp/24 (No Gateway, Metric=9999, Private)"
            } else {
                Write-Host "[SKIP] '$($targetAd.Name)' has no valid non-APIPA IPv4 yet. Enable USB Tethering on phone and re-run." -ForegroundColor Yellow
                Add-StepResult $skippedSteps "NetworkAdapter" "'$($targetAd.Name)' has no valid IPv4 yet"
            }
        }
    } else {
        Write-Host "[SKIP] No Android USB tethering adapter connected right now." -ForegroundColor Gray
        Add-StepResult $skippedSteps "NetworkAdapter" "No USB tethering adapter connected"
    }
} catch {
    Write-Host "[FAIL] Network adapter config: $($_.Exception.Message)" -ForegroundColor Red
    Add-StepResult $failedSteps "NetworkAdapter" $_.Exception.Message
}

# Persist machine state backup cleanly
if ($backupDirty) {
    Write-JsonFile $machineBackup $existingBackup
}

# 6. Configure ApolloService crash recovery & restart
Write-Host "`n[6/7] Configuring ApolloService recovery and restarting..." -ForegroundColor Yellow
try {
    $svc = Get-Service -Name "ApolloService" -ErrorAction SilentlyContinue
    if ($svc) {
        sc.exe failure ApolloService reset= 60 actions= restart/2000/restart/2000/restart/5000 | Out-Null
        Restart-Service -Name "ApolloService" -Force -ErrorAction Stop
        Start-Sleep -Seconds 3
        $svc = Get-Service -Name "ApolloService"
        if ($svc.Status -eq "Running") {
            Write-Host "[OK] ApolloService -> Running (2s auto-restart configured)." -ForegroundColor Green
            Add-StepResult $completedSteps "ApolloService" "Running with 2s crash recovery"
        } else {
            Add-StepResult $failedSteps "ApolloService" "Service state is $($svc.Status) after restart"
        }
    } else {
        Add-StepResult $skippedSteps "ApolloService" "ApolloService not installed"
    }
} catch {
    Write-Host "[FAIL] ApolloService restart: $($_.Exception.Message)" -ForegroundColor Red
    Add-StepResult $failedSteps "ApolloService" $_.Exception.Message
}

# 7. User AMOLED protection (if running directly as admin in same user context)
Write-Host "`n[7/7] Windows AMOLED Burn-in Protection..." -ForegroundColor Yellow
if (-not $SkipAmoledProtection) {
    try {
        Save-UserHkcuBackupIfNeeded $UserBackupPath | Out-Null
        Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -Name "MMTaskbarEnabled" -Type DWord -Value 0 -ErrorAction SilentlyContinue
        Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "SCRNSAVE.EXE" -Value "C:\Windows\System32\scrnsave.scr" -ErrorAction SilentlyContinue
        Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "ScreenSaveActive" -Value "1" -ErrorAction SilentlyContinue
        Set-ItemProperty -Path "HKCU:\Control Panel\Desktop" -Name "ScreenSaveTimeOut" -Value "600" -ErrorAction SilentlyContinue
        Write-Host "[OK] Secondary taskbar hidden & 10-min blank screensaver applied (original values backed up)." -ForegroundColor Green
        Add-StepResult $completedSteps "UserDisplayPrefs" "AMOLED taskbar & screensaver applied with backup"
    } catch {
        Add-StepResult $failedSteps "UserDisplayPrefs" $_.Exception.Message
    }
} else {
    Add-StepResult $skippedSteps "UserDisplayPrefs" "Skipped per -SkipAmoledProtection"
}

$rep = Save-RunReport "Install"
Write-Host "`n============================================================" -ForegroundColor Green
Write-Host "  Result   : $($rep.Status) | Completed: $($completedSteps.Count) | Failed: $($failedSteps.Count) | Skipped: $($skippedSteps.Count)" -ForegroundColor White
if ($selectedAdapterNameForReport) {
    Write-Host "  Adapter  : $selectedAdapterNameForReport" -ForegroundColor Cyan
}
Write-Host "  Backup   : $machineBackup" -ForegroundColor DarkGray
Write-Host "============================================================" -ForegroundColor Green

if ($failedSteps.Count -gt 0) {
    Write-Host "`nFailed steps:" -ForegroundColor Red
    foreach ($f in $failedSteps) { Write-Host "  - $($f.Step): $($f.Detail)" -ForegroundColor Red }
}

if (-not (Test-Path "C:\Program Files\Apollo\config\sunshine_state.json") -and $failedSteps.Count -eq 0) {
    Start-Process "https://localhost:47990"
}
if (-not $NoPause) {
    Write-Host ""
    Read-Host "Press Enter to close" | Out-Null
}
if ($failedSteps.Count -gt 0) { exit 1 } else { exit 0 }
