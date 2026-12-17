using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AndroidUsbDisplay.Core
{
    public sealed class ApolloController
    {
        private readonly string _rootDir;
        private const string ApolloConfigDir = @"C:\Program Files\Apollo\config";
        private static readonly string LastReportPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AndroidUsbDisplay",
            "last-run-report.json");

        public ApolloController(string rootDir)
        {
            _rootDir = rootDir;
        }

        public string GetInstallScriptPath()
        {
            return Path.Combine(_rootDir, "scripts", "install.ps1");
        }

        public string GetConnectScriptPath()
        {
            return Path.Combine(_rootDir, "scripts", "connect.ps1");
        }

        public string GetExpectedHostName()
        {
            try
            {
                string conf = Path.Combine(ApolloConfigDir, "sunshine.conf");
                if (File.Exists(conf))
                {
                    var m = Regex.Match(File.ReadAllText(conf), @"^\s*sunshine_name\s*=\s*(.+)$", RegexOptions.Multiline);
                    if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
                        return m.Groups[1].Value.Trim();
                }
            }
            catch { }
            return Environment.MachineName;
        }

        public string GetVirtualDisplayProfileName()
        {
            try
            {
                string apps = Path.Combine(ApolloConfigDir, "apps.json");
                if (File.Exists(apps))
                {
                    string raw = File.ReadAllText(apps);
                    // Extract the app block that has "virtual-display": true
                    var blocks = Regex.Matches(raw, @"\{[^{}]*""virtual-display""\s*:\s*true[^{}]*\}", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                    if (blocks.Count > 0)
                    {
                        var mName = Regex.Match(blocks[0].Value, @"""name""\s*:\s*""([^""]+)""");
                        if (mName.Success) return mName.Groups[1].Value;
                    }
                }
            }
            catch { }
            return "Android USB Monitor";
        }

        public bool IsApolloSessionLogActive()
        {
            try
            {
                string logPath = Path.Combine(ApolloConfigDir, "sunshine.log");
                if (!File.Exists(logPath)) return false;

                // Read with FileShare.ReadWrite since ApolloService keeps sunshine.log open
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    if (fs.Length > 32768) fs.Seek(-32768, SeekOrigin.End);
                    string tail = sr.ReadToEnd();
                    int lastConnect = tail.LastIndexOf("CLIENT CONNECTED", StringComparison.OrdinalIgnoreCase);
                    int lastDisconnect = tail.LastIndexOf("CLIENT DISCONNECTED", StringComparison.OrdinalIgnoreCase);
                    int lastVdaRemoved = tail.LastIndexOf("Virtual Display removed successfully", StringComparison.OrdinalIgnoreCase);
                    int lastStop = Math.Max(lastDisconnect, lastVdaRemoved);
                    return lastConnect > lastStop && lastConnect >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public ApolloStatus Inspect()
        {
            var st = new ApolloStatus();
            st.Installed = Directory.Exists(ApolloConfigDir);
            st.HostName = GetExpectedHostName();
            st.VirtualProfileName = GetVirtualDisplayProfileName();

            try
            {
                using (var sc = new ServiceController("ApolloService"))
                {
                    st.ServiceState = sc.Status.ToString();
                    st.Running = (sc.Status == ServiceControllerStatus.Running);
                }
            }
            catch
            {
                st.ServiceState = st.Installed ? "Stopped" : "NotInstalled";
                st.Running = false;
            }

            try
            {
                string conf = Path.Combine(ApolloConfigDir, "sunshine.conf");
                string apps = Path.Combine(ApolloConfigDir, "apps.json");
                bool confOk = File.Exists(conf) &&
                              File.ReadAllText(conf).IndexOf("dd_config_revert_on_disconnect = enabled", StringComparison.OrdinalIgnoreCase) >= 0;
                bool appsOk = File.Exists(apps) &&
                              File.ReadAllText(apps).IndexOf("\"terminate-on-pause\"", StringComparison.OrdinalIgnoreCase) >= 0;
                st.InstantDisconnectConfigured = confOk && appsOk;
            }
            catch
            {
                st.InstantDisconnectConfigured = false;
            }

            st.HasActiveStreamSession = st.Running && IsApolloSessionLogActive();
            st.SecondaryTaskbarHidden = IsSecondaryTaskbarHidden();
            return st;
        }

        public static bool IsSecondaryTaskbarHidden()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", false))
                {
                    if (key == null) return false;
                    object val = key.GetValue("MMTaskbarEnabled");
                    return val != null && Convert.ToInt32(val) == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool ToggleSecondaryTaskbar()
        {
            bool currentlyHidden = IsSecondaryTaskbarHidden();
            int newVal = currentlyHidden ? 1 : 0;
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
            {
                if (key != null) key.SetValue("MMTaskbarEnabled", newVal, RegistryValueKind.DWord);
            }
            return newVal == 0;
        }

        public ActionResult RunInstallAndRepairElevated(string targetAdapterName)
        {
            string args = "-Encoder auto -NoPause";
            if (!string.IsNullOrWhiteSpace(targetAdapterName))
            {
                args += " -AdapterName \"" + targetAdapterName.Replace("\"", "") + "\"";
            }
            return RunElevatedInstallScript(args, false);
        }

        public ActionResult RunRevertAllElevated(string targetAdapterName)
        {
            string args = "-RevertAll -NoPause";
            if (!string.IsNullOrWhiteSpace(targetAdapterName))
            {
                args += " -AdapterName \"" + targetAdapterName.Replace("\"", "") + "\"";
            }
            return RunElevatedInstallScript(args, true);
        }

        private ActionResult RunElevatedInstallScript(string extraArgs, bool isRevert)
        {
            string scriptPath = GetInstallScriptPath();
            if (!File.Exists(scriptPath))
            {
                return new ActionResult
                {
                    Success = false,
                    Message = "install.ps1 bulunamadı / not found: " + scriptPath
                };
            }

            string userBackupPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AndroidUsbDisplay",
                "user-backup.json");

            DateTime startUtc = DateTime.UtcNow;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -UserBackupPath \"" + userBackupPath + "\" " + extraArgs,
                    Verb = "runas",
                    UseShellExecute = true
                };

                using (var proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        return new ActionResult { Success = false, Message = "Elevated process could not start." };
                    }
                    proc.WaitForExit();

                    // Apply/revert HKCU in the real logged-in user hive ONLY after UAC was approved and script completed!
                    if (proc.ExitCode == 0)
                    {
                        ApplyOrRestoreCurrentUserPrefs(userBackupPath, isRevert);
                    }

                    string summary = ReadLastReportSummary(startUtc, proc.ExitCode, isRevert);
                    return new ActionResult
                    {
                        Success = (proc.ExitCode == 0),
                        Message = summary
                    };
                }
            }
            catch (Win32Exception wex)
            {
                if (wex.NativeErrorCode == 1223) // ERROR_CANCELLED
                {
                    return new ActionResult
                    {
                        Success = false,
                        Message = Strings.CurrentLang == "tr"
                            ? "UAC onayı iptal edildi — hiçbir sistem veya kullanıcı ayarı değiştirilmedi."
                            : "UAC approval was cancelled — no system or user settings were modified."
                    };
                }
                return new ActionResult { Success = false, Message = "Win32 error (" + wex.NativeErrorCode + "): " + wex.Message };
            }
            catch (Exception ex)
            {
                return new ActionResult { Success = false, Message = "Script error: " + ex.Message };
            }
        }

        private void ApplyOrRestoreCurrentUserPrefs(string userBackupPath, bool isRevert)
        {
            try
            {
                if (isRevert)
                {
                    AppSettings.SetStartWithWindows(false, "");
                    // Restore exact saved HKCU taskbar & screensaver values from user-backup.json
                    string scriptPath = GetInstallScriptPath();
                    if (File.Exists(scriptPath))
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = "powershell.exe",
                            Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -RestoreTaskbar -UserBackupPath \"" + userBackupPath + "\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        using (var p = Process.Start(psi))
                        {
                            if (p != null) p.WaitForExit(5000);
                        }
                    }
                }
                else
                {
                    // Capture original HKCU taskbar & screensaver values before applying AMOLED protection
                    CaptureUserBackupIfMissing(userBackupPath);
                    using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
                    {
                        if (key != null) key.SetValue("MMTaskbarEnabled", 0, RegistryValueKind.DWord);
                    }
                    using (var desk = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
                    {
                        if (desk != null)
                        {
                            desk.SetValue("SCRNSAVE.EXE", @"C:\Windows\System32\scrnsave.scr", RegistryValueKind.String);
                            desk.SetValue("ScreenSaveActive", "1", RegistryValueKind.String);
                            desk.SetValue("ScreenSaveTimeOut", "600", RegistryValueKind.String);
                        }
                    }
                }
            }
            catch { }
        }

        private static void CaptureUserBackupIfMissing(string userBackupPath)
        {
            if (File.Exists(userBackupPath)) return;
            string dir = Path.GetDirectoryName(userBackupPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            object mmVal = ReadRegValue(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "MMTaskbarEnabled");
            object scrExe = ReadRegValue(@"Control Panel\Desktop", "SCRNSAVE.EXE");
            object scrAct = ReadRegValue(@"Control Panel\Desktop", "ScreenSaveActive");
            object scrOut = ReadRegValue(@"Control Panel\Desktop", "ScreenSaveTimeOut");
            object runVal = ReadRegValue(@"Software\Microsoft\Windows\CurrentVersion\Run", "AndroidUsbDisplay");

            string json = "{\n" +
                "  \"CapturedAt\": \"" + DateTime.UtcNow.ToString("o") + "\",\n" +
                "  \"MMTaskbarEnabled\": " + FormatRegJson(mmVal, true) + ",\n" +
                "  \"ScrnsaveExe\": " + FormatRegJson(scrExe, false) + ",\n" +
                "  \"ScreenSaveActive\": " + FormatRegJson(scrAct, false) + ",\n" +
                "  \"ScreenSaveTimeOut\": " + FormatRegJson(scrOut, false) + ",\n" +
                "  \"RunEntry\": " + FormatRegJson(runVal, false) + "\n" +
                "}";
            File.WriteAllText(userBackupPath, json, new System.Text.UTF8Encoding(false));
        }

        private static object ReadRegValue(string subKey, string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(subKey, false))
                {
                    return k != null ? k.GetValue(name) : null;
                }
            }
            catch { return null; }
        }

        private static string FormatRegJson(object val, bool isNumber)
        {
            if (val == null) return "{ \"Existed\": false, \"Value\": null }";
            if (isNumber) return "{ \"Existed\": true, \"Value\": " + Convert.ToInt32(val) + " }";
            string escaped = val.ToString().Replace("\\", "\\\\").Replace("\"", "\\\"");
            return "{ \"Existed\": true, \"Value\": \"" + escaped + "\" }";
        }

        private static string ReadLastReportSummary(DateTime startUtc, int exitCode, bool isRevert)
        {
            try
            {
                if (File.Exists(LastReportPath) && File.GetLastWriteTimeUtc(LastReportPath) >= startUtc.AddSeconds(-2))
                {
                    string raw = File.ReadAllText(LastReportPath);
                    var mStatus = Regex.Match(raw, @"""Status""\s*:\s*""([^""]+)""");
                    var mAdapter = Regex.Match(raw, @"""SelectedAdapter""\s*:\s*""([^""]*)""");
                    var failedMatches = Regex.Matches(raw, @"""FailedSteps""\s*:\s*\[(.*?)\]", RegexOptions.Singleline);
                    string status = mStatus.Success ? mStatus.Groups[1].Value : (exitCode == 0 ? "Succeeded" : "Failed");
                    string adapter = mAdapter.Success && !string.IsNullOrEmpty(mAdapter.Groups[1].Value) ? (" | Adapter: " + mAdapter.Groups[1].Value) : "";

                    var failedNames = new List<string>();
                    if (failedMatches.Count > 0)
                    {
                        foreach (Match sm in Regex.Matches(failedMatches[0].Groups[1].Value, @"""Step""\s*:\s*""([^""]+)"""))
                        {
                            failedNames.Add(sm.Groups[1].Value);
                        }
                    }

                    string op = isRevert ? "Revert" : "Install/Repair";
                    if (failedNames.Count > 0)
                    {
                        return string.Format("{0} -> {1}{2} | Failed: {3}", op, status, adapter, string.Join(", ", failedNames));
                    }
                    return string.Format("{0} -> {1}{2}", op, status, adapter);
                }
            }
            catch { }

            if (exitCode == 0)
                return isRevert ? "Revert completed." : "Install/Repair completed.";
            return "Interrupted or failed before report was written (exit code: " + exitCode + ").";
        }

        public static void OpenWindowsDisplaySettings()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true }); } catch { }
        }

        public static void OpenApolloWebUi(bool pinTab)
        {
            string url = pinTab ? "https://localhost:47990/pin" : "https://localhost:47990";
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
