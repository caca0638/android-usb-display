# Security & Privacy Policy / Güvenlik ve Gizlilik

> **TL;DR:** `AndroidUsbDisplay.exe` is **100% open-source, 100% offline at runtime, collects zero telemetry, and does not touch your phone unless you explicitly enable opt-in ADB mode.**

---

## 1. Zero Runtime Network / Internet Calls
* `AndroidUsbDisplay.exe` contains **zero** `HttpClient`, `WebClient`, `WebRequest`, analytics, telemetry, or external URL calls.
* The only URL referenced in `src/` is your own local Apollo web panel (`https://localhost:47990`).
* Everything works **100% offline** over the physical USB cable — even with Windows Airplane Mode + Android Airplane Mode enabled.

## 2. Two Clear Operating Modes (Safe Mode by Default)

### Safe Mode *(Default — Zero ADB)*
* When you first open `AndroidUsbDisplay.exe`, **Full Auto (ADB) is OFF by default**.
* In Safe Mode, **zero `adb.exe` processes are ever launched**.
* The app only manages PC-side status, Static USB IP (`<subnet>.200/24` with no gateway), Apollo Instant Disconnect (`terminate-on-pause = true`), and Windows AMOLED taskbar protection. You simply tap Artemis on your Android device yourself.

### Full Auto Mode *(Opt-In ADB)*
Only when you explicitly toggle **"Full Auto (ADB)"** ON does the app invoke local `adb.exe` over USB for convenience. Every command it uses is completely transparent in [src/Core/AdbClient.cs](src/Core/AdbClient.cs):
* **Read-only telemetry:** `getprop` (model/Android version), `wm size`, `dumpsys battery` (level & °C temperature for 40 °C thermal alert), `settings get system screen_brightness`, `ip -4 addr show usb0/rndis0/ncm0` (for subnet mismatch check).
* **Connect / Disconnect:** `am start` (`PcView` or `AddComputerManually`), `am force-stop com.limelight.noir` (instant disconnect), `uiautomator dump` + `input tap` (to launch your Virtual Display card without touching your phone).
* **AMOLED Safe Brightness (manual button):** `settings put system screen_brightness_mode 0` + `settings put system screen_brightness 97` (~38%).
* **Auto-Install Artemis (only if missing):** `adb install -r downloads\artemis-*.apk` from the official `ClassicOldSong/moonlight-android` release.

## 3. Why UAC (Administrator) Is Only Requested During Setup / Revert
* **Daily usage requires ZERO UAC / Administrator privileges.**
* UAC is requested **only** when you explicitly click **"Install & Stability Repair"** or **"Revert / Reset All Settings"**, because Windows requires Administrator permission to:
  1. Install Apollo's `SudoMaker Virtual Display Driver` and configure `ApolloService` auto-recovery,
  2. Set the USB RNDIS/NCM adapter to a permanent Static IP (`No Gateway`, `Metric = 9999`, `Private`) so Windows never routes internet through your phone,
  3. Disable Windows USB Selective Suspend to prevent `0 bps` disconnects.
* The entire elevated script is plain, auditable PowerShell in [scripts/install.ps1](scripts/install.ps1).
* Stream encryption defaults to **enabled (`lan_encryption_mode = 1`)**.

## 4. Reproducible Builds & SHA-256 Verification
Because unsigned open-source `.exe` files can trigger Windows SmartScreen warnings, you have two ways to verify every binary:
1. **Verify via GitHub Actions:** Every release `.exe` is compiled cleanly on Microsoft's `windows-latest` GitHub Actions runner ([.github/workflows/build.yml](.github/workflows/build.yml)) and published alongside `SHA256SUMS.txt`. Check locally with:
   ```powershell
   Get-FileHash .\AndroidUsbDisplay.exe -Algorithm SHA256
   ```
2. **Build Yourself in 1 Second:** Inspect `src/` and run `.\build.ps1` (or `Start-AndroidUsbDisplay.bat`) — it compiles using Windows' built-in C# compiler (`csc.exe`) with zero external dependencies.

## 5. One-Click Complete Reversal
Click **"Revert / Reset All Settings"** inside the app (or run `.\scripts\install.ps1 -RevertAll`) at any time to restore:
* USB adapter back to DHCP + Automatic Metric
* Windows USB Selective Suspend back to Enabled
* Secondary display taskbar back to Visible
* Windows Startup (`HKCU\...\Run\AndroidUsbDisplay`) removed

---

## Reporting a Vulnerability
If you discover a security concern, please open a private security advisory or GitHub issue on this repository.
