using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using AndroidUsbDisplay.UI;

namespace AndroidUsbDisplay
{
    public static class Program
    {
        private const string MutexName = @"Local\AndroidUsbDisplay_SingleInstance_v3";
        private const string ShowEventName = @"Local\AndroidUsbDisplay_ShowEvent_v3";

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [STAThread]
        public static void Main(string[] args)
        {
            // Per-Monitor DPI Awareness for razor-sharp WPF text on 125%-175% displays
            try { SetProcessDpiAwareness(2); } catch { }

            bool startMinimized = args != null && args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    if (!startMinimized)
                    {
                        try
                        {
                            using (var ev = EventWaitHandle.OpenExisting(ShowEventName))
                            {
                                ev.Set();
                            }
                        }
                        catch { }
                    }
                    return;
                }

                string rootDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!Directory.Exists(Path.Combine(rootDir, "scripts")))
                {
                    var parent = Directory.GetParent(rootDir.TrimEnd('\\'));
                    if (parent != null && Directory.Exists(Path.Combine(parent.FullName, "scripts")))
                        rootDir = parent.FullName;
                }

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogFatal(e.ExceptionObject as Exception);
                app.DispatcherUnhandledException += (s, e) =>
                {
                    LogFatal(e.Exception);
                    e.Handled = true;
                };

                var mainWindow = new MainWindow(rootDir, startMinimized);

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (var cts = new CancellationTokenSource())
                {
                    Task.Run(() =>
                    {
                        var handles = new WaitHandle[] { showEvent, cts.Token.WaitHandle };
                        while (!cts.IsCancellationRequested)
                        {
                            int idx = WaitHandle.WaitAny(handles);
                            if (idx == 0)
                            {
                                mainWindow.Dispatcher.BeginInvoke(new Action(() => mainWindow.RestoreFromTray()));
                            }
                            else
                            {
                                break;
                            }
                        }
                    });

                    if (!startMinimized)
                    {
                        mainWindow.Show();
                    }
                    else
                    {
                        // Initialize polling & tray silently without popping window
                        mainWindow.StartBackgroundOnly();
                    }

                    app.Run();
                    cts.Cancel();
                }
            }
        }

        private static void LogFatal(Exception ex)
        {
            try
            {
                string logPath = Path.Combine(Path.GetTempPath(), "AndroidUsbDisplay_error.log");
                File.AppendAllText(logPath, string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}", DateTime.Now, ex, Environment.NewLine));
            }
            catch { }
        }
    }
}
