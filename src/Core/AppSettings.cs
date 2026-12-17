using System;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace AndroidUsbDisplay.Core
{
    public sealed class AppSettings
    {
        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "AndroidUsbDisplay";

        public bool AutoAdbEnabled { get; set; }
        public bool WatchdogEnabled { get; set; }
        public bool StartWithWindows { get; set; }
        public string Language { get; set; }
        public string LastSyncedIp { get; set; }
        public string SelectedDeviceSerial { get; set; }

        public AppSettings()
        {
            AutoAdbEnabled = false;     // Safe Mode by default (zero ADB interaction)
            WatchdogEnabled = false;
            StartWithWindows = false;
            Language = "";              // Auto-detect OS language
            LastSyncedIp = "";
            SelectedDeviceSerial = "";
        }

        public static string GetSettingsFilePath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AndroidUsbDisplay");
            return Path.Combine(dir, "settings.ini");
        }

        public static AppSettings Load()
        {
            var cfg = new AppSettings();
            try
            {
                string path = GetSettingsFilePath();
                if (File.Exists(path))
                {
                    foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string line = (rawLine ?? "").Trim();
                        if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();

                        switch (key)
                        {
                            case "AutoAdbEnabled":
                                cfg.AutoAdbEnabled = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                                break;
                            case "WatchdogEnabled":
                                cfg.WatchdogEnabled = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                                break;
                            case "StartWithWindows":
                                cfg.StartWithWindows = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                                break;
                            case "Language":
                                cfg.Language = val;
                                break;
                            case "LastSyncedIp":
                                cfg.LastSyncedIp = val;
                                break;
                            case "SelectedDeviceSerial":
                                cfg.SelectedDeviceSerial = val;
                                break;
                        }
                    }
                }
                // Sync startup state with actual HKCU registry entry
                cfg.StartWithWindows = IsStartWithWindowsEnabled();
            }
            catch { }
            return cfg;
        }

        public void Save()
        {
            try
            {
                string path = GetSettingsFilePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var sb = new StringBuilder();
                sb.AppendLine("# Android USB Display v3.1 Settings (100% local)");
                sb.AppendLine("AutoAdbEnabled=" + (AutoAdbEnabled ? "true" : "false"));
                sb.AppendLine("WatchdogEnabled=" + (WatchdogEnabled ? "true" : "false"));
                sb.AppendLine("StartWithWindows=" + (StartWithWindows ? "true" : "false"));
                sb.AppendLine("Language=" + (Language ?? ""));
                sb.AppendLine("LastSyncedIp=" + (LastSyncedIp ?? ""));
                sb.AppendLine("SelectedDeviceSerial=" + (SelectedDeviceSerial ?? ""));

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static bool IsStartWithWindowsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(RunValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetStartWithWindows(bool enabled, string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunRegKey))
                {
                    if (key == null) return false;
                    if (enabled)
                    {
                        key.SetValue(RunValueName, "\"" + exePath + "\" --minimized", RegistryValueKind.String);
                    }
                    else
                    {
                        if (key.GetValue(RunValueName) != null)
                        {
                            key.DeleteValue(RunValueName, false);
                        }
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
