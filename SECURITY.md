# Security & Privacy Policy / Güvenlik ve Gizlilik

> **TL;DR:** `AndroidUsbDisplay.exe` is open-source, runs **100% offline at runtime**, collects zero telemetry, and does not invoke `adb.exe` unless you explicitly opt in.

---

## 1. Offline Runtime & Zero Telemetry
* `AndroidUsbDisplay.exe` contains no `HttpClient`, `WebClient`, `WebRequest`, analytics, telemetry, or external URL calls.
* The only URL referenced in `src/` is your own local Apollo web interface (`https://localhost:47990`).
* External downloads (Apollo installer, Artemis APK, Google ADB Platform-Tools) happen **only** during one-time setup inside [scripts/install.ps1](scripts/install.ps1) if those components are missing.

## 2. Operating Modes (Safe Mode by Default)

### Safe Mode *(Default — Zero ADB)*
* `AutoAdbEnabled` is `false` by default.
* No `adb.exe` process is launched and your phone UI is never touched.
* The app only inspects PC-side USB adapter status, Apollo service/virtual display state, and Windows AMOLED settings.

### Full Auto Mode *(Opt-In ADB)*
Only when you explicitly enable **"Full Auto (ADB)"** does the app run local `adb.exe` commands pinned to your selected device serial (`-s <serial>`). If multiple ADB devices (e.g., phone + emulator) are connected, the app requires explicit device selection. Every command is visible in [src/Core/AdbClient.cs](src/Core/AdbClient.cs) and [scripts/connect.ps1](scripts/connect.ps1):
* **Read-only telemetry:** `getprop`, `wm size`, `dumpsys battery` (for 40 °C thermal alert), `settings get system screen_brightness`, `ip -4 addr show usb0/rndis0/ncm0`.
* **Connect / Disconnect:** `am start` (`PcView` / `AddComputerManually`), `am force-stop com.limelight.noir`, `uiautomator dump` + `input tap` (matched against your configured Apollo host and virtual display profile; pauses for manual tap if ambiguous).
* **AMOLED Safe Brightness (manual button):** `settings put system screen_brightness_mode 0` and `settings put system screen_brightness 97` (~38%).
* **Artemis APK install (only if missing):** `adb -s <serial> install -r downloads\artemis-*.apk`.

## 3. UAC Scope & LAN Stream Encryption
* **Daily usage requires zero Administrator privileges.**
* UAC is requested **only** when running **"Install & Stability Repair"** or **"Revert / Reset All Settings"** ([scripts/install.ps1](scripts/install.ps1)), to configure Apollo, target the selected USB tethering adapter, adjust USB Selective Suspend, or restore saved backups. Cancelling UAC leaves both machine and user (`HKCU`) settings untouched.
* **LAN Encryption (`lan_encryption_mode = 1`):** Apollo's `lan_encryption_mode = 1` enables LAN stream encryption **depending on client support** (encrypted when supported by the client such as modern Artemis/Moonlight; falls back if unsupported). Pass `-LegacyUnencrypted` to `install.ps1` (`lan_encryption_mode = 0`) only if an older Android client fails to connect.

## 4. CI Build Integrity & SHA-256 Verification
Unsigned open-source binaries can trigger Windows SmartScreen warnings. You have two ways to establish trust:
1. **Verify the official CI Release package:** Every release ZIP (`AndroidUsbDisplay-win-x64.zip`) and `AndroidUsbDisplay.exe` is built cleanly on Microsoft's `windows-latest` GitHub Actions runner ([.github/workflows/build.yml](.github/workflows/build.yml)), tested by extracting into a clean directory, and published alongside `SHA256SUMS.txt`. Verify your downloaded files match the published release hashes:
   ```powershell
   Get-FileHash .\AndroidUsbDisplay-win-x64.zip, .\AndroidUsbDisplay.exe -Algorithm SHA256
   ```
   > **Note on local builds:** Two separate compilations with .NET Framework `csc.exe` embed build timestamps and module version IDs (MVID), so a locally compiled `.exe` will **not** produce the exact same SHA-256 hash as the GitHub Actions artifact. `SHA256SUMS.txt` verifies download integrity against the official CI release.
2. **Build locally from source:** Inspect `src/` and run `.\build.ps1` (or `Start-AndroidUsbDisplay.bat`) to compile directly on your own machine using Windows' built-in `csc.exe`.

## 5. Stateful Revert
Click **"Revert / Reset All Settings"** in the app (or run `.\scripts\install.ps1 -RevertAll`) to restore saved pre-install settings from `%ProgramData%\AndroidUsbDisplay\install-backup.json` and `%LOCALAPPDATA%\AndroidUsbDisplay\user-backup.json`:
* Selected USB adapter IP/DHCP, default gateway, DNS, interface metrics, and network category
* Windows USB Selective Suspend and USB hub power-management flags
* Apollo `sunshine.conf` and `apps.json` originals
* Secondary display taskbar, screensaver, and `HKCU\...\Run\AndroidUsbDisplay` startup entry

---

## Reporting a Vulnerability
If you find a security issue, please open a private security advisory or GitHub issue on this repository.
