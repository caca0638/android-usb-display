<#
.SYNOPSIS
    Android USB Display - Universal Connector, Self-Healer & Watchdog (Android 5.0 - 17+)
.DESCRIPTION
    Follows the same safety and automation rules as the desktop app (AndroidUsbDisplay.exe):
      1) Safe Mode by default: ADB commands only run if -AutoAdb is specified or
         AutoAdbEnabled=true is saved in %LOCALAPPDATA%\AndroidUsbDisplay\settings.ini.
      2) Pins the target Android device by serial (-s <serial>). If multiple devices
         (e.g., phone + emulator) are connected, requires explicit selection via -Serial
         or interactive prompt.
      3) Handles ADB exit codes, stderr, and timeouts cleanly (terminating hung processes).
      4) Matches Apollo's configured host name (sunshine_name / COMPUTERNAME) and virtual
         display profile (apps.json virtual-display=true). If UI matching is ambiguous,
         stops and tells the user exactly which host/profile to select in Artemis.
      5) Saves LastSyncedIp only after verifying an active Apollo virtual display session.
      6) In -Watch mode, uses controlled retry backoff (15s, 30s; max 3 attempts) after
         failed attempts until the USB link resets.
#>
[CmdletBinding()]
param(
    [switch]$Watch,
    [switch]$StatusOnly,
    [switch]$AutoAdb,
    [string]$Serial = "",
    [switch]$NonInteractive,
    [switch]$NoPause
)

$ErrorActionPreference = "Continue"
$scriptDir = Split-Path -Parent $PSCommandPath
$rootDir   = Split-Path -Parent $scriptDir
$dlDir     = Join-Path $rootDir "downloads"

$settingsDir  = Join-Path $env:LOCALAPPDATA "AndroidUsbDisplay"
$settingsPath = Join-Path $settingsDir "settings.ini"

function Read-AppSettings {
    $cfg = @{
        AutoAdbEnabled       = $false
        SelectedDeviceSerial = ""
        LastSyncedIp         = ""
    }
    if (Test-Path $settingsPath) {
        foreach ($line in Get-Content $settingsPath -ErrorAction SilentlyContinue) {
            $t = $line.Trim()
            if (-not $t -or $t.StartsWith("#")) { continue }
            $idx = $t.IndexOf("=")
            if ($idx -le 0) { continue }
            $k = $t.Substring(0, $idx).Trim()
            $v = $t.Substring($idx + 1).Trim()
            switch ($k) {
                "AutoAdbEnabled"       { $cfg.AutoAdbEnabled = ($v -eq "true" -or $v -eq "True" -or $v -eq "1") }
                "SelectedDeviceSerial" { $cfg.SelectedDeviceSerial = $v }
                "LastSyncedIp"         { $cfg.LastSyncedIp = $v }
            }
        }
    }
    return $cfg
}

function Save-SettingKey {
    param([string]$Key, [string]$Value)
    try {
        if (-not (Test-Path $settingsDir)) {
            New-Item -ItemType Directory -Path $settingsDir -Force | Out-Null
        }
        $lines = @()
        if (Test-Path $settingsPath) {
            $lines = @(Get-Content $settingsPath -ErrorAction SilentlyContinue)
        }
        $updated = $false
        $out = New-Object System.Collections.Generic.List[string]
        foreach ($line in $lines) {
            if ($line -match "^\s*$([regex]::Escape($Key))\s*=") {
                if (-not $updated) {
                    $out.Add("$Key=$Value")
                    $updated = $true
                }
            } else {
                $out.Add($line)
            }
        }
        if (-not $updated) { $out.Add("$Key=$Value") }
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllLines($settingsPath, $out.ToArray(), $utf8NoBom)
    } catch {
        Write-Host "[WARN] Could not save $Key to settings.ini: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

function Find-Adb {
    $cmd = Get-Command adb -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe",
        "C:\platform-tools\adb.exe",
        "$env:USERPROFILE\.android\platform-tools\adb.exe",
        (Join-Path $dlDir "platform-tools\adb.exe"),
        (Join-Path $rootDir "platform-tools\adb.exe"),
        (Join-Path $scriptDir "platform-tools\adb.exe")
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

function Invoke-AdbRaw {
    param(
        [string]$AdbPath,
        [string]$Arguments,
        [int]$TimeoutMs = 8000
    )
    $res = [PSCustomObject]@{
        Success      = $false
        ExitCode     = -1
        StdOut       = ""
        StdErr       = ""
        TimedOut     = $false
        ErrorSummary = ""
    }
    if (-not $AdbPath -or -not (Test-Path $AdbPath)) {
        $res.StdErr = "adb.exe not found"
        $res.ErrorSummary = $res.StdErr
        return $res
    }
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $AdbPath
        $psi.Arguments = $Arguments
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
        $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8

        $proc = [System.Diagnostics.Process]::Start($psi)
        if (-not $proc) {
            $res.StdErr = "Failed to start adb.exe"
            $res.ErrorSummary = $res.StdErr
            return $res
        }
        $outTask = $proc.StandardOutput.ReadToEndAsync()
        $errTask = $proc.StandardError.ReadToEndAsync()
        if (-not $proc.WaitForExit($TimeoutMs)) {
            $res.TimedOut = $true
            $res.StdErr = "Timed out after ${TimeoutMs}ms"
            $res.ErrorSummary = $res.StdErr
            try { $proc.Kill() } catch {}
            $proc.Dispose()
            return $res
        }
        $res.ExitCode = $proc.ExitCode
        $res.StdOut = if ($outTask.Wait(1500)) { $outTask.Result } else { "" }
        $res.StdErr = if ($errTask.Wait(1500)) { $errTask.Result } else { "" }
        $proc.Dispose()

        $res.Success = (-not $res.TimedOut -and $res.ExitCode -eq 0)
        if (-not $res.Success) {
            $errText = if ($res.StdErr) { $res.StdErr.Trim() } elseif ($res.StdOut) { $res.StdOut.Trim() } else { "ADB exit code $($res.ExitCode)" }
            $res.ErrorSummary = $errText
        }
        return $res
    } catch {
        $res.StdErr = $_.Exception.Message
        $res.ErrorSummary = $res.StdErr
        return $res
    }
}

function Invoke-AdbDevice {
    param(
        [string]$AdbPath,
        [string]$DeviceSerial,
        [string]$DeviceArgs,
        [int]$TimeoutMs = 8000
    )
    if ([string]::IsNullOrWhiteSpace($DeviceSerial)) {
        return [PSCustomObject]@{
            Success      = $false
            ExitCode     = -1
            StdOut       = ""
            StdErr       = "Target ADB serial is required."
            TimedOut     = $false
            ErrorSummary = "Target ADB serial is required."
        }
    }
    $safeSerial = $DeviceSerial.Replace('"', '')
    return Invoke-AdbRaw -AdbPath $AdbPath -Arguments "-s `"$safeSerial`" $DeviceArgs" -TimeoutMs $TimeoutMs
}

function Parse-AdbDevices {
    param([string]$RawOutput)
    $list = @()
    if ([string]::IsNullOrWhiteSpace($RawOutput)) { return $list }
    foreach ($line in ($RawOutput -split "`r?`n")) {
        $t = $line.Trim()
        if (-not $t -or $t.StartsWith("List of devices") -or $t.StartsWith("*")) { continue }
        if ($t -match "^([^\s]+)\s+(device|unauthorized|offline|recovery|sideload)\b(.*)$") {
            $ser = $Matches[1]
            $st  = $Matches[2]
            $rest = $Matches[3]
            $mdl = ""
            if ($rest -match "model:([^\s]+)") { $mdl = $Matches[1].Replace("_", " ") }
            $list += [PSCustomObject]@{
                Serial = $ser
                State  = $st
                Model  = $mdl
            }
        }
    }
    return $list
}

function Resolve-TargetAdbDevice {
    param(
        [array]$Devices,
        [string]$PinnedSerial,
        [switch]$AllowPrompt
    )
    if (-not $Devices -or $Devices.Count -eq 0) {
        return [PSCustomObject]@{ Device = $null; SelectionRequired = $false; Reason = "No ADB device connected." }
    }

    if (-not [string]::IsNullOrWhiteSpace($PinnedSerial)) {
        $match = $Devices | Where-Object { $_.Serial -ieq $PinnedSerial } | Select-Object -First 1
        if ($match) {
            if ($match.State -ieq "device") {
                return [PSCustomObject]@{ Device = $match; SelectionRequired = $false; Reason = "" }
            }
            return [PSCustomObject]@{ Device = $null; SelectionRequired = $false; Reason = "Pinned device $($match.Serial) is $($match.State)." }
        }
    }

    $ready = @($Devices | Where-Object { $_.State -ieq "device" })
    if ($Devices.Count -eq 1 -and $ready.Count -eq 1) {
        return [PSCustomObject]@{ Device = $ready[0]; SelectionRequired = $false; Reason = "" }
    }

    if ($Devices.Count -gt 1) {
        Write-Host "[SELECT] Multiple ADB devices detected ($($Devices.Count)):" -ForegroundColor Yellow
        for ($i = 0; $i -lt $Devices.Count; $i++) {
            $d = $Devices[$i]
            $lbl = if ($d.Model) { "$($d.Model) [$($d.Serial)] ($($d.State))" } else { "$($d.Serial) ($($d.State))" }
            Write-Host "         [$($i + 1)] $lbl" -ForegroundColor White
        }
        if ($AllowPrompt -and -not $NonInteractive) {
            $choice = Read-Host "Select device number (1-$($Devices.Count)) or press Enter to cancel"
            $num = 0
            if ([int]::TryParse($choice, [ref]$num) -and $num -ge 1 -and $num -le $Devices.Count) {
                $picked = $Devices[$num - 1]
                if ($picked.State -ieq "device") {
                    Save-SettingKey -Key "SelectedDeviceSerial" -Value $picked.Serial
                    return [PSCustomObject]@{ Device = $picked; SelectionRequired = $false; Reason = "" }
                }
                return [PSCustomObject]@{ Device = $null; SelectionRequired = $false; Reason = "Selected device $($picked.Serial) is $($picked.State)." }
            }
        }
        return [PSCustomObject]@{
            Device            = $null
            SelectionRequired = $true
            Reason            = "Multiple ADB devices connected. Re-run with -Serial <serial> to pin your phone."
        }
    }

    return [PSCustomObject]@{
        Device            = $null
        SelectionRequired = $false
        Reason            = "Device $($Devices[0].Serial) is $($Devices[0].State) (check USB Debugging authorization)."
    }
}

function Get-ApolloHostInfo {
    $hostName = $env:COMPUTERNAME
    $profileName = "Android USB Display"
    $confPath = "C:\Program Files\Apollo\config\sunshine.conf"
    $appsPath = "C:\Program Files\Apollo\config\apps.json"

    if (Test-Path $confPath) {
        foreach ($line in Get-Content $confPath -ErrorAction SilentlyContinue) {
            if ($line -match "^\s*sunshine_name\s*=\s*(.+)$") {
                $v = $Matches[1].Trim()
                if ($v) { $hostName = $v }
            }
        }
    }
    if (Test-Path $appsPath) {
        try {
            $json = Get-Content $appsPath -Raw | ConvertFrom-Json
            if ($json -and $json.apps) {
                $vd = $json.apps | Where-Object { $_.'virtual-display' -eq $true } | Select-Object -First 1
                if ($vd -and $vd.name) { $profileName = [string]$vd.name }
            }
        } catch {}
    }
    return [PSCustomObject]@{
        HostName    = $hostName
        ProfileName = $profileName
    }
}

function Test-ApolloVirtualDisplaySession {
    $hasVirtualDisplay = $false
    try {
        Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class AudDisplayCheck {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);
    public static bool HasApolloVirtualDisplay() {
        var dd = new DISPLAY_DEVICE();
        dd.cb = Marshal.SizeOf(dd);
        for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++) {
            bool active = (dd.StateFlags & 1) != 0;
            if (active && ((dd.DeviceString ?? "").IndexOf("SudoMaker", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           (dd.DeviceString ?? "").IndexOf("sudovda", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           (dd.DeviceID ?? "").IndexOf("SUDOMAKER", StringComparison.OrdinalIgnoreCase) >= 0)) {
                return true;
            }
            dd = new DISPLAY_DEVICE();
            dd.cb = Marshal.SizeOf(dd);
        }
        return false;
    }
}
"@ -ErrorAction SilentlyContinue
        $hasVirtualDisplay = [AudDisplayCheck]::HasApolloVirtualDisplay()
    } catch {}

    $logActive = $false
    $logPath = "C:\Program Files\Apollo\config\sunshine.log"
    if (Test-Path $logPath) {
        try {
            $fs = [System.IO.File]::Open($logPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
            $sr = New-Object System.IO.StreamReader($fs)
            if ($fs.Length -gt 65536) { $fs.Seek(-65536, [System.IO.SeekOrigin]::End) | Out-Null }
            $tail = $sr.ReadToEnd()
            $sr.Close()
            $fs.Close()
            $idxConn = $tail.LastIndexOf("CLIENT CONNECTED", [System.StringComparison]::OrdinalIgnoreCase)
            $idxDisc = $tail.LastIndexOf("CLIENT DISCONNECTED", [System.StringComparison]::OrdinalIgnoreCase)
            $idxTerm = $tail.LastIndexOf("Terminating", [System.StringComparison]::OrdinalIgnoreCase)
            $lastEnd = [Math]::Max($idxDisc, $idxTerm)
            if ($idxConn -ge 0 -and $idxConn -gt $lastEnd) { $logActive = $true }
        } catch {}
    }

    return ($hasVirtualDisplay -and $logActive)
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

function Get-UiXml($adb, $deviceSerial, $remoteName) {
    $d1 = Invoke-AdbDevice -AdbPath $adb -DeviceSerial $deviceSerial -DeviceArgs "shell uiautomator dump /sdcard/$remoteName" -TimeoutMs 10000
    if (-not $d1.Success) { return $null }
    $d2 = Invoke-AdbDevice -AdbPath $adb -DeviceSerial $deviceSerial -DeviceArgs "shell cat /sdcard/$remoteName" -TimeoutMs 8000
    if (-not $d2.Success -or [string]::IsNullOrWhiteSpace($d2.StdOut)) { return $null }
    try { return [xml]$d2.StdOut } catch { return $null }
}

function Find-HostCardPoint {
    param([xml]$Doc, [string]$ExpectedHostName)
    $result = [PSCustomObject]@{ Point = $null; IsAmbiguous = $false; AvailableHosts = @() }
    if (-not $Doc) { return $result }

    $textNodes = @($Doc.SelectNodes("//node[@resource-id='com.limelight.noir:id/grid_text']"))
    $imgNodes  = @($Doc.SelectNodes("//node[@resource-id='com.limelight.noir:id/grid_image']"))

    foreach ($tn in $textNodes) {
        if ($tn.text) { $result.AvailableHosts += $tn.text.Trim() }
    }

    if (-not [string]::IsNullOrWhiteSpace($ExpectedHostName)) {
        foreach ($tn in $textNodes) {
            if ($tn.text -and $tn.text.Trim() -ieq $ExpectedHostName.Trim()) {
                $result.Point = Get-CenterFromBounds $tn.bounds
                return $result
            }
        }
        foreach ($tn in $textNodes) {
            if ($tn.text -and $tn.text.IndexOf($ExpectedHostName.Trim(), [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $result.Point = Get-CenterFromBounds $tn.bounds
                return $result
            }
        }
    }

    if ($imgNodes.Count -eq 1 -and $textNodes.Count -le 1) {
        $result.Point = Get-CenterFromBounds $imgNodes[0].bounds
        return $result
    }
    if ($imgNodes.Count -gt 1 -or $textNodes.Count -gt 1) {
        $result.IsAmbiguous = $true
    }
    return $result
}

function Find-AppProfilePoint {
    param([xml]$Doc, [string]$ExpectedProfileName)
    $result = [PSCustomObject]@{ Point = $null; IsAmbiguous = $false }
    if (-not $Doc) { return $result }

    if (-not [string]::IsNullOrWhiteSpace($ExpectedProfileName)) {
        $allNodes = @($Doc.SelectNodes("//node[@text or @content-desc]"))
        foreach ($n in $allNodes) {
            if (($n.text -and $n.text.Trim() -ieq $ExpectedProfileName.Trim()) -or
                ($n.'content-desc' -and $n.'content-desc'.Trim() -ieq $ExpectedProfileName.Trim())) {
                $result.Point = Get-CenterFromBounds $n.bounds
                return $result
            }
        }
        foreach ($n in $allNodes) {
            if (($n.text -and $n.text.IndexOf($ExpectedProfileName.Trim(), [System.StringComparison]::OrdinalIgnoreCase) -ge 0) -or
                ($n.'content-desc' -and $n.'content-desc'.IndexOf($ExpectedProfileName.Trim(), [System.StringComparison]::OrdinalIgnoreCase) -ge 0)) {
                $result.Point = Get-CenterFromBounds $n.bounds
                return $result
            }
        }
    }

    $imgNodes = @($Doc.SelectNodes("//node[@resource-id='com.limelight.noir:id/grid_image']"))
    if ($imgNodes.Count -eq 1) {
        $result.Point = Get-CenterFromBounds $imgNodes[0].bounds
        return $result
    }
    if ($imgNodes.Count -gt 1) {
        $result.IsAmbiguous = $true
    }
    return $result
}

function Try-HealUsbTethering($adb, $deviceSerial) {
    Write-Host "[HEAL] USB IP missing or stuck on 169.254 (APIPA) - refreshing USB Tethering ($deviceSerial)..." -ForegroundColor Yellow
    $rStart = Invoke-AdbDevice -AdbPath $adb -DeviceSerial $deviceSerial -DeviceArgs "shell am start -a android.settings.TETHER_SETTINGS" -TimeoutMs 6000
    if (-not $rStart.Success) {
        Write-Host "[WARN] Could not open Tether Settings: $($rStart.ErrorSummary)" -ForegroundColor Yellow
        return $false
    }
    Start-Sleep -Seconds 1
    $doc = Get-UiXml $adb $deviceSerial "aud_teth.xml"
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
                    Invoke-AdbDevice -AdbPath $adb -DeviceSerial $deviceSerial -DeviceArgs "shell input tap $($sc[0]) $($sc[1])" -TimeoutMs 5000 | Out-Null
                    Start-Sleep -Seconds 3
                    Invoke-AdbDevice -AdbPath $adb -DeviceSerial $deviceSerial -DeviceArgs "shell input tap $($sc[0]) $($sc[1])" -TimeoutMs 5000 | Out-Null
                    Start-Sleep -Seconds 4
                } else {
                    Invoke-AdbDevice -AdbPath $adb -DeviceSerial $deviceSerial -DeviceArgs "shell input tap $($sc[0]) $($sc[1])" -TimeoutMs 5000 | Out-Null
                    Start-Sleep -Seconds 4
                }
                return $true
            }
        }
    }
    return $false
}

function Connect-Once {
    $cfg = Read-AppSettings
    $allowAdb = $AutoAdb.IsPresent -or $cfg.AutoAdbEnabled
    $pinnedSerial = if (-not [string]::IsNullOrWhiteSpace($Serial)) { $Serial } else { $cfg.SelectedDeviceSerial }
    $apollo = Get-ApolloHostInfo
    $adb = Find-Adb

    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "  Android USB Display - Universal Connector" -ForegroundColor White
    Write-Host "  Mode: $(if ($allowAdb) { 'ADB Auto-Connect (Opt-In)' } else { 'Safe Mode (No ADB - default)' })" -ForegroundColor Gray
    Write-Host "============================================================" -ForegroundColor Cyan

    # VPN conflict check
    $vpnUp = Get-NetAdapter | Where-Object { $_.InterfaceDescription -match "VPN|TAP|TUN|WireGuard" -and $_.Status -eq "Up" }
    if ($vpnUp) {
        Write-Host "[WARN] Active VPN detected ($($vpnUp.InterfaceDescription -join ', '))." -ForegroundColor Yellow
        Write-Host "       Ensure 'Allow local network access' is enabled in your VPN." -ForegroundColor Yellow
    }

    # 1. Resolve ADB device only if ADB is enabled
    $targetSerial = $null
    if ($allowAdb -and $adb) {
        $devExec = Invoke-AdbRaw -AdbPath $adb -Arguments "devices -l" -TimeoutMs 8000
        if (-not $devExec.Success) {
            Write-Host "[ERR] ADB devices check failed: $($devExec.ErrorSummary)" -ForegroundColor Red
            return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $null; Reason = $devExec.ErrorSummary }
        }
        $devices = Parse-AdbDevices -RawOutput $devExec.StdOut
        $resolved = Resolve-TargetAdbDevice -Devices $devices -PinnedSerial $pinnedSerial -AllowPrompt:(-not $Watch)
        if ($resolved.SelectionRequired) {
            Write-Host "[WARN] $($resolved.Reason)" -ForegroundColor Yellow
            return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $null; Reason = $resolved.Reason; NeedsSelection = $true }
        }
        if ($resolved.Device) {
            $targetSerial = $resolved.Device.Serial
            $brand = (Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell getprop ro.product.manufacturer" -TimeoutMs 5000).StdOut.Trim()
            $model = (Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell getprop ro.product.model" -TimeoutMs 5000).StdOut.Trim()
            $ver   = (Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell getprop ro.build.version.release" -TimeoutMs 5000).StdOut.Trim()
            $sdk   = (Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell getprop ro.build.version.sdk" -TimeoutMs 5000).StdOut.Trim()
            $size  = ((Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell wm size" -TimeoutMs 5000).StdOut -split "`r?`n" | Select-Object -First 1)
            Write-Host "[DEVICE] $brand $model [$targetSerial] | Android $ver (API $sdk) | $size" -ForegroundColor Cyan

            if (-not $StatusOnly) {
                $hasArtemis = (Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell pm path com.limelight.noir" -TimeoutMs 5000).StdOut
                $apkFile = Get-ChildItem -Path $dlDir -Filter "artemis-*.apk" -ErrorAction SilentlyContinue | Select-Object -First 1
                if ([string]::IsNullOrWhiteSpace($hasArtemis) -and $apkFile) {
                    Write-Host "[INSTALL] Installing Artemis ($($apkFile.Name)) onto $targetSerial..." -ForegroundColor Yellow
                    $inst = Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "install -r `"$($apkFile.FullName)`"" -TimeoutMs 45000
                    if (-not $inst.Success -or $inst.StdOut -notmatch "Success") {
                        Write-Host "[WARN] Automatic ADB install failed: $($inst.ErrorSummary)" -ForegroundColor Yellow
                        Write-Host "       Copy and install manually: $($apkFile.FullName)" -ForegroundColor Yellow
                    } else {
                        Write-Host "[OK] Artemis installed automatically." -ForegroundColor Green
                    }
                }
            }
        } else {
            Write-Host "[INFO] $($resolved.Reason)" -ForegroundColor Yellow
        }
    }

    # 2. Detect USB RNDIS / NCM adapter & heal APIPA if ADB is ready
    $usbAdapter = Get-AndroidUsbAdapter
    $usbIp = Get-ValidUsbIp $usbAdapter

    if (-not $usbIp -and $targetSerial -and -not $StatusOnly) {
        Try-HealUsbTethering $adb $targetSerial | Out-Null
        $usbAdapter = Get-AndroidUsbAdapter
        $usbIp = Get-ValidUsbIp $usbAdapter
    }

    if (-not $usbIp) {
        Write-Host "[WAITING] No valid USB Tethering IP found." -ForegroundColor Yellow
        Write-Host "          Enable 'USB Tethering' on your Android device and try again." -ForegroundColor Gray
        return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $null; Reason = "No valid USB IP" }
    }

    $metric = (Get-NetIPInterface -InterfaceIndex $usbAdapter.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).InterfaceMetric
    $wifiIf = Get-NetIPInterface -AddressFamily IPv4 | Where-Object { $_.InterfaceAlias -like "*Wi-Fi*" -and $_.ConnectionState -eq "Connected" } | Select-Object -First 1
    Write-Host "[OK] USB Link : $($usbAdapter.Name) | IP: $usbIp | Metric: $metric" -ForegroundColor Green
    if ($wifiIf -and $metric -lt $wifiIf.InterfaceMetric) {
        Write-Host "[WARN] USB Metric ($metric) is lower than Wi-Fi ($($wifiIf.InterfaceMetric)). Run Install & Repair once." -ForegroundColor Yellow
    }

    # 3. Check ApolloService
    $svc = Get-Service -Name "ApolloService" -ErrorAction SilentlyContinue
    if (-not $svc -or $svc.Status -ne "Running") {
        $st = if ($svc) { $svc.Status } else { "Not Installed" }
        Write-Host "[WARN] ApolloService is '$st'. Run Install & Repair first." -ForegroundColor Red
        return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $usbIp; Reason = "ApolloService is $st" }
    }
    Write-Host "[OK] Apollo   : Running | Host: $($apollo.HostName) | Profile: $($apollo.ProfileName)" -ForegroundColor Green

    if ($StatusOnly) {
        $active = Test-ApolloVirtualDisplaySession
        Write-Host "[SESSION] Verified Virtual Display Active: $active" -ForegroundColor Cyan
        return [PSCustomObject]@{ Success = $true; Verified = $active; Ip = $usbIp; Reason = "StatusOnly" }
    }

    # Safe Mode or no ADB device -> show exact manual instructions
    if (-not $allowAdb -or -not $targetSerial) {
        Write-Host ""
        if (-not $allowAdb) {
            Write-Host "  [SAFE MODE] ADB automation is disabled by default. (Pass -AutoAdb to opt in.)" -ForegroundColor Cyan
        }
        Write-Host "  1) Open Artemis on Android and add PC IP : $usbIp" -ForegroundColor Green
        Write-Host "  2) Tap host                              : $($apollo.HostName)" -ForegroundColor Green
        Write-Host "  3) Tap virtual display profile           : $($apollo.ProfileName)" -ForegroundColor Green
        Write-Host ""
        return [PSCustomObject]@{ Success = $true; Verified = (Test-ApolloVirtualDisplaySession); Ip = $usbIp; Reason = "ManualMode" }
    }

    # 4. Sync IP via AddComputerManually (only when IP changed or not yet verified)
    $skipIpSync = ($cfg.LastSyncedIp -eq $usbIp)
    if (-not $skipIpSync) {
        Write-Host "[1/3] Syncing wired USB IP ($usbIp) to Artemis ($targetSerial)..." -ForegroundColor Cyan
        $rStop = Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell am force-stop com.limelight.noir" -TimeoutMs 6000
        if (-not $rStop.Success) {
            Write-Host "[ERR] Failed to stop Artemis: $($rStop.ErrorSummary)" -ForegroundColor Red
            return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $usbIp; Reason = $rStop.ErrorSummary }
        }
        Start-Sleep -Milliseconds 400
        $rAdd = Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell am start -n com.limelight.noir/com.limelight.preferences.AddComputerManually" -TimeoutMs 6000
        if (-not $rAdd.Success) {
            Write-Host "[ERR] Could not launch Artemis AddComputerManually: $($rAdd.ErrorSummary)" -ForegroundColor Red
            return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $usbIp; Reason = $rAdd.ErrorSummary }
        }
        Start-Sleep -Seconds 1

        $dAdd = Get-UiXml $adb $targetSerial "aud_add.xml"
        if ($dAdd) {
            $edit = $dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/hostTextView']")
            $ok   = $dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/addPcButton']")
            if ($edit) {
                $ec = Get-CenterFromBounds $edit.bounds
                Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell input tap $($ec[0]) $($ec[1])" -TimeoutMs 5000 | Out-Null
                Start-Sleep -Milliseconds 250
                Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell input text $usbIp" -TimeoutMs 5000 | Out-Null
                Start-Sleep -Milliseconds 250
                Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell input keyevent 111" -TimeoutMs 5000 | Out-Null
                Start-Sleep -Milliseconds 250
            }
            if ($ok) {
                $oc = Get-CenterFromBounds $ok.bounds
                Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell input tap $($oc[0]) $($oc[1])" -TimeoutMs 5000 | Out-Null
                Start-Sleep -Seconds 3
            }
        }
    } else {
        Write-Host "[1/3] USB IP ($usbIp) already verified; opening Artemis PcView..." -ForegroundColor Cyan
        $rPc = Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell am start -n com.limelight.noir/com.limelight.PcView" -TimeoutMs 6000
        if (-not $rPc.Success) {
            Write-Host "[ERR] Could not launch Artemis PcView: $($rPc.ErrorSummary)" -ForegroundColor Red
            return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $usbIp; Reason = $rPc.ErrorSummary }
        }
        Start-Sleep -Seconds 2
    }

    # 5. Match exact host card on PcView
    Write-Host "[2/3] Selecting host '$($apollo.HostName)'..." -ForegroundColor Cyan
    $dPc = Get-UiXml $adb $targetSerial "aud_pc.xml"
    $hostMatch = Find-HostCardPoint -Doc $dPc -ExpectedHostName $apollo.HostName
    if (-not $hostMatch.Point -and -not $hostMatch.IsAmbiguous) {
        Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell am start -n com.limelight.noir/com.limelight.PcView" -TimeoutMs 6000 | Out-Null
        Start-Sleep -Seconds 2
        $dPc = Get-UiXml $adb $targetSerial "aud_pc2.xml"
        $hostMatch = Find-HostCardPoint -Doc $dPc -ExpectedHostName $apollo.HostName
    }
    if ($hostMatch.IsAmbiguous) {
        Write-Host "[MANUAL] Multiple Artemis hosts detected ($($hostMatch.AvailableHosts -join ', ')) and none matched '$($apollo.HostName)'." -ForegroundColor Yellow
        Write-Host "         Please tap host '$($apollo.HostName)' -> profile '$($apollo.ProfileName)' manually in Artemis." -ForegroundColor Yellow
        return [PSCustomObject]@{ Success = $true; Verified = $false; Ip = $usbIp; NeedsSelection = $true; Reason = "Ambiguous host" }
    }
    if (-not $hostMatch.Point) {
        Write-Host "[WARN] Host '$($apollo.HostName)' was not found in Artemis. Add $usbIp manually if needed." -ForegroundColor Yellow
        return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $usbIp; Reason = "Host not found" }
    }
    Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell input tap $($hostMatch.Point[0]) $($hostMatch.Point[1])" -TimeoutMs 5000 | Out-Null
    Start-Sleep -Seconds 2

    # 6. Detect pairing PIN or match exact virtual display profile
    $dApp = Get-UiXml $adb $targetSerial "aud_app.xml"
    if ($dApp) {
        $msgNode = $dApp.SelectSingleNode("//node[@resource-id='android:id/message']")
        if ($msgNode -and $msgNode.text -match "\b(\d{4})\b") {
            $pin = $Matches[1]
            Write-Host ""
            Write-Host "  >>> NEW DEVICE PAIRING PIN: $pin <<<" -ForegroundColor Black -BackgroundColor Yellow
            Write-Host "  Opening Apollo PIN page (https://localhost:47990/pin)..." -ForegroundColor Cyan
            Start-Process "https://localhost:47990/pin"
            return [PSCustomObject]@{ Success = $true; Verified = $false; Ip = $usbIp; Reason = "PairingPIN" }
        }

        $appMatch = Find-AppProfilePoint -Doc $dApp -ExpectedProfileName $apollo.ProfileName
        if ($appMatch.IsAmbiguous) {
            Write-Host "[MANUAL] Multiple profiles found in Artemis and labels are not exposed to UI automation." -ForegroundColor Yellow
            Write-Host "         Please tap profile '$($apollo.ProfileName)' manually on your phone." -ForegroundColor Yellow
            return [PSCustomObject]@{ Success = $true; Verified = $false; Ip = $usbIp; NeedsSelection = $true; Reason = "Ambiguous profile" }
        }
        if ($appMatch.Point) {
            Write-Host "[3/3] Starting Virtual Display profile '$($apollo.ProfileName)'..." -ForegroundColor Cyan
            Invoke-AdbDevice -AdbPath $adb -DeviceSerial $targetSerial -DeviceArgs "shell input tap $($appMatch.Point[0]) $($appMatch.Point[1])" -TimeoutMs 5000 | Out-Null

            # 7. Verify real active session before saving LastSyncedIp
            $verified = $false
            for ($w = 0; $w -lt 12; $w++) {
                Start-Sleep -Milliseconds 1000
                if (Test-ApolloVirtualDisplaySession) {
                    $verified = $true
                    break
                }
            }
            if ($verified) {
                Save-SettingKey -Key "LastSyncedIp" -Value $usbIp
                Write-Host "[OK] Verified active Apollo virtual display session! Saved LastSyncedIp=$usbIp" -ForegroundColor Green
                return [PSCustomObject]@{ Success = $true; Verified = $true; Ip = $usbIp; Reason = "Verified" }
            } else {
                Write-Host "[WARN] Artemis was tapped, but Apollo virtual display session was not verified within 12s. LastSyncedIp was NOT updated." -ForegroundColor Yellow
                return [PSCustomObject]@{ Success = $false; Verified = $false; Ip = $usbIp; Reason = "Session not verified" }
            }
        }
    }

    Write-Host "[INFO] Artemis is open - please tap profile '$($apollo.ProfileName)' on your phone." -ForegroundColor Yellow
    return [PSCustomObject]@{ Success = $true; Verified = $false; Ip = $usbIp; NeedsSelection = $true; Reason = "Manual profile tap" }
}

if ($Watch) {
    Write-Host "=== WATCHDOG ACTIVE (Controlled retry backoff: 15s, 30s, max 3 | Ctrl+C to stop) ===" -ForegroundColor Cyan
    $connectedIp = $null
    $failCount = 0
    $nextRetryAt = [DateTime]::MinValue
    $maxRetries = 3

    while ($true) {
        $ad = Get-AndroidUsbAdapter
        $curIp = Get-ValidUsbIp $ad
        $sessionActive = Test-ApolloVirtualDisplaySession

        if (-not $curIp) {
            if ($connectedIp -or $failCount -gt 0) {
                Write-Host "[$(Get-Date -Format 'HH:mm:ss')] USB link disconnected. Resetting watchdog state." -ForegroundColor DarkGray
                $connectedIp = $null
                $failCount = 0
                $nextRetryAt = [DateTime]::MinValue
            }
            Start-Sleep -Seconds 3
            continue
        }

        if ($sessionActive) {
            $connectedIp = $curIp
            $failCount = 0
            Start-Sleep -Seconds 4
            continue
        }

        if ($curIp -ne $connectedIp -and $failCount -lt $maxRetries -and [DateTime]::UtcNow -ge $nextRetryAt) {
            Write-Host "`n[$(Get-Date -Format 'HH:mm:ss')] USB link detected ($curIp) -> Attempt $($failCount + 1)/$maxRetries..." -ForegroundColor Green
            $res = Connect-Once
            if ($res -and $res.Verified) {
                $connectedIp = $curIp
                $failCount = 0
            } elseif ($res -and $res.NeedsSelection) {
                Write-Host "[$(Get-Date -Format 'HH:mm:ss')] Waiting for manual selection (pausing auto-retry until cable reconnect)." -ForegroundColor Yellow
                $failCount = $maxRetries
            } else {
                $failCount++
                if ($failCount -lt $maxRetries) {
                    $backoffSec = if ($failCount -eq 1) { 15 } else { 30 }
                    $nextRetryAt = [DateTime]::UtcNow.AddSeconds($backoffSec)
                    Write-Host "[$(Get-Date -Format 'HH:mm:ss')] Attempt failed ($($res.Reason)). Retrying in ${backoffSec}s..." -ForegroundColor Yellow
                } else {
                    Write-Host "[$(Get-Date -Format 'HH:mm:ss')] Reached max retries ($maxRetries). Waiting for USB replug." -ForegroundColor Red
                }
            }
        }
        Start-Sleep -Seconds 3
    }
} else {
    Connect-Once | Out-Null
    if (-not $NoPause) {
        Write-Host ""
        Read-Host "Press Enter to close" | Out-Null
    }
}
