using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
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

        public AdbExecResult RunAdbRaw(string adbPath, string args, int timeoutMs)
        {
            var res = new AdbExecResult { ExitCode = -1, StdOut = "", StdErr = "", TimedOut = false };
            if (string.IsNullOrEmpty(adbPath) || !File.Exists(adbPath))
            {
                res.StdErr = "adb.exe not found";
                return res;
            }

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
                    if (proc == null)
                    {
                        res.StdErr = "Failed to start adb.exe";
                        return res;
                    }
                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        res.TimedOut = true;
                        res.StdErr = "Timed out after " + timeoutMs + "ms";
                        try { proc.Kill(); } catch { }
                        return res;
                    }
                    res.ExitCode = proc.ExitCode;
                    res.StdOut = outTask.Wait(1500) ? (outTask.Result ?? "") : "";
                    res.StdErr = errTask.Wait(1500) ? (errTask.Result ?? "") : "";
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.StdErr = ex.Message;
                return res;
            }
        }

        public AdbExecResult RunForDevice(string adbPath, string serial, string deviceArgs, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(serial))
            {
                return new AdbExecResult { ExitCode = -1, StdErr = "Target ADB serial is required." };
            }
            return RunAdbRaw(adbPath, "-s \"" + serial.Replace("\"", "") + "\" " + deviceArgs, timeoutMs);
        }

        public static List<AdbDeviceEntry> ParseDevicesOutput(string rawOutput)
        {
            var list = new List<AdbDeviceEntry>();
            if (string.IsNullOrWhiteSpace(rawOutput)) return list;

            using (var sr = new StringReader(rawOutput))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    if (string.IsNullOrEmpty(trimmed) ||
                        trimmed.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var m = Regex.Match(trimmed, @"^([^\s]+)\s+(device|unauthorized|offline|recovery|sideload)\b(.*)$");
                    if (!m.Success) continue;

                    string serial = m.Groups[1].Value;
                    string state = m.Groups[2].Value;
                    string rest = m.Groups[3].Value;

                    string model = "";
                    var mModel = Regex.Match(rest, @"model:([^\s]+)");
                    if (mModel.Success) model = mModel.Groups[1].Value.Replace('_', ' ');

                    list.Add(new AdbDeviceEntry
                    {
                        Serial = serial,
                        State = state,
                        Model = model
                    });
                }
            }
            return list;
        }

        public static AdbDeviceEntry ResolveTargetDevice(List<AdbDeviceEntry> devices, string pinnedSerial, out bool selectionRequired, out string reason)
        {
            selectionRequired = false;
            reason = "";
            if (devices == null || devices.Count == 0) return null;

            var ready = devices.Where(d => string.Equals(d.State, "device", StringComparison.OrdinalIgnoreCase)).ToList();

            if (!string.IsNullOrWhiteSpace(pinnedSerial))
            {
                var pinned = devices.FirstOrDefault(d => string.Equals(d.Serial, pinnedSerial, StringComparison.OrdinalIgnoreCase));
                if (pinned != null)
                {
                    if (string.Equals(pinned.State, "device", StringComparison.OrdinalIgnoreCase))
                        return pinned;
                    reason = "Pinned device " + pinned.Serial + " is " + pinned.State;
                    return null;
                }
            }

            if (ready.Count == 1 && devices.Count == 1)
            {
                return ready[0];
            }

            if (devices.Count > 1)
            {
                selectionRequired = true;
                reason = "Multiple ADB devices connected (" + devices.Count + ") — explicit serial selection required.";
                return null;
            }

            if (devices.Count == 1 && ready.Count == 0)
            {
                reason = "Device " + devices[0].Serial + " is " + devices[0].State + " (check USB Debugging authorization).";
                return null;
            }

            return null;
        }

        public AndroidDeviceStatus InspectDevice(bool allowAdb, string pinnedSerial)
        {
            var st = new AndroidDeviceStatus();
            string adb = FindAdbPath();
            st.AdbPath = adb;
            st.AdbFound = !string.IsNullOrEmpty(adb);
            if (!allowAdb || !st.AdbFound) return st;

            var devExec = RunAdbRaw(adb, "devices -l", 8000);
            if (!devExec.Success)
            {
                st.LastAdbError = devExec.ErrorSummary;
                return st;
            }

            st.AvailableDevices = ParseDevicesOutput(devExec.StdOut);
            bool selectionReq;
            string reason;
            var target = ResolveTargetDevice(st.AvailableDevices, pinnedSerial, out selectionReq, out reason);
            st.SelectionRequired = selectionReq;
            if (!string.IsNullOrEmpty(reason)) st.LastAdbError = reason;
            if (target == null) return st;

            st.Connected = true;
            st.Serial = target.Serial;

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

            var tele = RunForDevice(adb, target.Serial, cmd, 6000);
            if (!tele.Success)
            {
                st.LastAdbError = tele.ErrorSummary;
                return st;
            }

            string raw = tele.StdOut;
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
                var mAny = Regex.Match(raw, @"inet\s+(10\.\d+\.\d+\.\d+|192\.168\.\d+\.\d+|172\.(?:1[6-9]|2\d|3[01])\.\d+\.\d+)/24");
                if (mAny.Success) st.PhoneUsbIp = mAny.Groups[1].Value;
            }

            return st;
        }

        public ActionResult SetAmoledSafeBrightness(string serial, int percent)
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb))
                return new ActionResult { Success = false, Message = "ADB not found." };
            if (string.IsNullOrWhiteSpace(serial))
                return new ActionResult { Success = false, Message = "No target Android device selected." };

            int val = Math.Max(15, Math.Min(255, (int)Math.Round(percent / 100.0 * 255.0)));
            var r1 = RunForDevice(adb, serial, "shell settings put system screen_brightness_mode 0", 4000);
            if (!r1.Success) return new ActionResult { Success = false, Message = r1.ErrorSummary };
            var r2 = RunForDevice(adb, serial, "shell settings put system screen_brightness " + val, 4000);
            if (!r2.Success) return new ActionResult { Success = false, Message = r2.ErrorSummary };

            return new ActionResult
            {
                Success = true,
                Message = string.Format("Brightness -> {0}% ({1})", percent, serial)
            };
        }

        public ActionResult InstantDisconnect(string serial)
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb))
                return new ActionResult { Success = false, Message = "ADB not found." };
            if (string.IsNullOrWhiteSpace(serial))
                return new ActionResult { Success = false, Message = "No target Android device selected." };

            var res = RunForDevice(adb, serial, "shell am force-stop com.limelight.noir", 5000);
            if (!res.Success)
                return new ActionResult { Success = false, Message = "Disconnect failed: " + res.ErrorSummary };

            return new ActionResult
            {
                Success = true,
                Message = "Artemis stopped on " + serial + " — waiting for Apollo virtual display removal..."
            };
        }

        public ActionResult HealUsbTethering(string serial)
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb) || string.IsNullOrWhiteSpace(serial))
                return new ActionResult { Success = false, Message = "ADB or target device missing." };

            var launch = RunForDevice(adb, serial, "shell am start -a android.settings.TETHER_SETTINGS", 5000);
            if (!launch.Success) return new ActionResult { Success = false, Message = launch.ErrorSummary };
            Thread.Sleep(1100);

            var doc = DumpUi(adb, serial, "aud_teth.xml");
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
                            RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", sc[0], sc[1]), 4000);
                            Thread.Sleep(2500);
                            RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", sc[0], sc[1]), 4000);
                            Thread.Sleep(3500);
                        }
                        else
                        {
                            RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", sc[0], sc[1]), 4000);
                            Thread.Sleep(3500);
                        }
                        return new ActionResult { Success = true, Message = "USB Tethering refreshed on " + serial };
                    }
                }
            }
            return new ActionResult { Success = false, Message = "Could not locate USB Tethering switch automatically." };
        }

        public static int[] FindHostCardTapPoint(XmlDocument pcViewDoc, string expectedHostName, out bool isAmbiguous, out List<string> foundHosts)
        {
            isAmbiguous = false;
            foundHosts = new List<string>();
            if (pcViewDoc == null) return null;

            var textNodes = pcViewDoc.SelectNodes("//node[@resource-id='com.limelight.noir:id/grid_text']");
            var imgNodes = pcViewDoc.SelectNodes("//node[@resource-id='com.limelight.noir:id/grid_image']");

            if (textNodes != null)
            {
                foreach (XmlNode tn in textNodes)
                {
                    string hostText = GetAttr(tn, "text").Trim();
                    if (!string.IsNullOrEmpty(hostText)) foundHosts.Add(hostText);
                }

                // Exact match on expectedHostName (case-insensitive)
                foreach (XmlNode tn in textNodes)
                {
                    string hostText = GetAttr(tn, "text").Trim();
                    if (!string.IsNullOrWhiteSpace(expectedHostName) &&
                        string.Equals(hostText, expectedHostName.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        int[] tb = ParseBounds(GetAttr(tn, "bounds"));
                        if (tb != null)
                        {
                            // Prefer the grid_image whose horizontal span aligns with this host text
                            if (imgNodes != null)
                            {
                                int tMidX = (tb[0] + tb[2]) / 2;
                                foreach (XmlNode im in imgNodes)
                                {
                                    int[] ib = ParseBounds(GetAttr(im, "bounds"));
                                    if (ib != null && tMidX >= ib[0] && tMidX <= ib[2] && ib[3] <= tb[1] + 40)
                                    {
                                        return new[] { (ib[0] + ib[2]) / 2, (ib[1] + ib[3]) / 2 };
                                    }
                                }
                            }
                            return new[] { (tb[0] + tb[2]) / 2, (tb[1] + tb[3]) / 2 };
                        }
                    }
                }
            }

            // If multiple hosts exist and expectedHostName did not match any, mark ambiguous!
            if (foundHosts.Count > 1 || (imgNodes != null && imgNodes.Count > 1))
            {
                isAmbiguous = true;
                return null;
            }

            // Single host fallback only if there is literally 1 card on screen
            if (imgNodes != null && imgNodes.Count == 1)
            {
                return GetCenter(GetAttr(imgNodes[0], "bounds"));
            }
            return null;
        }

        public static int[] FindAppProfileTapPoint(XmlDocument appViewDoc, string expectedProfileName, out bool isAmbiguous)
        {
            isAmbiguous = false;
            if (appViewDoc == null) return null;

            // 1. Try explicit label/content-desc match for our exact Virtual Display profile name
            if (!string.IsNullOrWhiteSpace(expectedProfileName))
            {
                var allNodes = appViewDoc.SelectNodes("//node");
                if (allNodes != null)
                {
                    foreach (XmlNode n in allNodes)
                    {
                        string t = GetAttr(n, "text").Trim();
                        string d = GetAttr(n, "content-desc").Trim();
                        if (string.Equals(t, expectedProfileName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(d, expectedProfileName, StringComparison.OrdinalIgnoreCase))
                        {
                            return GetCenter(GetAttr(n, "bounds"));
                        }
                    }
                }
            }

            var imgNodes = appViewDoc.SelectNodes("//node[@resource-id='com.limelight.noir:id/grid_image']");
            if (imgNodes != null && imgNodes.Count == 1)
            {
                return GetCenter(GetAttr(imgNodes[0], "bounds"));
            }

            if (imgNodes != null && imgNodes.Count > 1)
            {
                // Multiple unlabeled app cards (e.g. Desktop, Steam Big Picture, Virtual Display) -> ambiguous!
                isAmbiguous = true;
                return null;
            }

            return null;
        }

        public ActionResult ConnectStream(
            string serial,
            string usbIp,
            string expectedHostName,
            string expectedProfileName,
            bool skipIpEntry,
            Action<string> logCallback)
        {
            string adb = FindAdbPath();
            if (string.IsNullOrEmpty(adb))
                return new ActionResult { Success = false, Message = "ADB not found. Add IP manually in Artemis: " + usbIp };
            if (string.IsNullOrWhiteSpace(serial))
                return new ActionResult { Success = false, Message = "Target Android device serial is not selected." };

            // Check / auto-install Artemis APK
            var pmRes = RunForDevice(adb, serial, "shell pm path com.limelight.noir", 5000);
            if (!pmRes.Success && pmRes.TimedOut)
                return new ActionResult { Success = false, Message = pmRes.ErrorSummary };

            if (string.IsNullOrEmpty(pmRes.StdOut) || pmRes.StdOut.IndexOf("package:", StringComparison.OrdinalIgnoreCase) < 0)
            {
                string dlDir = Path.Combine(_rootDir, "downloads");
                string apk = Directory.Exists(dlDir) ? FindFirstFile(dlDir, "artemis-*.apk") : null;
                if (!string.IsNullOrEmpty(apk))
                {
                    if (logCallback != null) logCallback("Installing Artemis APK -> " + serial);
                    var inst = RunForDevice(adb, serial, "install -r \"" + apk + "\"", 35000);
                    if (!inst.Success || inst.StdOut.IndexOf("Success", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return new ActionResult
                        {
                            Success = false,
                            Message = "ADB install failed (" + inst.ErrorSummary + "). Install manually: " + apk
                        };
                    }
                    skipIpEntry = false;
                }
                else
                {
                    return new ActionResult { Success = false, Message = "Artemis not installed on " + serial + ". Run Install & Repair first." };
                }
            }

            // Fast path when static IP matches LastSyncedIp
            if (skipIpEntry)
            {
                if (logCallback != null) logCallback("Fast Connect (" + usbIp + " -> " + expectedHostName + ")...");
                RunForDevice(adb, serial, "shell am force-stop com.limelight.noir", 4000);
                Thread.Sleep(350);
                var openPc = RunForDevice(adb, serial, "shell am start -n com.limelight.noir/com.limelight.PcView", 5000);
                if (!openPc.Success) return new ActionResult { Success = false, Message = openPc.ErrorSummary };
                Thread.Sleep(1500);

                var dFastPc = DumpUi(adb, serial, "aud_fpc.xml");
                bool hostAmbig;
                List<string> hosts;
                int[] hostPt = FindHostCardTapPoint(dFastPc, expectedHostName, out hostAmbig, out hosts);
                if (hostAmbig)
                {
                    return new ActionResult
                    {
                        Success = false,
                        NeedsManualSelection = true,
                        Message = string.Format("Artemis'te birden çok host var ({0}). Lütfen telefonda '{1}' -> '{2}' seçin.", string.Join(", ", hosts), expectedHostName, expectedProfileName)
                    };
                }
                if (hostPt != null)
                {
                    RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", hostPt[0], hostPt[1]), 4000);
                    Thread.Sleep(1700);
                    var dFastApp = DumpUi(adb, serial, "aud_fapp.xml");
                    bool isOfflineMenu = dFastApp != null && dFastApp.SelectSingleNode("//node[@resource-id='android:id/alertTitle']") != null &&
                                         dFastApp.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/grid_image']") == null;
                    if (!isOfflineMenu && dFastApp != null)
                    {
                        var fastRes = HandleAppViewOrPin(adb, serial, dFastApp, usbIp, expectedHostName, expectedProfileName, logCallback);
                        if (fastRes != null) return fastRes;
                    }
                }
                if (logCallback != null) logCallback("Host offline/changed — syncing IP (" + usbIp + ")...");
            }

            // Full IP sync path via AddComputerManually
            RunForDevice(adb, serial, "shell am force-stop com.limelight.noir", 4000);
            Thread.Sleep(350);
            var addIntent = RunForDevice(adb, serial, "shell am start -n com.limelight.noir/com.limelight.preferences.AddComputerManually", 5000);
            if (!addIntent.Success) return new ActionResult { Success = false, Message = addIntent.ErrorSummary };
            Thread.Sleep(900);

            var dAdd = DumpUi(adb, serial, "aud_add.xml");
            if (dAdd != null)
            {
                var edit = dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/hostTextView']");
                var ok = dAdd.SelectSingleNode("//node[@resource-id='com.limelight.noir:id/addPcButton']");
                if (edit != null)
                {
                    int[] ec = GetCenter(GetAttr(edit, "bounds"));
                    if (ec != null)
                    {
                        RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", ec[0], ec[1]), 4000);
                        Thread.Sleep(250);
                        RunForDevice(adb, serial, "shell input text " + usbIp, 4000);
                        Thread.Sleep(250);
                        RunForDevice(adb, serial, "shell input keyevent 111", 4000);
                        Thread.Sleep(250);
                    }
                }
                if (ok != null)
                {
                    int[] oc = GetCenter(GetAttr(ok, "bounds"));
                    if (oc != null)
                    {
                        RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", oc[0], oc[1]), 4000);
                        Thread.Sleep(2500);
                    }
                }
            }

            // Match exact host card on PcView
            var dPc = DumpUi(adb, serial, "aud_pc.xml");
            bool ambig;
            List<string> foundHosts;
            int[] pcPt = FindHostCardTapPoint(dPc, expectedHostName, out ambig, out foundHosts);
            if (pcPt == null && !ambig)
            {
                RunForDevice(adb, serial, "shell am start -n com.limelight.noir/com.limelight.PcView", 5000);
                Thread.Sleep(1500);
                dPc = DumpUi(adb, serial, "aud_pc2.xml");
                pcPt = FindHostCardTapPoint(dPc, expectedHostName, out ambig, out foundHosts);
            }

            if (ambig)
            {
                return new ActionResult
                {
                    Success = false,
                    NeedsManualSelection = true,
                    Message = string.Format("Artemis'te birden çok host bulundu ({0}). Lütfen '{1}' -> '{2}' seçin.", string.Join(", ", foundHosts), expectedHostName, expectedProfileName)
                };
            }

            if (pcPt == null)
            {
                return new ActionResult
                {
                    Success = false,
                    NeedsManualSelection = true,
                    Message = string.Format("Artemis'te '{0}' kartı bulunamadı. Lütfen telefonda '{0}' -> '{1}' seçin.", expectedHostName, expectedProfileName)
                };
            }

            RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", pcPt[0], pcPt[1]), 4000);
            Thread.Sleep(1700);

            var dApp = DumpUi(adb, serial, "aud_app.xml");
            var finalRes = HandleAppViewOrPin(adb, serial, dApp, usbIp, expectedHostName, expectedProfileName, logCallback);
            if (finalRes != null) return finalRes;

            return new ActionResult
            {
                Success = false,
                NeedsManualSelection = true,
                Message = string.Format("Artemis'te '{0}' profili otomatik seçilemedi — lütfen telefonda '{0}' kartına dokunun.", expectedProfileName)
            };
        }

        private ActionResult HandleAppViewOrPin(
            string adb,
            string serial,
            XmlDocument dApp,
            string usbIp,
            string expectedHostName,
            string expectedProfileName,
            Action<string> logCallback)
        {
            if (dApp == null) return null;

            // Check pairing PIN dialog first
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
                        Message = "PIN (" + expectedHostName + "): " + mPin.Groups[1].Value
                    };
                }
            }

            bool appAmbig;
            int[] appPt = FindAppProfileTapPoint(dApp, expectedProfileName, out appAmbig);
            if (appAmbig)
            {
                return new ActionResult
                {
                    Success = false,
                    NeedsManualSelection = true,
                    Message = string.Format("Artemis'te birden çok profil var ve etiketler okunamadı — lütfen telefonda '{0}' kartına dokunun.", expectedProfileName)
                };
            }

            if (appPt != null)
            {
                if (logCallback != null) logCallback("Launching '" + expectedProfileName + "'...");
                var tapRes = RunForDevice(adb, serial, string.Format("shell input tap {0} {1}", appPt[0], appPt[1]), 4000);
                if (!tapRes.Success) return new ActionResult { Success = false, Message = tapRes.ErrorSummary };
                Thread.Sleep(3000);
                return new ActionResult { Success = true, Message = "Launch requested for '" + expectedProfileName + "' (" + usbIp + ")" };
            }

            return null;
        }

        private XmlDocument DumpUi(string adb, string serial, string fileName)
        {
            var d = RunForDevice(adb, serial, "shell uiautomator dump /sdcard/" + fileName, 6000);
            if (!d.Success) return null;
            var c = RunForDevice(adb, serial, "shell cat /sdcard/" + fileName, 5000);
            if (!c.Success || string.IsNullOrWhiteSpace(c.StdOut)) return null;
            string xml = c.StdOut;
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
