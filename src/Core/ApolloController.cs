using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using Microsoft.Win32;

namespace AndroidUsbDisplay.Core
{
    public sealed class ApolloController
    {
        private readonly string _rootDir;
        private const string ApolloConfigDir = @"C:\Program Files\Apollo\config";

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

        public ApolloStatus Inspect()
        {
            var st = new ApolloStatus();
            st.Installed = Directory.Exists(ApolloConfigDir);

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

        public ActionResult LaunchInstallAndRepairElevated()
        {
            return LaunchInstallScript("-Encoder auto");
        }

        public ActionResult LaunchRevertAllElevated()
        {
            // Clean HKCU settings immediately in current user context before elevated adapter revert
            AppSettings.SetStartWithWindows(false, "");
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
                {
                    if (key != null) key.SetValue("MMTaskbarEnabled", 1, RegistryValueKind.DWord);
                }
            }
            catch { }
            return LaunchInstallScript("-RevertAll");
        }

        private ActionResult LaunchInstallScript(string extraArgs)
        {
            string scriptPath = Path.Combine(_rootDir, "scripts", "install.ps1");
            if (!File.Exists(scriptPath))
                return new ActionResult { Success = false, Message = "install.ps1 not found: " + scriptPath };

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" " + extraArgs,
                    Verb = "runas",
                    UseShellExecute = true
                };
                Process.Start(psi);
                return new ActionResult { Success = true, Message = "Elevated script started (" + extraArgs + ")." };
            }
            catch (Exception ex)
            {
                return new ActionResult { Success = false, Message = "UAC cancelled or failed: " + ex.Message };
            }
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
