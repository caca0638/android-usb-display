# Android USB Display (Türkçe Rehber)

> 🇬🇧 **English documentation:** [README.md](README.md)  
> 🔒 **Güvenlik, Sıfır Telemetri & Doğrulanabilir Derleme:** [SECURITY.md](SECURITY.md)

Herhangi bir **Android telefon veya tableti (Android 5.0 – 17+)** Windows 10/11 bilgisayarınız için **yalnızca USB kablosu üzerinden** çalışan, **gerçek 60/90/120 Hz**, **150 Mbps**, **%100 çevrimdışı (offline)**, **HDMI kablosu gibi anında kapanan** ve **AMOLED ekran korumalı** ikinci monitöre dönüştüren native Windows uygulaması.

Görüntü motoru olarak açık kaynak **Apollo (SudoMaker Virtual Display)** + **Artemis** altyapısını kullanır; üstüne sıfır siyah terminal penceresiyle çalışan, **~80 KB** boyutunda native **C# WPF Dark-Glass Masaüstü & Sistem Tepsisi (Tray)** uygulamasını ekler.

---

## Öne Çıkan Özellikler (v3.1)

* **Native Windows 11 Dark-Glass Uygulama (~80 KB):** Sıfır dış kurulum, sıfır Electron şişkinliği, sıfır siyah CMD penceresi, **TR | EN** anlık dil geçişi.
* **%100 Çevrimdışı (Offline-First):** Çalışma zamanında sıfır internet bağlantısı ve sıfır telemetri. Hem laptop hem telefon Uçak Modundayken bile kablo üzerinden kesintisiz çalışır.
* **Varsayılan Güvenli Mod (Sıfır ADB) + İsteğe Bağlı Tam Otomatik:**
  * **Güvenli Mod (Varsayılan):** `adb.exe` hiç başlatılmaz, telefon ekranına hiç dokunulmaz. PC tarafında Sabit USB IP, 120 Hz Apollo, Anında Kapatma ve Windows AMOLED koruması çalışır.
  * **Tam Otomatik Mod (İsteğe Bağlı):** Sabit IP değişmediyse telefonda IP yazma ekranını **bir daha hiç açmadan** direkt bağlanır; **Otomatik Tak-Çıkar (HDMI Watchdog)** ve **Windows açılışında tepside sessizce başlat** destekler.
* **Gerçek HDMI Gibi Anında Kapanma (1–2 sn):** `terminate-on-pause = true`, `dd_config_revert_on_disconnect = enabled`, `dd_config_revert_delay = 0` ve `ping_timeout = 2500 ms` ile uygulamadan çıktığınızda veya USB kabloyu çektiğinizde sanal monitör anında kaldırılır, pencereler laptopa geri döner.
* **Kalıcı Sabit USB IP (Sıfır Çevrimdışı Hatası & Wi-Fi Koruması):** USB RNDIS/NCM adaptörünü **Ağ Geçidi OLMADAN** `<alt-ağ>.200/24` + `Metric = 9999` + `Private` profiline kilitler ve Windows USB Seçmeli Askıya Almayı kapatır.
* **AMOLED & 40 °C Termal Koruma:** 2. ekranda sabit görev çubuğunu gizler, tek tık **AMOLED %38 Parlaklık** sunar ve cihaz sıcaklığı **40 °C** üzerine çıkarsa tepsiden nazik uyarı verir.
* **Tek Tıkla Ayarları Geri Al / Sıfırla:** Deneyen herkes tek tıkla tüm Windows ayarlarını (DHCP, USB gücü, görev çubuğu, başlangıç kaydı) eski haline döndürebilir.

---

## Hızlı Başlangıç

1. **Release ZIP Paketini İndirin veya Kaynaktan Derleyin:**
   * **[GitHub Releases](../../releases)** sayfasından **`AndroidUsbDisplay-win-x64.zip`** + **`SHA256SUMS.txt`** dosyalarını indirin, ZIP'i tam olarak bir klasöre çıkarın ve **`AndroidUsbDisplay.exe`** dosyasını çalıştırın *(`scripts/` klasörü `.exe`'nin yanında kalmalıdır)*, **VEYA**
   * Repoyu klonlayıp **`Start-AndroidUsbDisplay.bat`** dosyasına çift tıklayın (Windows yerleşik `csc.exe` ile kaynaktan derler).
2. **Tek Seferlik Kurulum & Stabilite Onarımı:**
   * Android cihazınızı veri destekli USB kablosuyla takıp **USB İnternet Paylaşımı (USB Tethering)** açın *(Wi-Fi Hotspot gerekmez)*.
   * Uygulama içinden **"Kurulum & Stabilite Onarımı"** butonuna tıklayın *(UAC yalnızca bu adımda istenir)*.
   * Apollo kurulumunda **Virtual Display Driver (SudoVDA)** işaretli kalsın.
   * Açılan `https://localhost:47990` sayfasında yerel kullanıcı adı/şifre oluşturun.
3. **Eşleştir & Kullan:**
   * İlk seferde Artemis'te cihazı eşleştirin (`https://localhost:47990/pin`).
   * İlk bağlantıda **`Win + P` → Uzat (Extend)** seçin ve Windows Ekran Ayarları'ndan 2. ekran ölçeğini **`%150`–`%175`** yapın *(kalıcı kaydedilir)*.
   * *(İsteğe bağlı)* Sıfır-tık deneyim için **"Tam Otomatik (ADB)"**, **"Otomatik Tak-Çıkar"** ve **"Windows açılışında tepside başlat"** anahtarlarını açabilirsiniz.

---

## Cihaza Göre Önerilen Artemis Ayarları

| Cihaz Türü | Çözünürlük | FPS | Bit Hızı | Tarifeli Ağ Bit Hızı |
| :--- | :--- | :--- | :--- | :--- |
| **Eski Android 5–8 Telefon / Tablet** | `720p` – `1080p` | `60 FPS` | `30 – 50 Mbps` | `50 Mbps` |
| **Orta Segment Android 9–14 (60/90 Hz)** | `Native` / `1080p` | `60` – `90 FPS` | `80 – 100 Mbps` | `100 Mbps` |
| **Modern 120 Hz+ AMOLED Telefon / Tablet** | `Yerel Tam Ekran` | `120 FPS` | `120 – 150 Mbps` | `150 Mbps` |

> [!TIP]
> Artemis'te **"Video bitrate on metered networks"** değerini `0` bırakmayın (Android USB Tethering'i tarifeli ağ sayıp hızı 4'e böler). **"Use Virtual Display"** ve **"Sesleri bilgisayarda oynat"** seçeneklerini açık tutun.

---

## Lisans

MIT Lisansı — detaylar için [LICENSE](LICENSE).
