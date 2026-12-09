# Android USB Display

Herhangi bir **Android telefon veya tableti (Android 5.0 – 17+)** Windows 10/11 bilgisayarınız için **yalnızca USB kablosu üzerinden** çalışan, **gerçek 60/90/120 Hz**, **150 Mbps**, **%100 internetsiz (offline)** ve **AMOLED ekran korumalı** profesyonel ikinci monitöre dönüştüren otomasyon aracı.

Wi-Fi tabanlı ve 60 Hz'e sıkışan kararsız ekran yansıtma uygulamalarının yerine **Apollo (SudoMaker Virtual Display Driver)** + **Artemis** altyapısını **USB Tethering (RNDIS / NCM)** kablolu yerel tüneliyle birleştirir.

---

## Özellikler

* **Sadece Kablolu & %100 Offline:** Wi-Fi veya internet bağımlılığı yoktur; telefonun mobil verisini tüketmez (`InterfaceMetric = 9999` ile bilgisayar interneti her zaman Wi-Fi/Ethernet üzerinde kalır).
* **Gerçek 120 Hz & 1:1 Piksel Keskinliği:** Sanal monitör cihazın doğal çözünürlüğünü ve yenileme hızını (60/90/120/144 Hz) birebir (`scale-factor: 100`) eşler; sıkıştırma bulanıklığı oluşturmaz.
* **Geniş Android Uyumluluğu (Android 5.0 – 17+):** Samsung, Xiaomi, Pixel, OnePlus, Lenovo ve eski/yeni tüm tabletlerle uyumludur. Modern cihazlarda donanımsal **10-bit HEVC**, eski cihazlarda otomatik **H.264** kullanır.
* **Otomatik Sabit USB IP & Sıfır Kopma:**
  * Windows USB adaptörünü otomatik olarak telefonun alt ağında **kalıcı sabit IP'ye (`<alt-ağ>.200/24`, Ağ Geçidi YOK)** kilitler. Böylece kabloyu her takışta IP değişmez, `169.254` (APIPA) takılması olmaz, Artemis her zaman anında **Çevrimiçi** görünür ve Windows interneti asla mobil veriye geçemez.
  * Windows **USB Seçmeli Askıya Alma (USB Selective Suspend)** ve USB hub güç tasarrufunu kapatarak `0 bps` kopmalarını önler.
  * `FEC %20` hata düzeltme, `10s` zaman aşımı ve `ApolloService` 2 saniyelik otomatik kurtarma tanımlar.
* **AMOLED & Pil Koruması:** İkinci ekranda sabit Windows görev çubuğunu gizler, 10 dk siyah ekran koruyucu aktif eder ve Samsung/Android tarafı için otomatik parlaklık/şarj sınırı rehberi sunar.

---

## Mimari

```mermaid
flowchart LR
    subgraph PC["Windows 10/11 PC"]
        VDA["Apollo Sanal Monitör<br/>Doğal 1:1 Çözünürlük @ 60-120 Hz"]
        ENC["Donanımsal Kodlayıcı<br/>NVENC / Intel QuickSync / AMD AMF"]
        NET["USB RNDIS / NCM Adaptörü<br/>Metric: 9999 + Private (mDNS)"]
        VDA --> ENC --> NET
    end

    USB["USB Veri Kablosu<br/>Yerel UDP/TCP Tüneli (Offline)"]

    subgraph AND["Android 5.0 - 17+ (Telefon / Tablet)"]
        TETH["USB İnternet Paylaşımı<br/>(Mobil Veri Harcamaz)"]
        ART["Artemis İstemcisi<br/>Native Çözünürlük / 120 FPS / 150 Mbps"]
        TETH --> ART
    end

    NET <--> USB <--> TETH
```

---

## Proje Yapısı

```text
android-usb-display/
├── 1-Install-and-Optimize.bat   # Tek seferlik tam kurulum + USB/Apollo optimizasyonu
├── 2-Connect-Monitor.bat        # Günlük tek tıkla kablolu bağlanma (UAC gerektirmez)
├── 3-Auto-Watch.bat             # İsteğe bağlı tak-çalıştır arka plan izleyicisi
├── scripts/
│   ├── install.ps1              # Birleştirilmiş kurulum, USB güç & AMOLED koruma motoru
│   └── connect.ps1              # Evrensel Android 5.0-17+ bağlayıcı, APIPA onarıcı & watchdog
└── README.md
```

---

## Hızlı Başlangıç

### 1. Tek Seferlik Kurulum (PC)
1. Android cihazınızı veri destekli bir USB kablosuyla PC'ye bağlayıp **USB İnternet Paylaşımı (USB Tethering)** anahtarını açın *(sonradan da açabilirsiniz)*.
2. **`1-Install-and-Optimize.bat`** dosyasına çift tıklayıp Yönetici (UAC) onayı verin.
   * Resmi **Apollo** (Windows), **Artemis** (Android 5.0+) ve sistemde yoksa resmi Google **ADB (`platform-tools`)** paketini otomatik indirir.
   * Apollo kurulumu açıldığında **Virtual Display Driver (SudoVDA)** işaretli olarak kurun.
   * Kurulum bitince USB güç tasarrufu, `Metric: 9999`, `Private (mDNS)`, Apollo kararlılık profili ve Windows AMOLED görev çubuğu koruması otomatik uygulanır.
3. Açılan **Apollo Web Arayüzünde** (`https://localhost:47990`) bir kullanıcı adı ve şifre oluşturun.

### 2. Android Cihaz Hazırlığı
1. Android cihazınızda **Geliştirici Seçenekleri → USB Hata Ayıklama (ADB)** açın *(opsiyonel; açıksa `2-Connect-Monitor.bat` Artemis'i otomatik kurar ve IP'yi elle girmeden bağlar)*.
2. Veri aktarımı destekleyen bir USB kablosuyla bilgisayara bağlayın.
3. Cihazda **USB İnternet Paylaşımı (USB Tethering)** anahtarını açın *(Wi-Fi Hotspot açmanıza gerek yoktur; mobil veri kapalıyken de çalışır)*.

### 3. Bağlan & İlk Eşleştirme
1. **`2-Connect-Monitor.bat`** dosyasına çift tıklayın (Yönetici izni istemez).
   * Cihazda Artemis kurulu değilse otomatik kurulur.
   * İlk bağlantıda ekranda **4 haneli PIN** gösterilir ve `https://localhost:47990/pin` sayfası açılır — PIN'i girip onaylayın.
2. İlk kez bağlandığınızda Windows'ta **`Win + P` → Uzat (Extend)** seçin *(Windows bu ayarı kalıcı olarak hatırlar)*.

---

## Önerilen Artemis & Netlik Ayarları

Küçük telefon/tablet ekranlarında jilet gibi net metin ve maksimum akıcılık için:

| Ayar | Önerilen Değer | Açıklama |
| :--- | :--- | :--- |
| **Video Çözünürlüğü** | `Yerel tam ekran` *(Native)* | 1:1 doğal piksel eşleşmesi (bulanıklık sıfır) |
| **Kare Hızı (FPS)** | `120 FPS` *(veya ekranınızın maksimum Hz'i)* | Panelin tam yenileme hızını kullanır |
| **Video Bit Hızı** | `120 – 150 Mbps` | USB kablo üzerinden sıfır sıkıştırma izi |
| **Tarifeli Ağ Bit Hızı** | `150 Mbps` *(0 bırakmayın!)* | Android USB Tethering'i tarifeli ağ sayıp hızı 4'e bölmesini engeller |
| **Use Virtual Display** | `Açık` | Otomatik bağımsız ikinci monitör açar |
| **Sesleri bilgisayarda oynat** | `Açık` | Bilgisayar hoparlör/kulaklığı kesilmez |
| **Windows 2. Ekran Ölçeği** | `%150` – `%175` | *Ayarlar → Sistem → Ekran → 2. Ekran* üzerinden gerçek HiDPI netliği |

#### Cihaz Segmentine Göre Hızlı Profil
| Cihaz Türü | Çözünürlük | FPS | Bit Hızı | Codec |
| :--- | :--- | :--- | :--- | :--- |
| **Eski Android 5–8 Telefon / Tablet** | `720p` – `1080p` | `60 FPS` | `30 – 50 Mbps` | Otomatik (H.264) |
| **Orta Segment Android 9–14 (60/90 Hz)** | `Native` / `1080p` | `60` – `90 FPS` | `80 – 100 Mbps` | HEVC (H.265) |
| **Modern 120 Hz+ AMOLED Telefon / Tablet** | `Native` (Tam Ekran) | `120 FPS` | `120 – 150 Mbps` | HEVC 10-bit |

---

## AMOLED Ekran & Pil Koruması

* **Windows Tarafı (Otomatik):** `1-Install-and-Optimize.bat` ikinci ekranda sabit görev çubuğunu gizler ve 10 dk boşta kalınca siyah ekran koruyucu ayarlar. Geri almak için:
  ```powershell
  .\scripts\install.ps1 -RestoreTaskbar
  ```
* **Android / Samsung Tarafı (Önerilen Rutin):**
  * *Ayarlar → Modlar ve Rutinler → `+`*
  * **Eğer:** Uygulama açıldı → `Artemis`
  * **O zaman:** **Pil Koruması → Maksimum (%80–%85)** + **Parlaklık → %35–%40** (Otomatik parlaklık kapalı).

---

## İleri Düzey Komutlar

```powershell
# Sadece bağlantı, IP ve servis durumunu gör
.\scripts\connect.ps1 -StatusOnly

# Belirli bir GPU kodlayıcısı zorla (varsayılan: auto)
.\scripts\install.ps1 -Encoder quicksync   # veya nvenc / amdvce

# Sabit USB IP yerine DHCP'ye geri dönmek isterseniz
.\scripts\install.ps1 -UseDhcp

# Kabloyu her taktığında otomatik bağlanan izleyiciyi başlat
.\3-Auto-Watch.bat
```

## Sorun Giderme

* **VPN kullanırken bağlanmıyor:** VPN uygulamanızda **"Yerel ağ cihazlarına izin ver (Allow local network access)"** seçeneğini açın.
* **İnternet telefonun mobil verisine geçti:** `1-Install-and-Optimize.bat` dosyasını telefon USB Tethering açıkken bir kez çalıştırın (`Metric = 9999` kalıcı kaydedilir).
* **Çevrimdışı / `169.254` hatası:** `2-Connect-Monitor.bat` bunu otomatik onarır; ADB kapalıysa telefonda **USB İnternet Paylaşımı**nı bir kez kapatıp açın.
