using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AndroidUsbDisplay.Core;

namespace AndroidUsbDisplay.UI
{
    public sealed class MainWindow : Window
    {
        private readonly string _rootDir;
        private readonly AdbClient _adb;
        private readonly ApolloController _apollo;
        private readonly TrayManager _tray;
        private readonly DispatcherTimer _pollTimer;

        private bool _isBusy;
        private bool _isPolling;
        private bool _allowExit;
        private bool _watchdogEnabled;
        private string _lastWatchdogUsbIp;
        private string _activePairingPin;
        private DateTime _pairingPinExpiresUtc;
        private SystemSnapshot _lastSnapshot;

        // UI Elements
        private Border _statusPill;
        private Ellipse _statusDot;
        private TextBlock _statusPillText;

        private Border _alertBanner;
        private TextBlock _alertText;
        private Button _alertActionBtn;
        private Action _currentAlertAction;

        private Button _heroBtn;
        private TextBlock _heroBtnTitle;
        private TextBlock _heroBtnSub;
        private CheckBox _watchdogCheck;

        private TextBlock _cardDisplayMain;
        private TextBlock _cardDisplaySub;
        private TextBlock _cardUsbMain;
        private TextBlock _cardUsbSub;
        private TextBlock _cardDeviceMain;
        private TextBlock _cardDeviceSub;
        private TextBlock _cardHealthMain;
        private TextBlock _cardHealthSub;

        private Button _taskbarToggleBtn;
        private TextBox _logBox;

        // Color Palette (Windows 11 Dark-Glass)
        private static readonly SolidColorBrush BgCanvas = BrushOf("#0D1117");
        private static readonly SolidColorBrush BgCard = BrushOf("#161B26");
        private static readonly SolidColorBrush BgRecessed = BrushOf("#0A0D12");
        private static readonly SolidColorBrush BorderSubtle = BrushOf("#263044");
        private static readonly SolidColorBrush TextPrimary = BrushOf("#F0F6FC");
        private static readonly SolidColorBrush TextMuted = BrushOf("#8B949E");
        private static readonly SolidColorBrush AccentGreen = BrushOf("#10B981");
        private static readonly SolidColorBrush AccentGreenDark = BrushOf("#065F46");
        private static readonly SolidColorBrush AccentRed = BrushOf("#EF4444");
        private static readonly SolidColorBrush AccentRedDark = BrushOf("#7F1D1D");
        private static readonly SolidColorBrush AccentBlue = BrushOf("#3B82F6");
        private static readonly SolidColorBrush AccentAmber = BrushOf("#F59E0B");
        private static readonly SolidColorBrush AccentAmberBg = BrushOf("#2A2111");

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public MainWindow(string rootDir)
        {
            _rootDir = rootDir;
            _adb = new AdbClient(rootDir);
            _apollo = new ApolloController(rootDir);

            Title = "Android USB Display";
            Width = 432;
            Height = 648;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = BgCanvas;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = new FontFamily("Segoe UI");

            SourceInitialized += (s, e) =>
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(this).Handle;
                    int dark = 1;
                    DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
                    int round = 2;
                    DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
                }
                catch { }
            };

            BuildUi();

            _tray = new TrayManager();
            _tray.OnShowRequested += () => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            _tray.OnToggleMonitorRequested += () => Dispatcher.BeginInvoke(new Action(async () => await OnHeroToggleClickedAsync()));
            _tray.OnAmoledBrightnessRequested += () => Dispatcher.BeginInvoke(new Action(async () => await OnAmoledBrightnessClickedAsync()));
            _tray.OnWatchdogToggled += enabled => Dispatcher.BeginInvoke(new Action(() =>
            {
                _watchdogEnabled = enabled;
                if (_watchdogCheck.IsChecked != enabled) _watchdogCheck.IsChecked = enabled;
                AppendLog(enabled ? "Otomatik Tak-Çıkar (HDMI Watchdog) aktif." : "Otomatik Tak-Çıkar kapatıldı.");
            }));
            _tray.OnExitRequested += () => Dispatcher.BeginInvoke(new Action(ExitApplication));

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _pollTimer.Tick += async (s, e) => await RefreshStatusAsync();

            Loaded += async (s, e) =>
            {
                AppendLog("Android USB Display v3.0 hazır (%100 Çevrimdışı Mod).");
                await RefreshStatusAsync();
                _pollTimer.Start();
            };

            Closing += (s, e) =>
            {
                if (!_allowExit)
                {
                    e.Cancel = true;
                    Hide();
                    _tray.ShowBalloon("Android USB Display", "Arka planda tepside çalışıyor. Çıkmak için tepsi ikonuna sağ tıklayın.", System.Windows.Forms.ToolTipIcon.Info);
                }
                else
                {
                    _pollTimer.Stop();
                    _tray.Dispose();
                }
            };
        }

        public void RestoreFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }

        public void ExitApplication()
        {
            _allowExit = true;
            Close();
            Application.Current.Shutdown();
        }

        private void BuildUi()
        {
            var outerBorder = new Border
            {
                Background = BgCanvas,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1)
            };

            var rootStack = new Grid { Margin = new Thickness(18, 14, 18, 16) };
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Header
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Alert Banner
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Hero Card
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 3: Telemetry 2x2
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4: Quick Tools
            rootStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 5: Log

            // === 0. HEADER (Draggable) ===
            var header = new Grid { Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent };
            header.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel { Orientation = Orientation.Vertical };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = "Android USB Display",
                Foreground = TextPrimary,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold
            });

            _statusPill = new Border
            {
                Margin = new Thickness(10, 1, 0, 0),
                Padding = new Thickness(8, 2, 8, 2),
                CornerRadius = new CornerRadius(10),
                Background = BrushOf("#1E293B"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var pillRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _statusDot = new Ellipse { Width = 7, Height = 7, Fill = AccentBlue, Margin = new Thickness(0, 0, 5, 0) };
            _statusPillText = new TextBlock { Text = "Kontrol...", Foreground = TextPrimary, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            pillRow.Children.Add(_statusDot);
            pillRow.Children.Add(_statusPillText);
            _statusPill.Child = pillRow;
            titleRow.Children.Add(_statusPill);

            titleStack.Children.Add(titleRow);
            titleStack.Children.Add(new TextBlock
            {
                Text = "120 Hz Kablolu Sanal Monitör  ·  %100 Çevrimdışı",
                Foreground = TextMuted,
                FontSize = 10.5,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(titleStack, 0);
            header.Children.Add(titleStack);

            var winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var minBtn = CreateHeaderButton("—", "Tepsiye Küçült");
            minBtn.Click += (s, e) => Hide();
            var closeBtn = CreateHeaderButton("✕", "Tepsiye Küçült (Çıkış için tepsiye sağ tıkla)");
            closeBtn.Click += (s, e) => Close();
            winBtns.Children.Add(minBtn);
            winBtns.Children.Add(closeBtn);
            Grid.SetColumn(winBtns, 1);
            header.Children.Add(winBtns);

            Grid.SetRow(header, 0);
            rootStack.Children.Add(header);

            // === 1. SMART ALERT BANNER (Collapsible) ===
            _alertBanner = new Border
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(11, 8, 11, 8),
                CornerRadius = new CornerRadius(9),
                Background = AccentAmberBg,
                BorderBrush = AccentAmber,
                BorderThickness = new Thickness(1)
            };
            var alertGrid = new Grid();
            alertGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            alertGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _alertText = new TextBlock
            {
                Foreground = BrushOf("#FDE68A"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_alertText, 0);
            alertGrid.Children.Add(_alertText);

            _alertActionBtn = CreateSmallButton("Duzelt", AccentAmber, BrushOf("#111827"));
            _alertActionBtn.Margin = new Thickness(8, 0, 0, 0);
            _alertActionBtn.Click += (s, e) => { if (_currentAlertAction != null) _currentAlertAction(); };
            Grid.SetColumn(_alertActionBtn, 1);
            alertGrid.Children.Add(_alertActionBtn);

            _alertBanner.Child = alertGrid;
            Grid.SetRow(_alertBanner, 1);
            rootStack.Children.Add(_alertBanner);

            // === 2. HERO ACTION CARD ===
            var heroCard = new Border
            {
                Margin = new Thickness(0, 0, 0, 12),
                Padding = new Thickness(14),
                CornerRadius = new CornerRadius(12),
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1)
            };
            var heroStack = new StackPanel();

            _heroBtn = new Button
            {
                Height = 54,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(0),
                Background = AccentGreen,
                Foreground = Brushes.White,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            ApplyRoundedButtonTemplate(_heroBtn, 10);

            var heroBtnStack = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
            _heroBtnTitle = new TextBlock
            {
                Text = "▶   İkinci Monitörü Başlat",
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _heroBtnSub = new TextBlock
            {
                Text = "Sabit USB IP ile anında 120 Hz bağlantı",
                FontSize = 10,
                Foreground = BrushOf("#D1FAE5"),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            heroBtnStack.Children.Add(_heroBtnTitle);
            heroBtnStack.Children.Add(_heroBtnSub);
            _heroBtn.Content = heroBtnStack;
            _heroBtn.Click += async (s, e) => await OnHeroToggleClickedAsync();
            heroStack.Children.Add(_heroBtn);

            _watchdogCheck = new CheckBox
            {
                Content = "Otomatik Tak-Çıkar (HDMI Watchdog — kablo takılınca otomatik bağlan)",
                Foreground = TextMuted,
                FontSize = 11,
                Margin = new Thickness(2, 10, 0, 0),
                Cursor = Cursors.Hand
            };
            _watchdogCheck.Checked += (s, e) => { _watchdogEnabled = true; AppendLog("HDMI Watchdog açıldı."); };
            _watchdogCheck.Unchecked += (s, e) => { _watchdogEnabled = false; AppendLog("HDMI Watchdog kapatıldı."); };
            heroStack.Children.Add(_watchdogCheck);

            heroCard.Child = heroStack;
            Grid.SetRow(heroCard, 2);
            rootStack.Children.Add(heroCard);

            // === 3. 2x2 LIVE TELEMETRY GRID ===
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var c1 = CreateTelemetryCard("İKİNCİ EKRAN", out _cardDisplayMain, out _cardDisplaySub);
            Grid.SetRow(c1, 0); Grid.SetColumn(c1, 0); grid.Children.Add(c1);

            var c2 = CreateTelemetryCard("USB KABLO HATTI", out _cardUsbMain, out _cardUsbSub);
            Grid.SetRow(c2, 0); Grid.SetColumn(c2, 2); grid.Children.Add(c2);

            var c3 = CreateTelemetryCard("ANDROID CİHAZ", out _cardDeviceMain, out _cardDeviceSub);
            Grid.SetRow(c3, 2); Grid.SetColumn(c3, 0); grid.Children.Add(c3);

            var c4 = CreateTelemetryCard("AMOLED & PİL SAĞLIĞI", out _cardHealthMain, out _cardHealthSub);
            Grid.SetRow(c4, 2); Grid.SetColumn(c4, 2); grid.Children.Add(c4);

            Grid.SetRow(grid, 3);
            rootStack.Children.Add(grid);

            // === 4. QUICK TOOLS (2x2) ===
            var toolsGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            toolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            toolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var amoledBtn = CreateToolButton("AMOLED %38 Parlaklık");
            amoledBtn.Click += async (s, e) => await OnAmoledBrightnessClickedAsync();
            Grid.SetRow(amoledBtn, 0); Grid.SetColumn(amoledBtn, 0); toolsGrid.Children.Add(amoledBtn);

            _taskbarToggleBtn = CreateToolButton("2. Ekran Görev Çubuğu: Gizli");
            _taskbarToggleBtn.Click += (s, e) =>
            {
                bool hidden = ApolloController.ToggleSecondaryTaskbar();
                _taskbarToggleBtn.Content = hidden ? "2. Ekran Görev Çubuğu: Gizli" : "2. Ekran Görev Çubuğu: Açık";
                AppendLog(hidden ? "AMOLED koruma: 2. ekranda görev çubuğu gizlendi." : "2. ekranda görev çubuğu açıldı.");
            };
            Grid.SetRow(_taskbarToggleBtn, 0); Grid.SetColumn(_taskbarToggleBtn, 2); toolsGrid.Children.Add(_taskbarToggleBtn);

            var dpiBtn = CreateToolButton("Windows Ekran Ölçeği (DPI)");
            dpiBtn.Click += (s, e) =>
            {
                ApolloController.OpenWindowsDisplaySettings();
                AppendLog("Windows Ekran Ayarları açıldı (2. ekran için %150-%175 önerilir).");
            };
            Grid.SetRow(dpiBtn, 2); Grid.SetColumn(dpiBtn, 0); toolsGrid.Children.Add(dpiBtn);

            var repairBtn = CreateToolButton("Kurulum & Stabilite Onarımı");
            repairBtn.Click += (s, e) =>
            {
                var res = _apollo.LaunchInstallAndRepairElevated();
                AppendLog(res.Message);
            };
            Grid.SetRow(repairBtn, 2); Grid.SetColumn(repairBtn, 2); toolsGrid.Children.Add(repairBtn);

            Grid.SetRow(toolsGrid, 4);
            rootStack.Children.Add(toolsGrid);

            // === 5. LIVE ACTIVITY LOG ===
            var logBorder = new Border
            {
                Background = BgRecessed,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 6, 8, 6)
            };
            var logDock = new DockPanel();
            var logHeader = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            logHeader.Children.Add(new TextBlock { Text = "AKTİVİTE GÜNLÜĞÜ", Foreground = TextMuted, FontSize = 9.5, FontWeight = FontWeights.SemiBold });
            var exitLink = new Button
            {
                Content = "Uygulamadan Çık",
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = TextMuted,
                FontSize = 9.5,
                Cursor = Cursors.Hand,
                Padding = new Thickness(4, 0, 4, 0)
            };
            exitLink.Click += (s, e) => ExitApplication();
            logHeader.Children.Add(exitLink);
            DockPanel.SetDock(logHeader, Dock.Top);
            logDock.Children.Add(logHeader);

            _logBox = new TextBox
            {
                Background = Brushes.Transparent,
                Foreground = BrushOf("#9CA3AF"),
                BorderThickness = new Thickness(0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            logDock.Children.Add(_logBox);
            logBorder.Child = logDock;

            Grid.SetRow(logBorder, 5);
            rootStack.Children.Add(logBorder);

            outerBorder.Child = rootStack;
            Content = outerBorder;
        }

        private async Task RefreshStatusAsync()
        {
            if (_isPolling) return;
            _isPolling = true;
            try
            {
                var snap = await Task.Run(() => CaptureSnapshot());
                _lastSnapshot = snap;
                RenderSnapshot(snap);

                // HDMI Watchdog logic
                if (_watchdogEnabled && !_isBusy)
                {
                    string curIp = (snap.UsbNetwork != null && snap.UsbNetwork.Found && !snap.UsbNetwork.IsApipa)
                        ? snap.UsbNetwork.IpAddress : null;

                    if (!string.IsNullOrEmpty(curIp) && curIp != _lastWatchdogUsbIp && !snap.IsMonitorActive && !snap.IsSubnetMismatch && snap.Apollo.Running)
                    {
                        _lastWatchdogUsbIp = curIp;
                        AppendLog("[Watchdog] USB kablo algilandi (" + curIp + ") -> otomatik baglaniliyor...");
                        await OnHeroToggleClickedAsync();
                    }
                    else if (string.IsNullOrEmpty(curIp) && !string.IsNullOrEmpty(_lastWatchdogUsbIp))
                    {
                        _lastWatchdogUsbIp = null;
                        AppendLog("[Watchdog] USB kablo ayrildi.");
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog("Durum okuma hatasi: " + ex.Message);
            }
            finally
            {
                _isPolling = false;
            }
        }

        private SystemSnapshot CaptureSnapshot()
        {
            var displays = DisplayMonitor.GetActiveDisplays();
            var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();
            var secondary = displays.FirstOrDefault(d => d.IsVirtual) ?? displays.FirstOrDefault(d => d != primary);

            return new SystemSnapshot
            {
                PrimaryDisplay = primary,
                SecondaryDisplay = secondary,
                UsbNetwork = NetworkManager.Inspect(),
                Android = _adb.InspectDevice(),
                Apollo = _apollo.Inspect()
            };
        }

        private void RenderSnapshot(SystemSnapshot s)
        {
            if (s == null) return;

            bool active = s.IsMonitorActive;
            bool hasWarning = s.IsSubnetMismatch || (s.UsbNetwork.Found && s.UsbNetwork.IsApipa) || !s.Apollo.Running || !s.Apollo.InstantDisconnectConfigured;

            // Header pill
            if (active)
            {
                _statusDot.Fill = AccentGreen;
                _statusPillText.Text = string.Format("BAĞLI · {0} Hz", s.SecondaryDisplay.RefreshRateHz);
                _statusPill.Background = BrushOf("#064E3B");
            }
            else if (!s.Apollo.Running)
            {
                _statusDot.Fill = AccentRed;
                _statusPillText.Text = "APOLLO KAPALI";
                _statusPill.Background = AccentRedDark;
            }
            else if (s.UsbNetwork.Found && !s.UsbNetwork.IsApipa && !s.IsSubnetMismatch)
            {
                _statusDot.Fill = AccentBlue;
                _statusPillText.Text = "HAZIR";
                _statusPill.Background = BrushOf("#1E3A8A");
            }
            else
            {
                _statusDot.Fill = AccentAmber;
                _statusPillText.Text = "KABLO BEKLENİYOR";
                _statusPill.Background = AccentAmberBg;
            }

            // Hero button
            if (!_isBusy)
            {
                _heroBtn.IsEnabled = true;
                if (active)
                {
                    _heroBtn.Background = AccentRed;
                    _heroBtnTitle.Text = "■   Anında Kapat (HDMI Kes)";
                    _heroBtnSub.Text = "Sanal ekran 1-2 saniyede kaldırılır, pencereler laptopa döner";
                    _heroBtnSub.Foreground = BrushOf("#FEE2E2");
                }
                else
                {
                    _heroBtn.Background = AccentGreen;
                    _heroBtnTitle.Text = "▶   İkinci Monitörü Başlat";
                    _heroBtnSub.Text = s.UsbNetwork.Found && !string.IsNullOrEmpty(s.UsbNetwork.IpAddress)
                        ? ("Kablolu IP: " + s.UsbNetwork.IpAddress + (s.UsbNetwork.IsStaticIp ? " (Sabit)" : ""))
                        : "USB kablo + USB İnternet Paylaşımı ile başlat";
                    _heroBtnSub.Foreground = BrushOf("#D1FAE5");
                }
            }

            // Card 1: Secondary Display
            if (active)
            {
                _cardDisplayMain.Text = string.Format("{0}×{1} · {2} Hz", s.SecondaryDisplay.Width, s.SecondaryDisplay.Height, s.SecondaryDisplay.RefreshRateHz);
                _cardDisplayMain.Foreground = AccentGreen;
                _cardDisplaySub.Text = string.Format("DPI %{0} · {1}", s.SecondaryDisplay.DpiPercent, s.SecondaryDisplay.IsVirtual ? "SudoMaker 1:1" : "Harici");
            }
            else
            {
                _cardDisplayMain.Text = "Kapalı";
                _cardDisplayMain.Foreground = TextMuted;
                _cardDisplaySub.Text = s.PrimaryDisplay != null
                    ? string.Format("Ana Ekran: {0}×{1} {2}Hz", s.PrimaryDisplay.Width, s.PrimaryDisplay.Height, s.PrimaryDisplay.RefreshRateHz)
                    : "Tek ekran aktif";
            }

            // Card 2: USB Network
            if (s.UsbNetwork.Found && !s.UsbNetwork.IsApipa && !string.IsNullOrEmpty(s.UsbNetwork.IpAddress))
            {
                _cardUsbMain.Text = s.UsbNetwork.IpAddress;
                _cardUsbMain.Foreground = s.IsSubnetMismatch ? AccentAmber : TextPrimary;
                string mode = s.UsbNetwork.IsStaticIp ? "Sabit IP" : "DHCP";
                string gwNote = s.UsbNetwork.HasDefaultGateway ? "Ağ Geçidi Var" : "Wi-Fi Korumalı";
                _cardUsbSub.Text = mode + " · " + gwNote;
            }
            else if (s.UsbNetwork.Found && s.UsbNetwork.IsApipa)
            {
                _cardUsbMain.Text = "169.254 (Takılı)";
                _cardUsbMain.Foreground = AccentAmber;
                _cardUsbSub.Text = "Başlat'a basınca otomatik onarılır";
            }
            else
            {
                _cardUsbMain.Text = "Bağlı Değil";
                _cardUsbMain.Foreground = TextMuted;
                _cardUsbSub.Text = "Telefonda USB Bağlanma açın";
            }

            // Card 3: Android Device
            if (s.Android.Connected)
            {
                _cardDeviceMain.Text = string.IsNullOrEmpty(s.Android.Model) ? "Android Cihaz" : s.Android.Model;
                _cardDeviceMain.Foreground = TextPrimary;
                _cardDeviceSub.Text = string.Format("Android {0} (API {1}) · {2}", s.Android.AndroidVersion, s.Android.ApiLevel, s.Android.ScreenSize);
            }
            else
            {
                _cardDeviceMain.Text = s.Android.AdbFound ? "ADB Bekleniyor" : "ADB Kurulu Değil";
                _cardDeviceMain.Foreground = TextMuted;
                _cardDeviceSub.Text = s.Android.AdbFound ? "USB Hata Ayıklama / Kablo kontrol" : "Kurulum & Onarım ile yüklenir";
            }

            // Card 4: AMOLED & Battery Health
            if (s.Android.Connected && s.Android.BatteryLevel > 0)
            {
                _cardHealthMain.Text = string.Format("Pil %{0} · {1:0.0} °C", s.Android.BatteryLevel, s.Android.BatteryTempC);
                if (s.Android.BatteryTempC >= 39.0) _cardHealthMain.Foreground = AccentRed;
                else if (s.Android.BatteryTempC >= 34.5) _cardHealthMain.Foreground = AccentAmber;
                else _cardHealthMain.Foreground = AccentGreen;
                _cardHealthSub.Text = string.Format("Parlaklık %{0} · {1}", s.Android.BrightnessPercent, s.Android.BrightnessPercent <= 45 ? "AMOLED Güvenli" : "Parlaklık Yüksek");
            }
            else
            {
                _cardHealthMain.Text = "—";
                _cardHealthMain.Foreground = TextMuted;
                _cardHealthSub.Text = "Cihaz bağlanınca canlı okunur";
            }

            // Taskbar toggle label
            _taskbarToggleBtn.Content = s.Apollo.SecondaryTaskbarHidden ? "2. Ekran Görev Çubuğu: Gizli" : "2. Ekran Görev Çubuğu: Açık";

            // Smart contextual alert banner (highest priority issue first)
            if (!string.IsNullOrEmpty(_activePairingPin) && DateTime.UtcNow < _pairingPinExpiresUtc && !active)
            {
                string pin = _activePairingPin;
                ShowAlert("Yeni cihaz eşleştirme PIN kodu: " + pin + " — Apollo PIN sayfasına girin.", "PIN Sayfasını Aç", () =>
                {
                    ApolloController.OpenApolloWebUi(true);
                });
            }
            else if (!s.Apollo.Installed || !s.Apollo.Running)
            {
                ShowAlert("Apollo servisi çalışmıyor. Tek tıkla kurup başlatabilirsiniz.", "Kur / Başlat", () =>
                {
                    var r = _apollo.LaunchInstallAndRepairElevated();
                    AppendLog(r.Message);
                });
            }
            else if (!s.Apollo.InstantDisconnectConfigured)
            {
                ShowAlert("Anında Kapatma (terminate-on-pause + 2.5s) ayarı henüz uygulanmamış.", "Uygula", () =>
                {
                    var r = _apollo.LaunchInstallAndRepairElevated();
                    AppendLog(r.Message);
                });
            }
            else if (s.IsSubnetMismatch)
            {
                ShowAlert(string.Format("Alt ağ uyuşmazlığı! Telefon ({0}.x) ile PC ({1}.x) farklı.", s.Android.PhoneUsbSubnet, s.UsbNetwork.SubnetPrefix), "Alt Ağı Eşitle", () =>
                {
                    var r = _apollo.LaunchInstallAndRepairElevated();
                    AppendLog(r.Message);
                });
            }
            else if (active && s.SecondaryDisplay.DpiPercent <= 105)
            {
                ShowAlert("2. ekran ölçeği %100 — küçük ekranda net okuma için %150-%175 önerilir.", "Ölçeği Aç", () =>
                {
                    ApolloController.OpenWindowsDisplaySettings();
                });
            }
            else if (s.UsbNetwork.IsVpnActive)
            {
                ShowAlert("Aktif VPN tespit edildi (" + s.UsbNetwork.ActiveVpnName + "). Bağlanamazsa 'Yerel ağ izni'ni açın.", "Gizle", HideAlert);
            }
            else
            {
                HideAlert();
            }

            // Update tray icon & tooltip
            string tip = active
                ? string.Format("Android USB Display - Bagli ({0}x{1} {2}Hz)", s.SecondaryDisplay.Width, s.SecondaryDisplay.Height, s.SecondaryDisplay.RefreshRateHz)
                : (s.UsbNetwork.Found ? "Android USB Display - Hazir (" + s.UsbNetwork.IpAddress + ")" : "Android USB Display - Kablo Bekleniyor");
            _tray.UpdateState(active, hasWarning, tip, _watchdogEnabled);
        }

        private async Task OnHeroToggleClickedAsync()
        {
            if (_isBusy) return;
            _isBusy = true;
            _heroBtn.IsEnabled = false;

            try
            {
                var snap = _lastSnapshot ?? await Task.Run(() => CaptureSnapshot());

                if (snap.IsMonitorActive)
                {
                    // === INSTANT HDMI-LIKE DISCONNECT ===
                    _heroBtnTitle.Text = "Kapatiliyor...";
                    _heroBtnSub.Text = "Artemis sonlandiriliyor ve sanal ekran temizleniyor";
                    AppendLog("Aninda kapatma baslatildi...");

                    var res = await Task.Run(() => _adb.InstantDisconnect());
                    AppendLog(res.Message);

                    // Wait up to 4 seconds for DISPLAY6 to vanish and confirm
                    bool cleared = false;
                    for (int i = 0; i < 8; i++)
                    {
                        await Task.Delay(500);
                        var check = await Task.Run(() => CaptureSnapshot());
                        if (!check.IsMonitorActive)
                        {
                            cleared = true;
                            break;
                        }
                    }

                    if (cleared)
                    {
                        AppendLog("[OK] Sanal ikinci ekran tamamen kapatildi! Tek ekrana donuldu.");
                    }
                    else
                    {
                        AppendLog("[UYARI] Sanal ekran hala aktif gorunuyor. 'Kurulum & Stabilite Onarimi' ile aninda kapanma ayarini uygulayin.");
                    }
                }
                else
                {
                    // === CONNECT 120 HZ MONITOR ===
                    _heroBtnTitle.Text = "Baglaniyor...";
                    _heroBtnSub.Text = "USB kablo ve Artemis hazirlaniyor";

                    if (!snap.Apollo.Running)
                    {
                        AppendLog("[UYARI] ApolloService calismiyor. Once 'Kurulum & Stabilite Onarimi' calistirin.");
                        return;
                    }

                    // Auto-heal USB Tethering if missing or stuck on 169.254
                    if ((!snap.UsbNetwork.Found || snap.UsbNetwork.IsApipa) && snap.Android.Connected)
                    {
                        AppendLog("USB IP yok / 169.254 — telefonun USB Tethering baglantisi tazeleniyor...");
                        await Task.Run(() => _adb.HealUsbTethering());
                        snap = await Task.Run(() => CaptureSnapshot());
                    }

                    if (!snap.UsbNetwork.Found || snap.UsbNetwork.IsApipa || string.IsNullOrEmpty(snap.UsbNetwork.IpAddress))
                    {
                        AppendLog("[BEKLENIYOR] Gecerli USB IP bulunamadi. Telefonda 'USB baglanma'yi acip tekrar deneyin.");
                        return;
                    }

                    if (snap.IsSubnetMismatch)
                    {
                        AppendLog(string.Format("[UYARI] Alt ag uyusmazligi (Telefon: {0}.x, PC: {1}.x). Ustteki 'Alt Agi Esitle' butonuna tiklayin.", snap.Android.PhoneUsbSubnet, snap.UsbNetwork.SubnetPrefix));
                        return;
                    }

                    if (!snap.Android.Connected)
                    {
                        AppendLog("ADB bagli degil — Artemis'te kablolu IP'yi manuel ekleyin: " + snap.UsbNetwork.IpAddress);
                        return;
                    }

                    string ip = snap.UsbNetwork.IpAddress;
                    var res = await Task.Run(() => _adb.ConnectStream(ip, msg => Dispatcher.BeginInvoke(new Action(() => AppendLog(msg)))));
                    AppendLog(res.Message);

                    if (!string.IsNullOrEmpty(res.PairingPin))
                    {
                        _activePairingPin = res.PairingPin;
                        _pairingPinExpiresUtc = DateTime.UtcNow.AddSeconds(90);
                        ShowAlert("Yeni cihaz eşleştirme PIN kodu: " + res.PairingPin + " — Apollo PIN sayfasına girin.", "PIN Sayfasını Aç", () =>
                        {
                            ApolloController.OpenApolloWebUi(true);
                        });
                        ApolloController.OpenApolloWebUi(true);
                    }
                    else if (res.Success)
                    {
                        _activePairingPin = null;
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog("[HATA] " + ex.Message);
            }
            finally
            {
                _isBusy = false;
            }
            await RefreshStatusAsync();
        }

        private async Task OnAmoledBrightnessClickedAsync()
        {
            var res = await Task.Run(() => _adb.SetAmoledSafeBrightness(38));
            AppendLog(res.Message);
            await RefreshStatusAsync();
        }

        private void ShowAlert(string text, string buttonText, Action onClick)
        {
            _alertText.Text = text;
            _alertActionBtn.Content = buttonText;
            _currentAlertAction = onClick;
            _alertBanner.Visibility = Visibility.Visible;
        }

        private void HideAlert()
        {
            _alertBanner.Visibility = Visibility.Collapsed;
            _currentAlertAction = null;
        }

        private void AppendLog(string message)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message);
            if (!string.IsNullOrEmpty(_logBox.Text))
                _logBox.AppendText(Environment.NewLine + line);
            else
                _logBox.AppendText(line);
            _logBox.ScrollToEnd();
        }

        private static Border CreateTelemetryCard(string label, out TextBlock mainText, out TextBlock subText)
        {
            var card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10)
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = TextMuted,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            mainText = new TextBlock
            {
                Text = "—",
                Foreground = TextPrimary,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            subText = new TextBlock
            {
                Text = "",
                Foreground = TextMuted,
                FontSize = 10,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(mainText);
            stack.Children.Add(subText);
            card.Child = stack;
            return card;
        }

        private static Button CreateToolButton(string text)
        {
            var btn = new Button
            {
                Content = text,
                Height = 36,
                Background = BrushOf("#1C2333"),
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Cursor = Cursors.Hand
            };
            ApplyRoundedButtonTemplate(btn, 8);
            return btn;
        }

        private static Button CreateSmallButton(string text, Brush bg, Brush fg)
        {
            var btn = new Button
            {
                Content = text,
                Padding = new Thickness(10, 4, 10, 4),
                Background = bg,
                Foreground = fg,
                BorderThickness = new Thickness(0),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            ApplyRoundedButtonTemplate(btn, 6);
            return btn;
        }

        private static Button CreateHeaderButton(string glyph, string tooltip)
        {
            var btn = new Button
            {
                Content = glyph,
                ToolTip = tooltip,
                Width = 28,
                Height = 26,
                Margin = new Thickness(4, 0, 0, 0),
                Background = BrushOf("#1C2333"),
                Foreground = TextMuted,
                BorderThickness = new Thickness(0),
                FontSize = 11,
                Cursor = Cursors.Hand
            };
            ApplyRoundedButtonTemplate(btn, 6);
            return btn;
        }

        private static void ApplyRoundedButtonTemplate(Button btn, double radius)
        {
            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "btnBorder";
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            template.Triggers.Add(hoverTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55));
            template.Triggers.Add(disabledTrigger);

            btn.Template = template;
        }

        private static SolidColorBrush BrushOf(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }
    }
}
