# Android USB Display

> 🇹🇷 **Türkçe dokümantasyon için:** [README.tr.md](README.tr.md)  
> 🔒 **Security, Zero-Telemetry & Reproducible Build Audit:** [SECURITY.md](SECURITY.md)

Turn any **Android phone or tablet (Android 5.0 – 17+)** into a native **60/90/120 Hz**, **150 Mbps**, **100% offline**, **HDMI-like instant-disconnect**, **AMOLED-safe** second monitor for Windows 10/11 — over a single USB cable.

Built as a lightweight **~80 KB native C# WPF Desktop & System Tray app** on top of the open-source **Apollo (SudoMaker Virtual Display)** + **Artemis** streaming engine.

---

## Why Android USB Display?

Most free Android-as-a-monitor apps rely on Wi-Fi, cap at 60 Hz, blur small text, hijack your laptop's internet over USB tethering, or leave phantom virtual displays stuck open after you unplug.

**Android USB Display v3.1** fixes all of those at the root:

* **Native 80 KB Windows 11 Dark-Glass App + System Tray:** Zero Electron bloat, zero runtime installs, zero flashing CMD windows, bilingual **EN / TR** UI (auto-detects OS language + instant toggle).
* **100% Offline-First:** Zero internet calls, zero cloud, zero telemetry. Works even with both PC and Android in Airplane Mode.
* **Safe Mode by Default (Zero ADB) + Opt-In Full Auto:**
  * **Safe Mode (Default):** Never launches `adb.exe` or touches your phone screen. Manages Static USB IP, Apollo 120 Hz Virtual Display, Instant Disconnect, and Windows AMOLED protection cleanly.
  * **Full Auto Mode (Opt-In):** Remembers your static USB IP (never re-types IP once synced), launches your monitor in 1 click or automatically on USB plug (**HDMI Watchdog**), reads live Android battery & temperature, and supports **Start silently in Tray with Windows**.
* **Instant HDMI-Like Disconnect (1–2s):** Configures Apollo `terminate-on-pause = true`, `dd_config_revert_on_disconnect = enabled`, `dd_config_revert_delay = 0`, and `ping_timeout = 2500 ms` — close Artemis or pull the USB cable and the virtual monitor vanishes automatically, returning all windows to your laptop.
* **Permanent Static USB IP (Zero "Offline" Drops & Zero Internet Hijack):** Locks the Windows USB RNDIS/NCM adapter to `<subnet>.200/24` with **NO Default Gateway** + `Metric = 9999` + `Private` profile, and disables Windows USB Selective Suspend.
* **AMOLED & Thermal Protection:** Hides Windows taskbar on the secondary screen, adds a 1-click **AMOLED 38% Safe Brightness** control, and alerts you via tray notification if device temperature reaches **40 °C**.
* **One-Click Full Revert:** Undo every Windows tweak (DHCP, USB power, taskbar, startup) in one click.

---

## Architecture

```mermaid
flowchart TB
    subgraph APP["AndroidUsbDisplay.exe (~80 KB Native WPF + Tray)"]
        UI["Dark-Glass UI (EN / TR)<br/>Safe Mode Default · Opt-In Full Auto · 40°C Thermal Guard"]
        CORE["Native C# Core<br/>Win32 Display/DPI · Static USB Subnet · Optional Hidden ADB"]
        UI <--> CORE
    end

    subgraph ENGINE["Local Streaming Engine (100% Offline USB Cable)"]
        APOLLO["Apollo (SudoVDA)<br/>1:1 Native Pixels · terminate-on-pause · 2.5s Timeout · Encrypted"]
        ARTEMIS["Artemis (Android 5.0–17+)<br/>Native Res · 60–120 FPS · 150 Mbps · HEVC / Auto H.264"]
        APOLLO <== "Static USB IP (No Gateway)" ==> ARTEMIS
    end

    CORE --> APOLLO
    CORE --> ARTEMIS
```

---

## Quick Start

### 1. Download Release ZIP or Build from Source
* Download **`AndroidUsbDisplay-win-x64.zip`** + **`SHA256SUMS.txt`** from **[GitHub Releases](../../releases)**, extract the full folder, and run **`AndroidUsbDisplay.exe`** *(keep `scripts/` next to the `.exe`)*, **OR**
* Clone this repo and double-click **`Start-AndroidUsbDisplay.bat`** — it compiles `AndroidUsbDisplay.exe` locally using Windows' built-in C# compiler (`csc.exe`, zero SDK required).

### 2. One-Time Setup & Optimization
1. Connect your Android device with a data-capable USB cable and enable **USB Tethering** *(no Wi-Fi Hotspot needed; works with mobile data off)*.
2. Click **"Install & Stability Repair"** in the app *(the only step that asks for UAC)*.
   * Automatically fetches official **Apollo**, **Artemis (`minSdk 21`)**, and standalone Google **ADB** if missing.
   * Keep **Virtual Display Driver (SudoVDA)** checked during Apollo setup.
   * Locks your USB adapter to a permanent Static IP (no gateway), disables USB sleep, configures encrypted 1:1 instant-disconnect Apollo settings, and hides the 2nd-screen taskbar.
3. Create your local username/password at `https://localhost:47990`.

### 3. Pair & Enjoy 120 Hz
1. Pair your Android device once in Artemis (enter the 4-digit PIN at `https://localhost:47990/pin`).
2. On first connect, press **`Win + P` → Extend** and set **Display 2 Scale to `150%`–`175%`** in Windows Display Settings *(Windows remembers both permanently)*.
3. *(Optional)* Toggle **"Full Auto (ADB)"**, **"Plug & Play (HDMI Watchdog)"**, and **"Start silently in System Tray with Windows"** for true zero-click HDMI plug-and-play!

---

## Recommended Artemis Settings by Device Tier

| Android Device Tier | Resolution | Frame Rate | Bitrate | Metered Network Bitrate |
| :--- | :--- | :--- | :--- | :--- |
| **Older Android 5–8 Phone / Tablet** | `720p` – `1080p` | `60 FPS` | `30 – 50 Mbps` | `50 Mbps` |
| **Mid-Range Android 9–14 (60/90 Hz)** | `Native` / `1080p` | `60` – `90 FPS` | `80 – 100 Mbps` | `100 Mbps` |
| **Modern 120 Hz+ AMOLED Phone / Tablet** | `Native (Full Screen)` | `120 FPS` | `120 – 150 Mbps` | `150 Mbps` |

> [!TIP]
> Do **not** leave *"Video bitrate on metered networks"* at `0` in Artemis (Android treats USB Tethering as metered and quarters your bitrate). Keep **"Use Virtual Display"** and **"Play audio on PC"** enabled.

---

## Project Structure

```text
android-usb-display/
├── .github/workflows/build.yml   # Reproducible GitHub Actions CI + SHA256SUMS.txt
├── Start-AndroidUsbDisplay.bat   # Auto-build (if needed) and launch silently
├── build.ps1                     # Zero-SDK native C# compiler script
├── src/
│   ├── Program.cs                # Single-instance Mutex, Per-Monitor DPI, --minimized
│   ├── Core/
│   │   ├── AppSettings.cs        # Local INI persistence & HKCU Windows startup
│   │   ├── Strings.cs            # Bilingual EN / TR localization
│   │   ├── Models.cs             # Telemetry & health snapshots
│   │   ├── DisplayMonitor.cs     # Win32 display resolution, Hz & DPI inspector
│   │   ├── NetworkManager.cs     # Universal RNDIS / USB NCM & VPN detector
│   │   ├── AdbClient.cs          # Opt-in hidden ADB client (Android 5.0-17+)
│   │   └── ApolloController.cs   # Apollo service, AMOLED taskbar & Revert launcher
│   └── UI/
│       ├── MainWindow.cs         # Modern Windows 11 Dark-Glass WPF window
│       └── TrayManager.cs        # System tray icon, bilingual menu & thermal alerts
├── scripts/
│   ├── install.ps1               # Elevated setup, Static IP, USB power & -RevertAll
│   └── connect.ps1               # CLI auto-connector & watchdog fallback
├── SECURITY.md                   # Full transparency & zero-telemetry audit
├── README.tr.md                  # Turkish documentation
└── LICENSE                       # MIT License
```

---

## License

MIT License — see [LICENSE](LICENSE).
