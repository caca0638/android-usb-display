# Android USB Display (Türkçe Rehber)

> 🇬🇧 **English documentation:** [README.md](README.md)  
> 🔒 **Güvenlik, Çevrimdışı Çalışma & SHA-256 Doğrulama:** [SECURITY.md](SECURITY.md)

**Android telefon veya tabletinizi (Android 5.0 – 17+)** Windows 10/11 bilgisayarınız için yalnızca USB kablosu üzerinden çalışan, **çalışma zamanında %100 çevrimdışı**, uygun donanım ve ayarlarla **120 Hz'e ve 150 Mbps'e kadar** destekleyen, **AMOLED ekran korumalı** ve **durum kayıtlı kurulum/geri alma** özellikli ikinci monitöre dönüştüren native Windows uygulaması.

Görüntü motoru olarak açık kaynak **Apollo (SudoMaker Virtual Display)** + **Artemis** altyapısını kullanır; üstüne sıfır siyah terminal penceresiyle çalışan, **~130 KB** boyutunda native **C# WPF Masaüstü & Sistem Tepsisi (Tray)** uygulamasını ekler.

---

## Öne Çıkan Özellikler

* **Native Windows 11 Dark-Glass Uygulama + Sistem Tepsisi:** Sıfır Electron şişkinliği, sıfır ek çalışma zamanı kurulumu, anlık **TR | EN** dil geçişi.
* **Çalışma Zamanında %100 Çevrimdışı:** `AndroidUsbDisplay.exe` içinde harici URL, bulut veya telemetri çağrısı yoktur. Hem PC hem telefon Uçak Modundayken kablo üzerinden çalışır.
* **Varsayılan Güvenli Mod (Sıfır ADB) + İsteğe Bağlı ADB Otomasyonu:**
  * **Güvenli Mod (Varsayılan):** `adb.exe` hiç başlatılmaz, telefon ekranına dokunulmaz. PC tarafındaki USB adaptör, Apollo sanal ekran ve Windows AMOLED ayarlarını yönetirken Artemis'i elle açarsınız.
  * **Tam Otomatik Mod (İsteğe Bağlı):** Hedef telefonu ADB seri numarasıyla (`-s <serial>`) sabitler; birden fazla cihaz (ör. telefon + Android emülatör) bağlıysa açık seçim ister. Apollo'daki kayıtlı host ve sanal ekran profilini eşleştirir; Artemis kartları belirsizse kör tıklamak yerine neyi seçmeniz gerektiğini gösterir, `LastSyncedIp` değerini yalnızca gerçek oturum doğrulandıktan sonra kaydeder ve Watchdog hatalarından sonra kontrollü bekleme ile yeniden dener.
* **Fiziksel Monitör Ayrımı:** Diğer fiziksel monitörler arayüzde bilgi amaçlı gösterilebilir; Başlat/Durdur ve Watchdog kararları yalnızca Apollo'nun `SudoMaker` sanal ekranına ve doğrulanmış oturuma göre verilir.
* **Hızlı Sanal Ekran Kapanması:** Apollo'da `terminate-on-pause = true`, `dd_config_revert_on_disconnect = enabled`, `dd_config_revert_delay = 0` ve `ping_timeout = 2500 ms` ayarlarını uygular. Artemis kapatıldığında/duraklatıldığında sanal ekran hızla kalkar; kablo yayın sırasında çekilirse Apollo `2.5 sn` ping zaman aşımı sonrasında sanal ekranı kaldırıp pencereleri ana ekrana döndürür.
* **Tek Adaptörlü Durum Kayıtlı Kurulum & Geri Alma:** Yalnızca seçilen Android USB tethering adaptörünü hedef alır (`<alt-ağ>.200/24`, ağ geçidi yok, `Metric = 9999`, `Private` veya `-UseDhcp`), Apollo yapılandırmasında yalnızca ilgili anahtarları güncelleyip mevcut ayarlarınızı korur ve değişiklik öncesi ilk durumları yedekleyerek **"Ayarları Geri Al / Sıfırla"** ile eski haline döndürür.
* **AMOLED & 40 °C Termal Koruma:** İkinci ekranda sabit görev çubuğunu gizler (geri almada eski ayara döner), isteğe bağlı ADB modunda tek tık **AMOLED %38 Parlaklık** sunar ve cihaz sıcaklığı **40 °C** üzerine çıkarsa tepsiden uyarır.

---

## Hızlı Başlangıç

1. **Release ZIP Paketini İndirin veya Kaynaktan Derleyin:**
   * **[GitHub Releases](../../releases)** sayfasından **`AndroidUsbDisplay-win-x64.zip`** ve **`SHA256SUMS.txt`** dosyalarını indirin, ZIP arşivinin tamamını bir klasöre çıkarın *(`scripts/` klasörü `AndroidUsbDisplay.exe` yanında kalmalıdır)* ve **`AndroidUsbDisplay.exe`** dosyasını çalıştırın, **VEYA**
   * Repoyu klonlayıp **`Start-AndroidUsbDisplay.bat`** dosyasına çift tıklayın (Windows'un yerleşik `csc.exe` derleyicisiyle kaynaktan derler).
2. **Tek Seferlik Kurulum & Stabilite Onarımı:**
   * Android cihazınızı veri destekli USB kablosuyla bağlayıp **USB İnternet Paylaşımı (USB Tethering)** açın *(Wi-Fi Hotspot gerekmez; mobil veri kapalıyken de çalışır)*.
   * Uygulama içinden **"Kurulum & Stabilite Onarımı"** butonuna tıklayın *(UAC yalnızca kurulum ve geri alma sırasında istenir)*.
   * Apollo kurulumunda **Virtual Display Driver (SudoVDA)** işaretli kalsın.
   * Açılan `https://localhost:47990` sayfasında yerel kullanıcı adı/şifre oluşturun.
3. **Eşleştir & Bağlan:**
   * İlk seferde Artemis'te cihazı eşleştirin (`https://localhost:47990/pin`).
   * İlk bağlantıda **`Win + P` → Uzat (Extend)** seçin ve Windows Ekran Ayarları'ndan 2. ekran ölçeğini (ör. `%150`–`%175`) ayarlayın.
   * *(İsteğe bağlı)* **"Tam Otomatik (ADB)"** seçeneğini açabilir, birden fazla ADB cihazı varsa hedef telefonu seçip sabitleyebilir ve **"Otomatik Tak-Çıkar"** veya **"Windows açılışında tepside başlat"** seçeneklerini etkinleştirebilirsiniz.

---

## Donanıma Bağlı Ayarlar ve Test Ortamı

Ulaşılabilen yenileme hızı (`60` / `90` / `120 Hz`'e kadar) ve bit hızı (`150 Mbps`'e kadar) telefon ekranının yenileme hızına, USB kablo/denetleyici bant genişliğine, PC GPU kodlayıcısına ve Artemis ayarlarına bağlı üst sınırlardır:

| Cihaz Sınıfı | Çözünürlük | FPS Üst Sınırı | Bit Hızı Üst Sınırı | Tarifeli Ağ Bit Hızı |
| :--- | :--- | :--- | :--- | :--- |
| **Eski Android 5–8 Telefon / Tablet** | `720p` – `1080p` | `60 FPS` | `30 – 50 Mbps` | `50 Mbps` |
| **Orta Segment Android 9–14 (60/90 Hz)** | `Native` / `1080p` | `60` – `90 FPS` | `80 – 100 Mbps` | `100 Mbps` |
| **120 Hz+ AMOLED Telefon / Tablet** | `Yerel Tam Ekran` | `120 FPS`'e kadar | `150 Mbps`'e kadar | `150 Mbps`'e kadar |

> [!TIP]
> Artemis'te **"Video bitrate on metered networks"** değerini `0` bırakmayın (Android, USB Tethering bağlantısını tarifeli ağ sayarak bit hızını düşürebilir). **"Use Virtual Display"** ve **"Sesleri bilgisayarda oynat"** seçeneklerini açık tutun.

**Ölçülen Test Ortamı:**
* **İşletim Sistemi & Donanım:** Windows 11 Pro (`10.0.26300`, Derleme `26300`) + 120 Hz AMOLED Android 17 (API 37) telefon, USB RNDIS bağlantısı.
* **Gözlemlenen Sanal Ekran Modu:** `1920×1080 @ 144 Hz` dahili ekran yanında Apollo SudoMaker VDA üzerinde `2340×1080 @ 120 Hz`.
* **Kopma Koşulları:** `terminate-on-pause = true`, `dd_config_revert_delay = 0` ve `ping_timeout = 2500 ms` yapılandırması ile Artemis kapatıldığında sanal ekran hemen sonlandırılır; kablo yayın sırasında çekildiğinde `2.5 sn` ping zaman aşımı ve Windows ekran kaldırma süresi sonrasında kapanır.

---

## Lisans

MIT Lisansı — detaylar için [LICENSE](LICENSE).
