using System;
using System.Collections.Generic;
using System.Globalization;

namespace AndroidUsbDisplay.Core
{
    public static class Strings
    {
        public static string CurrentLang { get; private set; }

        private static readonly Dictionary<string, string> Tr = new Dictionary<string, string>
        {
            { "subtitle", "120 Hz Kablolu Sanal Monitör  ·  %100 Çevrimdışı" },
            { "status_checking", "Kontrol..." },
            { "status_connected_fmt", "BAĞLI · {0} Hz" },
            { "status_apollo_off", "APOLLO KAPALI" },
            { "status_ready", "HAZIR" },
            { "status_waiting", "KABLO BEKLENİYOR" },
            { "tip_minimize", "Tepsiye Küçült" },
            { "tip_close", "Tepsiye Küçült (Çıkış için tepsiye sağ tıkla)" },
            { "hero_start", "▶   İkinci Monitörü Başlat" },
            { "hero_start_safe", "▶   Bağlantı Bilgilerini Kopyala" },
            { "hero_start_sub_ip", "Kablolu IP: {0}{1}" },
            { "hero_start_sub_safe", "Güvenli Mod (ADB kapalı) · Telefonda Artemis'e dokunun" },
            { "hero_start_sub_wait", "USB kablo + USB İnternet Paylaşımı ile başlat" },
            { "hero_stop", "■   Anında Kapat (HDMI Kes)" },
            { "hero_stop_sub", "Sanal ekran 1-2 saniyede kaldırılır, pencereler laptopa döner" },
            { "hero_stopping", "Kapatılıyor..." },
            { "hero_stopping_sub", "Oturum sonlandırılıyor ve sanal ekran temizleniyor" },
            { "hero_connecting", "Bağlanıyor..." },
            { "hero_connecting_sub", "USB kablo ve Artemis hazırlanıyor" },
            { "chk_adb", "Tam Otomatik (ADB) — Tek tıkla başlat/kapat & pil/ısı oku" },
            { "chk_watchdog", "Otomatik Tak-Çıkar (HDMI Watchdog — kablo takılınca bağlan)" },
            { "chk_startup", "Windows açılışında sistem tepsisinde sessizce başlat" },
            { "card_display", "ANDROID SANAL EKRAN" },
            { "card_usb", "USB KABLO HATTI" },
            { "card_device", "ANDROID CİHAZ" },
            { "card_health", "AMOLED & PİL SAĞLIĞI" },
            { "val_off", "Kapalı" },
            { "val_stale_vda", "Duraklatılmış Sanal Ekran" },
            { "val_phys_ext_fmt", "+{0} Fiziksel Monitör ({1}×{2})" },
            { "alert_stale_vda", "Doğrulanmamış/duraklatılmış Apollo sanal ekranı algılandı. Temizlemek için Kapat'a basın." },
            { "val_primary_fmt", "Ana Ekran: {0}×{1} {2}Hz" },
            { "val_single", "Tek ekran aktif" },
            { "val_dpi_fmt", "DPI %{0} · {1}" },
            { "val_virtual", "SudoMaker 1:1" },
            { "val_external", "Harici" },
            { "val_static", "Sabit IP" },
            { "val_dhcp", "DHCP" },
            { "val_no_gw", "Wi-Fi Korumalı" },
            { "val_has_gw", "Ağ Geçidi Var" },
            { "val_apipa", "169.254 (Takılı)" },
            { "val_apipa_sub", "Başlat'a basınca otomatik onarılır" },
            { "val_disconnected", "Bağlı Değil" },
            { "val_enable_tether", "Telefonda USB Bağlanma açın" },
            { "val_safe_mode", "Güvenli Mod (ADB Kapalı)" },
            { "val_safe_mode_sub", "Telefona dokunulmaz · İstersen ADB aç" },
            { "val_adb_wait", "ADB Bekleniyor" },
            { "val_adb_missing", "ADB Kurulu Değil" },
            { "val_adb_select", "Cihaz Seçimi Gerekli" },
            { "val_adb_select_sub", "Birden çok ADB cihazı bağlı — alttan seçin" },
            { "lbl_device_picker", "Hedef ADB Cihazı:" },
            { "alert_multi_adb", "Birden çok ADB cihazı (telefon/emülatör) bağlı. Lütfen hedef cihazı seçip sabitleyin." },
            { "log_session_unverified", "[UYARI] Akış doğrulaması alınamadı; IP kaydedilmedi. Telefonda Artemis ekranını kontrol edin." },
            { "log_watchdog_retry_fmt", "[Watchdog] Bağlantı başarısız ({0}/3). {1} sn sonra yeniden denenecek." },
            { "log_watchdog_paused", "[Watchdog] 3 deneme başarısız — kabloyu çıkarıp takınca veya Başlat'a basınca sıfırlanır." },
            { "val_adb_wait_sub", "USB Hata Ayıklama / kablo kontrol" },
            { "val_adb_missing_sub", "Kurulum & Onarım ile yüklenir" },
            { "val_health_fmt", "Pil %{0} · {1:0.0} °C" },
            { "val_bright_fmt", "Parlaklık %{0} · {1}" },
            { "val_amoled_ok", "AMOLED Güvenli" },
            { "val_amoled_high", "Parlaklık Yüksek" },
            { "val_health_wait", "ADB açıkken canlı okunur" },
            { "btn_amoled", "AMOLED %38 Parlaklık" },
            { "btn_taskbar_hidden", "2. Ekran Görev Çubuğu: Gizli" },
            { "btn_taskbar_shown", "2. Ekran Görev Çubuğu: Açık" },
            { "btn_dpi", "Windows Ekran Ölçeği" },
            { "btn_repair", "Kurulum & Stabilite Onarımı" },
            { "btn_revert", "Ayarları Geri Al / Sıfırla" },
            { "log_title", "AKTİVİTE GÜNLÜĞÜ" },
            { "btn_exit", "Uygulamadan Çık" },
            { "alert_pin_fmt", "Yeni cihaz eşleştirme PIN kodu: {0} — Apollo PIN sayfasına girin." },
            { "alert_pin_btn", "PIN Sayfası" },
            { "alert_apollo_off", "Apollo servisi çalışmıyor. Tek tıkla kurup başlatabilirsiniz." },
            { "alert_apollo_btn", "Kur / Başlat" },
            { "alert_instant_off", "Anında Kapatma (terminate-on-pause + 2.5s) ayarı uygulanmamış." },
            { "alert_apply_btn", "Uygula" },
            { "alert_subnet_fmt", "Alt ağ uyuşmazlığı! Telefon ({0}.x) ile PC ({1}.x) farklı." },
            { "alert_subnet_btn", "Eşitle" },
            { "alert_dpi", "2. ekran ölçeği %100 — küçük ekranda net okuma için %150-%175 önerilir." },
            { "alert_dpi_btn", "Ölçeği Aç" },
            { "alert_vpn_fmt", "Aktif VPN tespit edildi ({0}). Bağlanamazsa 'Yerel ağ izni'ni açın." },
            { "alert_hide_btn", "Gizle" },
            { "tray_open", "Paneli Aç" },
            { "tray_start", "İkinci Monitörü Başlat" },
            { "tray_stop", "Anında Kapat (HDMI Kes)" },
            { "tray_amoled", "AMOLED %38 Parlaklık" },
            { "tray_watchdog", "Otomatik Tak-Çıkar (HDMI Modu)" },
            { "tray_exit", "Çıkış" },
            { "tray_minimized_msg", "Arka planda tepside çalışıyor. Çıkmak için tepsi ikonuna sağ tıklayın." },
            { "thermal_title", "Yüksek Telefon Sıcaklığı Uyarısı" },
            { "thermal_msg_fmt", "Android cihaz sıcaklığı {0:0.0} °C seviyesine ulaştı! Ekran parlaklığını %38'e düşürmeniz önerilir." },
            { "revert_confirm_title", "Ayarları Geri Al / Sıfırla" },
            { "revert_confirm_msg", "Tüm Windows ayarları varsayılana döndürülecek:\n• USB adaptörü DHCP'ye döner\n• USB Seçmeli Askıya Alma açılır\n• 2. ekran görev çubuğu geri gelir\n• Windows başlangıç kaydı silinir\n\nDevam edilsin mi?" },
            { "log_ready", "Android USB Display v3.1 hazır (%100 Çevrimdışı Mod)." },
            { "log_safe_copied_fmt", "Güvenli Mod: Kablolu sabit IP ({0}) panoya kopyalandı. Telefonda Artemis'i açıp bağlanabilirsiniz." },
            { "log_safe_stop", "Güvenli Mod: Telefonda Artemis'ten çıkın veya USB kabloyu çekin — sanal ekran ~2 sn'de otomatik kapanır." },
            { "log_closed_ok", "[OK] Sanal ikinci ekran tamamen kapatıldı! Tek ekrana dönüldü." },
            { "log_closed_warn", "[UYARI] Sanal ekran hâlâ aktif. 'Kurulum & Stabilite Onarımı' ile anında kapanmayı uygulayın." },
            { "log_need_adb", "Bu işlem için 'Tam Otomatik (ADB)' anahtarını açın." }
        };

        private static readonly Dictionary<string, string> En = new Dictionary<string, string>
        {
            { "subtitle", "120 Hz Wired Virtual Monitor  ·  100% Offline" },
            { "status_checking", "Checking..." },
            { "status_connected_fmt", "CONNECTED · {0} Hz" },
            { "status_apollo_off", "APOLLO STOPPED" },
            { "status_ready", "READY" },
            { "status_waiting", "WAITING FOR USB" },
            { "tip_minimize", "Minimize to Tray" },
            { "tip_close", "Minimize to Tray (Right-click tray icon to Exit)" },
            { "hero_start", "▶   Start Second Monitor" },
            { "hero_start_safe", "▶   Copy Wired IP (Safe Mode)" },
            { "hero_start_sub_ip", "Wired IP: {0}{1}" },
            { "hero_start_sub_safe", "Safe Mode (ADB off) · Open Artemis on your Android device" },
            { "hero_start_sub_wait", "Connect USB cable + enable USB Tethering" },
            { "hero_stop", "■   Instant Disconnect (HDMI Cut)" },
            { "hero_stop_sub", "Removes virtual display in 1-2s and returns windows to laptop" },
            { "hero_stopping", "Disconnecting..." },
            { "hero_stopping_sub", "Ending stream and removing virtual display" },
            { "hero_connecting", "Connecting..." },
            { "hero_connecting_sub", "Syncing USB link and starting Artemis" },
            { "chk_adb", "Full Auto (ADB) — 1-click start/stop & live battery/temp" },
            { "chk_watchdog", "Plug & Play (HDMI Watchdog — auto-connect on USB plug)" },
            { "chk_startup", "Start silently in System Tray with Windows" },
            { "card_display", "ANDROID VIRTUAL DISPLAY" },
            { "card_usb", "USB CABLE LINK" },
            { "card_device", "ANDROID DEVICE" },
            { "card_health", "AMOLED & BATTERY" },
            { "val_off", "Off" },
            { "val_stale_vda", "Paused Virtual Display" },
            { "val_phys_ext_fmt", "+{0} Physical Monitor ({1}×{2})" },
            { "alert_stale_vda", "Stale/paused Apollo virtual display detected without an active stream. Click Disconnect to clear." },
            { "val_primary_fmt", "Primary: {0}×{1} {2}Hz" },
            { "val_single", "Single display active" },
            { "val_dpi_fmt", "DPI {0}% · {1}" },
            { "val_virtual", "SudoMaker 1:1" },
            { "val_external", "External" },
            { "val_static", "Static IP" },
            { "val_dhcp", "DHCP" },
            { "val_no_gw", "Wi-Fi Protected" },
            { "val_has_gw", "Has Gateway" },
            { "val_apipa", "169.254 (Stalled)" },
            { "val_apipa_sub", "Click Start to auto-heal" },
            { "val_disconnected", "Not Connected" },
            { "val_enable_tether", "Enable USB Tethering on phone" },
            { "val_safe_mode", "Safe Mode (ADB Off)" },
            { "val_safe_mode_sub", "Zero phone touch · Enable ADB anytime" },
            { "val_adb_wait", "Waiting for ADB" },
            { "val_adb_missing", "ADB Not Installed" },
            { "val_adb_select", "Select Device" },
            { "val_adb_select_sub", "Multiple ADB devices detected — choose below" },
            { "lbl_device_picker", "Target ADB Device:" },
            { "alert_multi_adb", "Multiple ADB devices (phone/emulator) detected. Please select and pin your target phone." },
            { "log_session_unverified", "[WARN] Active stream session not verified; IP was not saved. Check Artemis on your phone." },
            { "log_watchdog_retry_fmt", "[Watchdog] Connect attempt failed ({0}/3). Retrying in {1}s." },
            { "log_watchdog_paused", "[Watchdog] 3 failed attempts — unplug/replug USB or click Start to reset." },
            { "val_adb_wait_sub", "Check USB Debugging / cable" },
            { "val_adb_missing_sub", "Installed via Install & Repair" },
            { "val_health_fmt", "Bat {0}% · {1:0.0} °C" },
            { "val_bright_fmt", "Brightness {0}% · {1}" },
            { "val_amoled_ok", "AMOLED Safe" },
            { "val_amoled_high", "High Brightness" },
            { "val_health_wait", "Live telemetry when ADB is enabled" },
            { "btn_amoled", "AMOLED 38% Brightness" },
            { "btn_taskbar_hidden", "2nd Taskbar: Hidden" },
            { "btn_taskbar_shown", "2nd Taskbar: Visible" },
            { "btn_dpi", "Windows Display Scale" },
            { "btn_repair", "Install & Stability Repair" },
            { "btn_revert", "Revert / Reset All Settings" },
            { "log_title", "ACTIVITY LOG" },
            { "btn_exit", "Exit App" },
            { "alert_pin_fmt", "New device pairing PIN: {0} — enter it in Apollo PIN tab." },
            { "alert_pin_btn", "Open PIN" },
            { "alert_apollo_off", "Apollo service is not running. Install or start it in 1 click." },
            { "alert_apollo_btn", "Install / Start" },
            { "alert_instant_off", "Instant Disconnect (terminate-on-pause + 2.5s) not yet applied." },
            { "alert_apply_btn", "Apply" },
            { "alert_subnet_fmt", "Subnet mismatch! Phone ({0}.x) differs from PC ({1}.x)." },
            { "alert_subnet_btn", "Sync Subnet" },
            { "alert_dpi", "2nd display scale is 100% — 150%-175% is recommended for sharp text." },
            { "alert_dpi_btn", "Open Scale" },
            { "alert_vpn_fmt", "Active VPN detected ({0}). Enable 'Allow local network access' if blocked." },
            { "alert_hide_btn", "Dismiss" },
            { "tray_open", "Open Panel" },
            { "tray_start", "Start Second Monitor" },
            { "tray_stop", "Instant Disconnect (HDMI Cut)" },
            { "tray_amoled", "AMOLED 38% Brightness" },
            { "tray_watchdog", "Plug & Play (HDMI Watchdog)" },
            { "tray_exit", "Exit" },
            { "tray_minimized_msg", "Running silently in System Tray. Right-click tray icon to Exit." },
            { "thermal_title", "High Device Temperature Warning" },
            { "thermal_msg_fmt", "Android device reached {0:0.0} °C! Lowering brightness to 38% is recommended." },
            { "revert_confirm_title", "Revert / Reset All Settings" },
            { "revert_confirm_msg", "All Windows tweaks will be restored to defaults:\n• USB adapter reverted to DHCP\n• USB Selective Suspend re-enabled\n• 2nd display taskbar restored\n• Windows startup entry removed\n\nContinue?" },
            { "log_ready", "Android USB Display v3.1 ready (100% Offline Mode)." },
            { "log_safe_copied_fmt", "Safe Mode: Wired static IP ({0}) copied to clipboard. Open Artemis on your phone to connect." },
            { "log_safe_stop", "Safe Mode: Close Artemis on your phone or unplug USB — virtual display disappears in ~2s." },
            { "log_closed_ok", "[OK] Virtual second display closed cleanly! Back to single screen." },
            { "log_closed_warn", "[WARN] Virtual display still active. Run 'Install & Stability Repair' to enable instant disconnect." },
            { "log_need_adb", "Enable 'Full Auto (ADB)' toggle to use this action." }
        };

        static Strings()
        {
            SetLanguage("");
        }

        public static void SetLanguage(string langCode)
        {
            if (string.Equals(langCode, "tr", StringComparison.OrdinalIgnoreCase))
            {
                CurrentLang = "tr";
            }
            else if (string.Equals(langCode, "en", StringComparison.OrdinalIgnoreCase))
            {
                CurrentLang = "en";
            }
            else
            {
                string osLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                CurrentLang = string.Equals(osLang, "tr", StringComparison.OrdinalIgnoreCase) ? "tr" : "en";
            }
        }

        public static string T(string key)
        {
            var dict = CurrentLang == "tr" ? Tr : En;
            string val;
            if (dict.TryGetValue(key, out val)) return val;
            if (En.TryGetValue(key, out val)) return val;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            return string.Format(T(key), args);
        }

        public static int VerifyCompleteness()
        {
            int missing = 0;
            foreach (var k in Tr.Keys) if (!En.ContainsKey(k)) missing++;
            foreach (var k in En.Keys) if (!Tr.ContainsKey(k)) missing++;
            return missing;
        }
    }
}
