# Android USB Display v3.0

Herhangi bir **Android telefon veya tableti (Android 5.0 – 17+)** Windows 10/11 bilgisayarınız için **yalnızca USB kablosu üzerinden** çalışan, **gerçek 60/90/120 Hz**, **150 Mbps**, **%100 çevrimdışı (offline)**, **anında kapanan (HDMI gibi)** ve **AMOLED ekran korumalı** ikinci monitöre dönüştüren native Windows uygulaması.

Görüntü motoru olarak açık kaynak **Apollo (SudoMaker Virtual Display)** + **Artemis** altyapısını kullanır; üstüne sıfır siyah terminal penceresiyle çalışan, **~76 KB** boyutunda native **C# WPF Dark-Glass Masaüstü & Sistem Tepsisi (Tray)** uygulamasını ekler.

---

## Öne Çıkan Özellikler (v3.0)

* **Kendi Native Windows Uygulamamız (`AndroidUsbDisplay.exe` — ~76 KB):**
  * Sıfır dış bağımlılık, sıfır Electron şişkinliği, sıfır siyah komut penceresi.
  * Modern Windows 11 Dark-Glass arayüz + saat yanında canlı durumlu **Sistem Tepsisi (Tray)** ikonu.
  * Tek-örnek (`Mutex`) koruması ve **Otomatik Tak-Çıkar (HDMI Watchdog)** modu.
* **%100 Çevrimdışı (Offline-First):**
  * Uygulama çalışma zamanında **sıfır internet çağrısı** yapar (CDN, telemetri, bulut veya WebView yoktur).
  * Hem PC'de Wi-Fi kapalı hem telefonda Uçak Modu / Mobil Veri kapalıyken kablo üzerinden kesintisiz çalışır.
* **Gerçek HDMI Kablosu Gibi Anında Kapanma:**
  * `terminate-on-pause = true`, `dd_config_revert_on_disconnect = enabled`, `dd_config_revert_delay = 0` ve `ping_timeout = 2500 ms`.
  * **Anında Kapat** butonuna bastığınızda veya uygulamadan çıktığınızda sanal monitör **1–2 saniyede** tamamen kaldırılır; açık pencereler otomatik laptop ekranına geri döner (hayalet ekran kalmaz).
* **Kalıcı Sabit USB IP & Sıfır "Çevrimdışı" Sorunu:**
  * Windows USB RNDIS/NCM adaptörünü telefonun alt ağında **sabit `<alt-ağ>.200/24` (Ağ Geçidi YOK)** olarak kilitler — IP değişmez, `169.254` (APIPA) takılması olmaz, internet asla telefonun mobil verisine kaçmaz.
  * Telefon yeniden başlatıldığında veya farklı bir Android takıldığında alt ağ değişirse uygulama bunu canlı tespit edip tek tıkla düzeltir.
* **Canlı Donanım & AMOLED Sağlık Paneli:**
  * İkinci ekran çözünürlük/Hz/DPI, USB IP durumu, Android model/sürüm, canlı **pil yüzdesi & sıcaklık (°C)** ve ekran parlaklığı göstergesi.
  * Tek tıkla **AMOLED %38 Güvenli Parlaklık** (tüm Android markalarında çalışır) ve **2. Ekran Görev Çubuğu Gizle/Göster**.
* **Geniş Android Uyumluluğu (Android 5.0 – 17+):**
  * Samsung, Xiaomi, Pixel, OnePlus, Lenovo ve eski tabletlerle uyumludur; yeni cihazlarda donanımsal **HEVC 10-bit**, eski cihazlarda otomatik **H.264** çalışır.

---

## Mimari

```mermaid
flowchart TB
    subgraph APP["AndroidUsbDisplay.exe (Native C# WPF + Tray)"]
        UI["Dark-Glass Kontrol Paneli<br/>Canlı Telemetri · Tek Tık Aç/Kapat · AMOLED Koruma"]
        CORE["Native Çekirdek<br/>Win32 Display/DPI · USB Alt Ağ · Gizli ADB · HDMI Watchdog"]
        UI <--> CORE
    end

    subgraph ENGINE["Görüntü Motoru (%100 Yerel USB)"]
        APOLLO["Apollo (SudoVDA)<br/>1:1 Piksel · terminate-on-pause · 2.5s Timeout"]
        ARTEMIS["Artemis (Android 5.0-17+)<br/>120 FPS · 150 Mbps · HEVC/H.264"]
        APOLLO <== "Sabit USB IP (Ağ Geçidi YOK)" ==> ARTEMIS
    end

    CORE --> APOLLO
    CORE --> ARTEMIS
```

---

## Proje Yapısı

```text
android-usb-display/
├── Start-AndroidUsbDisplay.bat   # Tek tıkla derle (gerekirse) ve uygulamayı aç
├── build.ps1                     # Yerleşik Windows C# derleyicisiyle tek .exe üretir
├── src/
│   ├── Program.cs                # Tek-örnek (Mutex) & Per-Monitor DPI giriş noktası
│   ├── Core/
│   │   ├── Models.cs             # Canlı durum ve telemetri modelleri
│   │   ├── DisplayMonitor.cs     # Win32 ekran, Hz ve DPI okuyucu
│   │   ├── NetworkManager.cs     # RNDIS/NCM sabit IP, VPN & alt ağ denetçisi
│   │   ├── AdbClient.cs          # Gizli ADB istemcisi (Android 5.0-17+ uyumlu)
│   │   └── ApolloController.cs   # Apollo servisi, ayar denetimi & AMOLED taskbar
│   └── UI/
│       ├── MainWindow.cs         # Modern Windows 11 Dark-Glass WPF arayüzü
│       └── TrayManager.cs        # Sistem tepsisi ikonu ve hızlı menü
├── scripts/
│   ├── install.ps1               # Tek seferlik kurulum, USB güç & sabit IP onarımı
│   └── connect.ps1               # Komut satırı (CLI) bağlantı ve izleyici yedeği
├── LICENSE                       # MIT License
└── README.md
```

---

## Hızlı Başlangıç

1. **Uygulamayı Başlatın:**
   * [Releases](../../releases) sayfasından **`AndroidUsbDisplay.exe`** dosyasını indirin **veya** repoyu klonlayıp **`Start-AndroidUsbDisplay.bat`** dosyasına çift tıklayın (Windows yerleşik `csc.exe` ile 1 saniyede derleyip açar — ekstra SDK gerekmez).
2. **İlk Kurulum & Stabilite Onarımı (Tek Seferlik):**
   * Android cihazınızı veri destekli USB kablosuyla takıp **USB İnternet Paylaşımı (USB Tethering)** açın *(Wi-Fi Hotspot gerekmez)*.
   * Uygulama içinden **"Kurulum & Stabilite Onarımı"** butonuna tıklayın (UAC yalnızca bu adımda istenir).
   * Apollo + Artemis (`minSdk 21`) + bağımsız Google `adb.exe` otomatik hazırlanır, Sabit USB IP ve anında kapanma (`terminate-on-pause`) ayarlanır.
   * Açılan `https://localhost:47990` sayfasında bir kullanıcı adı/şifre oluşturun.
3. **Günlük Kullanım:**
   * Uygulamadan veya saat yanındaki **Tepsi İkonundan** **`▶ İkinci Monitörü Başlat`** / **`■ Anında Kapat`** tıklayın!
   * İlk bağlantıda Windows'ta **`Win + P` → Uzat (Extend)** seçin ve 2. ekran ölçeğini **`%150`–`%175`** yapın *(Windows bunu kalıcı olarak hatırlar)*.

---

## Önerilen Artemis Ayarları (Cihaz Segmentine Göre)

| Cihaz Türü | Çözünürlük | FPS | Bit Hızı | Tarifeli Ağ Bit Hızı |
| :--- | :--- | :--- | :--- | :--- |
| **Eski Android 5–8 Telefon / Tablet** | `720p` – `1080p` | `60 FPS` | `30 – 50 Mbps` | `50 Mbps` |
| **Orta Segment Android 9–14 (60/90 Hz)** | `Native` / `1080p` | `60` – `90 FPS` | `80 – 100 Mbps` | `100 Mbps` |
| **Modern 120 Hz+ AMOLED Telefon / Tablet** | `Native` (Tam Ekran) | `120 FPS` | `120 – 150 Mbps` | `150 Mbps` |

> [!NOTE]
> Artemis'te **"Video bitrate on metered networks"** değerini `0` bırakmayın (Android USB Tethering'i tarifeli ağ sayıp hızı 4'e böler). **"Use Virtual Display"** ve **"Sesleri bilgisayarda oynat"** seçeneklerini açık tutun.

---

## Lisans

Bu proje [MIT Lisansı](LICENSE) ile lisanslanmıştır.
