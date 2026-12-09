using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace AndroidUsbDisplay.Core
{
    public sealed class AdbClient
    {
        private readonly string _rootDir;

        public AdbClient(string rootDir)
        {
            _rootDir = rootDir;
        }

        public string FindAdbPath()
        {
            // 1. Prefer existing PATH / Android SDK adb first to avoid daemon version conflicts
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';'))
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    string candidate = Path.Combine(dir.Trim(), "adb.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            string[] candidates =
            {
                Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe"),
                @"C:\platform-tools\adb.exe",
                Path.Combine(userProfile, ".android", "platform-tools", "adb.exe"),
                Path.Combine(_rootDir, "downloads", "platform-tools", "adb.exe"),
                Path.Combine(_rootDir, "platform-tools", "adb.exe")
            };

            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return null;
        }

        public string RunAdb(string adbPath, string args, int timeoutMs)
        {
            if (string.IsNullOrEmpty(adbPath) || !File.Exists(adbPath)) return "";
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = adbPath,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                using (var proc = Process.Start(psi))
                {
                    if (proc == null) return "";
                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { proc.Kill(); } catch { }
                        return "";
                    }
                    string stdout = outTask.Wait(1000) ? outTask.Result : "";
                    return stdout ?? "";
                }
            }
            catch
            {
                return "";
            }
        }

        public AndroidDeviceStatus InspectDevice()
        {
            var st = new AndroidDeviceStatus();
            string adb = FindAdbPath();
            st.AdbPath = adb;
            st.AdbFound = !string.IsNullOrEmpty(adb);
            if (!st.AdbFound) return st;

            string devs = RunAdb(adb, "devices", 8000);
            var mDev = Regex.Match(devs, @"^([^\s]+)\tdevice\b", RegexOptions.Multiline);
            if (!mDev.Success) return st;

            st.Connected = true;
            st.Serial = mDev.Groups[1].Value.Trim();

            // Single batched shell call compatible with Android 5.0 (API 21) through Android 17+!
            string cmd = "shell \"echo MFR=$(getprop ro.product.manufacturer); " +
                         "echo MDL=$(getprop ro.product.model); " +
                         "echo VER=$(getprop ro.build.version.release); " +
                         "echo SDK=$(getprop ro.build.version.sdk); " +
                         "echo SIZ=$(wm size 2>/dev/null | head -n 1); " +
                         "echo BRI=$(settings get system screen_brightness 2>/dev/null); " +
                         "echo ART=$(pm path com.limelight.noir 2>/dev/null); " +
                         "echo FOC=$(dumpsys window 2>/dev/null | grep mCurrentFocus | head -n 1); " +
                         "echo BAT=$(dumpsys battery 2>/dev/null | grep -E 'level:|temperature:' | head -n 2 | tr '\\n' ' '); " +
                         "echo UIP=$(ip -4 addr show usb0 2>/dev/null; ip -4 addr show rndis0 2>/dev/null; ip -4 addr show ncm0 2>/dev/null | tr '\\n' ' ')\"";

            string raw = RunAdb(adb, cmd, 5000);
            if (string.IsNullOrEmpty(raw)) return st;

            st.Manufacturer = ExtractLine(raw, "MFR=");
            st.Model = ExtractLine(raw, "MDL=");
            st.AndroidVersion = ExtractLine(raw, "VER=");
            st.ApiLevel = ExtractLine(raw, "SDK=");

            string siz = ExtractLine(raw, "SIZ=");
            var mSize = Regex.Match(siz, @"(\d+x\d+)");
            st.ScreenSize = mSize.Success ? mSize.Groups[1].Value : siz;

            string bri = ExtractLine(raw, "BRI=");
            int briNum;
            if (int.TryParse(bri, out briNum))
            {
                st.BrightnessPercent = Math.Max(0, Math.Min(100, (int)Math.Round(briNum / 255.0 * 100.0)));
            }

            string art = ExtractLine(raw, "ART=");
            st.IsArtemisInstalled = !string.IsNullOrEmpty(art) && art.IndexOf("package:", StringComparison.OrdinalIgnoreCase) >= 0;

            string foc = ExtractLine(raw, "FOC=");
            st.IsArtemisStreaming = foc.IndexOf("com.limelight.Game", StringComparison.OrdinalIgnoreCase) >= 0;

            string bat = ExtractLine(raw, "BAT=");
            var mLvl = Regex.Match(bat, @"level:\s*(\d+)");
            if (mLvl.Success) int.TryParse(mLvl.Groups[1].Value, out briNum); else briNum = 0;
            st.BatteryLevel = briNum;

            var mTmp = Regex.Match(bat, @"temperature:\s*(\d+)");
            int tmpRaw;
            if (mTmp.Success && int.TryParse(mTmp.Groups[1].Value, out tmpRaw))
            {
                st.BatteryTempC = tmpRaw / 10.0;
            }

            string uip = ExtractLine(raw, "UIP=");
            var mIp = Regex.Match(uip, @"inet\s+(\d+\.\d+\.\d+\.\d+)");
            if (mIp.Success)
            {
                st.PhoneUsbIp = mIp.Groups[1].Value;
            }
            else
            {
                // Fallback if ip output spanned multiple lines
                var mAny = Regex.Match(raw, @"inet\s+(10\.\d+\.\d+\.\d+|192\.168\.\d+\.\d+|172\.(?:1[6-9]|2\d|3[01])\.\d+\.\d+)/24");
                if (mAny.Success) st.PhoneUsbIp = mAny.Groups[1].Value;
            }

            return st;
        }

        public ActionResult SetAmoledSafeBrightness(int percent)
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb))
                return new ActionResult { Success = false, Message = "ADB bulunamadi." };

            int val = Math.Max(15, Math.Min(255, (int)Math.Round(percent / 100.0 * 255.0)));
            RunAdb(adb, "shell settings put system screen_brightness_mode 0", 3000);
            RunAdb(adb, "shell settings put system screen_brightness " + val, 3000);
            return new ActionResult
            {
                Success = true,
                Message = string.Format("Telefon parlakligi AMOLED guvenli seviyeye (%{0}) ayarlandi.", percent)
            };
        }

        public ActionResult InstantDisconnect()
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb))
                return new ActionResult { Success = false, Message = "ADB bulunamadi." };

            // Force-stop Artemis cleanly; with Apollo terminate-on-pause=true + ping_timeout=2500, DISPLAY6 disappears in ~1-2.5s!
            RunAdb(adb, "shell am force-stop com.limelight.noir", 4000);
            return new ActionResult
            {
                Success = true,
                Message = "Artemis oturumu kapatildi — sanal monitor 1-2 saniye icinde kaldirilacak."
            };
        }

        public ActionResult HealUsbTethering()
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb))
                return new ActionResult { Success = false, Message = "ADB bulunamadi." };

            RunAdb(adb, "shell am start -a android.settings.TETHER_SETTINGS", 4000);
            Thread.Sleep(1100);
            var doc = DumpUi(adb, "aud_teth.xml");
            if (doc != null)
            {
                var usbNode = doc.SelectSingleNode("//node[contains(@text,'USB')]");
                int[] uBounds = usbNode != null ? ParseBounds(GetAttr(usbNode, "bounds")) : null;
                if (uBounds != null)
                {
                    int uMidY = (uBounds[1] + uBounds[3]) / 2;
                    var switches = doc.SelectNodes("//node[@checkable='true']");
                    XmlNode best = null;
                    int bestDist = 99999;
                    if (switches != null)
                    {
                        foreach (XmlNode sw in switches)
                        {
                            int[] sb = ParseBounds(GetAttr(sw, "bounds"));
                            if (sb == null) continue;
                            int dist = Math.Abs(((sb[1] + sb[3]) / 2) - uMidY);
                            if (dist < bestDist && dist < 180)
                            {
                                bestDist = dist;
                                best = sw;
                            }
                        }
                    }

                    if (best != null)
                    {
                        int[] sc = GetCenter(GetAttr(best, "bounds"));
                        bool isChecked = GetAttr(best, "checked") == "true";
                        if (isChecked)
                        {
                            RunAdb(adb, string.Format("shell input tap {0} {1}", sc[0], sc[1]), 3000);
                            Thread.Sleep(2500);
                            RunAdb(adb, string.Format("shell input tap {0} {1}", sc[0], sc[1]), 3000);
                            Thread.Sleep(3500);
                        }
                        else
                        {
                            RunAdb(adb, string.Format("shell input tap {0} {1}", sc[0], sc[1]), 3000);
                            Thread.Sleep(3500);
                        }
                        return new ActionResult { Success = true, Message = "USB Tethering tazelendi." };
                    }
                }
            }
            return new ActionResult { Success = false, Message = "Telefonda USB Internet Paylasimi anahtari otomatik bulunamadi." };
        }

        public ActionResult ConnectStream(string usbIp, Action<string> logCallback)
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb))
                return new ActionResult { Success = false, Message = "ADB bulunamadi. Artemis'te manuel IP ekleyin: " + usbIp };

            // Auto-install Artemis APK if missing
            string pmPath = RunAdb(adb, "shell pm path com.limelight.noir", 4000);
            if (string.IsNullOrEmpty(pmPath) || pmPath.IndexOf("package:", StringComparison.OrdinalIgnoreCase) < 0)
            {
                string dlDir = Path.Combine(_rootDir, "downloads");
                string apk = Directory.Exists(dlDir) ? FindFirstFile(dlDir, "artemis-*.apk") : null;
                if (!string.IsNullOrEmpty(apk))
                {
                    if (logCallback != null) logCallback("Artemis APK cihaza otomatik kuruluyor...");
                    string inst = RunAdb(adb, "install -r \"" + apk + "\"", 30000);
                    if (inst.IndexOf("Success", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return new ActionResult
                        {
                            Success = false,
                            Message = "Artemis otomatik kurulamadi (Xiaomi vb. USB kurulum izni kapali olabilir). APK: " + apk
                        };
                    }
                }
                else
                {
                    return new ActionResult { Success = false, Message = "Cihazda Artemis kurulu degil. Once 'Kurulum & Onarim' calistirin." };
                }
            }

            // 1. Direct Intent to AddComputerManually (works across Android 5-17+ & any language)
            if (logCallback != null) logCallback("Kablolu USB IP (" + usbIp + ") Artemis'e aktariliyor...");
            RunAdb(adb, "shell am force-stop com.limelight.noir", 4000);
            Thread.Sleep(400);
            RunAdb(adb, "shell am start -n com.limelight.noir/com.limelight.preferences.AddComputerManually", 4000);
            Thread.Sleep(1000);

            var dAdd = DumpUi(adb, "aud_add.xml");
            if (dAdd != null)
            {
                var edit = dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/hostTextView']");
                var ok = dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/addPcButton']");
                if (edit != null)
                {
                    int[] ec = GetCenter(GetAttr(edit, "bounds"));
                    if (ec != null)
                    {
                        RunAdb(adb, string.Format("shell input tap {0} {1}", ec[0], ec[1]), 3000);
                        Thread.Sleep(250);
                        RunAdb(adb, "shell input text " + usbIp, 3000);
                        Thread.Sleep(250);
                        RunAdb(adb, "shell input keyevent 111", 3000);
                        Thread.Sleep(250);
                    }
                }
                if (ok != null)
                {
                    int[] oc = GetCenter(GetAttr(ok, "bounds"));
                    if (oc != null)
                    {
                        RunAdb(adb, string.Format("shell input tap {0} {1}", oc[0], oc[1]), 3000);
                        Thread.Sleep(2600);
                    }
                }
            }

            // 2. Select host PC card
            if (logCallback != null) logCallback("Bilgisayar seciliyor...");
            var dPc = DumpUi(adb, "aud_pc.xml");
            XmlNode pcImg = dPc != null ? dPc.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/grid_image']") : null;
            if (pcImg == null)
            {
                RunAdb(adb, "shell am start -n com.limelight.noir/com.limelight.PcView", 4000);
                Thread.Sleep(1600);
                dPc = DumpUi(adb, "aud_pc2.xml");
                pcImg = dPc != null ? dPc.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/grid_image']") : null;
            }
            if (pcImg != null)
            {
                int[] pcC = GetCenter(GetAttr(pcImg, "bounds"));
                if (pcC != null)
                {
                    RunAdb(adb, string.Format("shell input tap {0} {1}", pcC[0], pcC[1]), 3000);
                    Thread.Sleep(1800);
                }
            }

            // 3. Check for new-device PIN dialog OR start Virtual Display app card
            var dApp = DumpUi(adb, "aud_app.xml");
            if (dApp != null)
            {
                var msgNode = dApp.SelectSingleNode("//node[@resource-id='android:id/message']");
                if (msgNode != null)
                {
                    string txt = GetAttr(msgNode, "text");
                    var mPin = Regex.Match(txt, @"\b(\d{4})\b");
                    if (mPin.Success)
                    {
                        return new ActionResult
                        {
                            Success = true,
                            PairingPin = mPin.Groups[1].Value,
                            Message = "Yeni cihaz eslestirme PIN'i: " + mPin.Groups[1].Value
                        };
                    }
                }

                var appImg = dApp.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/grid_image']");
                if (appImg != null)
                {
                    if (logCallback != null) logCallback("120 Hz Sanal Monitor baslatiliyor...");
                    int[] ac = GetCenter(GetAttr(appImg, "bounds"));
                    if (ac != null)
                    {
                        RunAdb(adb, string.Format("shell input tap {0} {1}", ac[0], ac[1]), 3000);
                        Thread.Sleep(3500);
                        return new ActionResult { Success = true, Message = "Baglanti kuruldu (" + usbIp + ")!" };
                    }
                }
            }

            return new ActionResult { Success = false, Message = "Artemis acildi ancak monitor karti secilemedi. Ekrandan dokunarak baslatabilirsiniz." };
        }

        private XmlDocument DumpUi(string adb, string fileName)
        {
            RunAdb(adb, "shell uiautomator dump /sdcard/" + fileName, 5000);
            string xml = RunAdb(adb, "shell cat /sdcard/" + fileName, 4000);
            if (string.IsNullOrWhiteSpace(xml)) return null;
            int idx = xml.IndexOf("<?xml", StringComparison.Ordinal);
            if (idx > 0) xml = xml.Substring(idx);
            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(xml);
                return doc;
            }
            catch
            {
                return null;
            }
        }

        private static string ExtractLine(string raw, string prefix)
        {
            using (var sr = new StringReader(raw))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.StartsWith(prefix, StringComparison.Ordinal))
                        return line.Substring(prefix.Length).Trim();
                }
            }
            return "";
        }

        private static string GetAttr(XmlNode node, string name)
        {
            if (node == null || node.Attributes == null || node.Attributes[name] == null) return "";
            return node.Attributes[name].Value ?? "";
        }

        private static int[] ParseBounds(string bounds)
        {
            var m = Regex.Match(bounds ?? "", @"\[(\d+),(\d+)\]\[(\d+),(\d+)\]");
            if (!m.Success) return null;
            return new[]
            {
                int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture)
            };
        }

        private static int[] GetCenter(string bounds)
        {
            int[] b = ParseBounds(bounds);
            if (b == null) return null;
            return new[] { (b[0] + b[2]) / 2, (b[1] + b[3]) / 2 };
        }

        private static string FindFirstFile(string dir, string pattern)
        {
            try
            {
                var files = Directory.GetFiles(dir, pattern);
                return files.Length > 0 ? files[0] : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
