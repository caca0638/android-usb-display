using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
        private readonly string _exePath;
        private readonly AppSettings _settings;
        private readonly AdbClient _adb;
        private readonly ApolloController _apollo;
        private readonly TrayManager _tray;
        private readonly DispatcherTimer _pollTimer;

        private bool _isBusy;
        private bool _isPolling;
        private bool _allowExit;
        private bool _suppressCheckEvents;
        private int _watchdogFailCount;
        private DateTime _watchdogNextRetryUtc = DateTime.MinValue;
        private string _watchdogConnectedIp;
        private string _activePairingPin;
        private DateTime _pairingPinExpiresUtc;
        private DateTime _lastThermalAlertUtc = DateTime.MinValue;
        private SystemSnapshot _lastSnapshot;

        // UI Elements
        private TextBlock _subtitleText;
        private Border _statusPill;
        private Ellipse _statusDot;
        private TextBlock _statusPillText;
        private Button _langBtn;
        private Button _minBtn;
        private Button _closeBtn;

        private Border _alertBanner;
        private TextBlock _alertText;
        private Button _alertActionBtn;
        private Action _currentAlertAction;

        private Button _heroBtn;
        private TextBlock _heroBtnTitle;
        private TextBlock _heroBtnSub;
        private CheckBox _adbModeCheck;
        private StackPanel _devicePickerPanel;
        private TextBlock _devicePickerLbl;
        private ComboBox _devicePickerCombo;
        private CheckBox _watchdogCheck;
        private CheckBox _startupCheck;

        private TextBlock _cardDisplayLbl;
        private TextBlock _cardDisplayMain;
        private TextBlock _cardDisplaySub;
        private TextBlock _cardUsbLbl;
        private TextBlock _cardUsbMain;
        private TextBlock _cardUsbSub;
        private TextBlock _cardDeviceLbl;
        private TextBlock _cardDeviceMain;
        private TextBlock _cardDeviceSub;
        private TextBlock _cardHealthLbl;
        private TextBlock _cardHealthMain;
        private TextBlock _cardHealthSub;

        private Button _amoledBtn;
        private Button _taskbarToggleBtn;
        private Button _dpiBtn;
        private Button _repairBtn;
        private Button _revertBtn;
        private TextBlock _logTitleText;
        private Button _exitLink;
        private TextBox _logBox;

        // Color Palette (Windows 11 Dark-Glass)
        private static readonly SolidColorBrush BgCanvas = BrushOf("#0D1117");
        private static readonly SolidColorBrush BgCard = BrushOf("#161B26");
        private static readonly SolidColorBrush BgRecessed = BrushOf("#0A0D12");
        private static readonly SolidColorBrush BorderSubtle = BrushOf("#263044");
        private static readonly SolidColorBrush TextPrimary = BrushOf("#F0F6FC");
        private static readonly SolidColorBrush TextMuted = BrushOf("#8B949E");
        private static readonly SolidColorBrush AccentGreen = BrushOf("#10B981");
        private static readonly SolidColorBrush AccentRed = BrushOf("#EF4444");
        private static readonly SolidColorBrush AccentRedDark = BrushOf("#7F1D1D");
        private static readonly SolidColorBrush AccentBlue = BrushOf("#3B82F6");
        private static readonly SolidColorBrush AccentAmber = BrushOf("#F59E0B");
        private static readonly SolidColorBrush AccentAmberBg = BrushOf("#2A2111");

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public MainWindow(string rootDir, bool startMinimized)
        {
            _rootDir = rootDir;
            _exePath = System.IO.Path.Combine(rootDir, "AndroidUsbDisplay.exe");
            _settings = AppSettings.Load();
            Strings.SetLanguage(_settings.Language);

            _adb = new AdbClient(rootDir);
            _apollo = new ApolloController(rootDir);

            Title = "Android USB Display";
            Width = 440;
            Height = 720;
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
                    DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                    int round = 2;
                    DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
                }
                catch { }
            };

            BuildUi();
            ApplyStaticLanguage();
            SyncSettingsToCheckboxes();

            _tray = new TrayManager();
            _tray.OnShowRequested += () => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            _tray.OnToggleMonitorRequested += () => Dispatcher.BeginInvoke(new Action(async () => await OnHeroToggleClickedAsync()));
            _tray.OnAmoledBrightnessRequested += () => Dispatcher.BeginInvoke(new Action(async () => await OnAmoledBrightnessClickedAsync()));
            _tray.OnWatchdogToggled += enabled => Dispatcher.BeginInvoke(new Action(() =>
            {
                _settings.WatchdogEnabled = enabled;
                _settings.Save();
                SyncSettingsToCheckboxes();
            }));
            _tray.OnExitRequested += () => Dispatcher.BeginInvoke(new Action(ExitApplication));

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _pollTimer.Tick += async (s, e) => await RefreshStatusAsync();

            Loaded += async (s, e) =>
            {
                if (!_pollTimer.IsEnabled)
                {
                    AppendLog(Strings.T("log_ready"));
                    await RefreshStatusAsync();
                    _pollTimer.Start();
                }
            };

            Closing += (s, e) =>
            {
                if (!_allowExit)
                {
                    e.Cancel = true;
                    Hide();
                    _tray.ShowBalloon("Android USB Display", Strings.T("tray_minimized_msg"), System.Windows.Forms.ToolTipIcon.Info);
                }
                else
                {
                    _pollTimer.Stop();
                    _tray.Dispose();
                }
            };
        }

        public void StartBackgroundOnly()
        {
            AppendLog(Strings.T("log_ready"));
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await RefreshStatusAsync();
                _pollTimer.Start();
            }));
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
            _pollTimer.Stop();
            _tray.Dispose();
            Close();
            Application.Current.Shutdown();
        }

        private void SyncSettingsToCheckboxes()
        {
            _suppressCheckEvents = true;
            try
            {
                _adbModeCheck.IsChecked = _settings.AutoAdbEnabled;
                _watchdogCheck.IsEnabled = _settings.AutoAdbEnabled;
                _watchdogCheck.IsChecked = _settings.AutoAdbEnabled && _settings.WatchdogEnabled;
                _startupCheck.IsChecked = _settings.StartWithWindows;
                _amoledBtn.IsEnabled = _settings.AutoAdbEnabled;
            }
            finally
            {
                _suppressCheckEvents = false;
            }
        }

        private void ApplyStaticLanguage()
        {
            _subtitleText.Text = Strings.T("subtitle");
            _langBtn.Content = Strings.CurrentLang == "tr" ? "TR | en" : "tr | EN";
            _minBtn.ToolTip = Strings.T("tip_minimize");
            _closeBtn.ToolTip = Strings.T("tip_close");

            _adbModeCheck.Content = Strings.T("chk_adb");
            _devicePickerLbl.Text = Strings.T("lbl_device_picker");
            _watchdogCheck.Content = Strings.T("chk_watchdog");
            _startupCheck.Content = Strings.T("chk_startup");

            _cardDisplayLbl.Text = Strings.T("card_display");
            _cardUsbLbl.Text = Strings.T("card_usb");
            _cardDeviceLbl.Text = Strings.T("card_device");
            _cardHealthLbl.Text = Strings.T("card_health");

            _amoledBtn.Content = Strings.T("btn_amoled");
            _dpiBtn.Content = Strings.T("btn_dpi");
            _repairBtn.Content = Strings.T("btn_repair");
            _revertBtn.Content = Strings.T("btn_revert");
            _logTitleText.Text = Strings.T("log_title");
            _exitLink.Content = Strings.T("btn_exit");

            if (_tray != null) _tray.RefreshLanguage();
            if (_lastSnapshot != null) RenderSnapshot(_lastSnapshot);
        }

        private void BuildUi()
        {
            var outerBorder = new Border
            {
                Background = BgCanvas,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1)
            };

            var rootStack = new Grid { Margin = new Thickness(16, 13, 16, 14) };
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Header
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Alert Banner
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Hero Card
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 3: Telemetry 2x2
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4: Quick Tools
            rootStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 5: Log

            // === 0. HEADER (Draggable) ===
            var header = new Grid { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent };
            header.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel { Orientation = Orientation.Vertical };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = "Android USB Display",
                Foreground = TextPrimary,
                FontSize = 15.5,
                FontWeight = FontWeights.SemiBold
            });

            _statusPill = new Border
            {
                Margin = new Thickness(8, 1, 0, 0),
                Padding = new Thickness(7, 2, 7, 2),
                CornerRadius = new CornerRadius(10),
                Background = BrushOf("#1E293B"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var pillRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _statusDot = new Ellipse { Width = 7, Height = 7, Fill = AccentBlue, Margin = new Thickness(0, 0, 5, 0) };
            _statusPillText = new TextBlock { Text = Strings.T("status_checking"), Foreground = TextPrimary, FontSize = 10, FontWeight = FontWeights.SemiBold };
            pillRow.Children.Add(_statusDot);
            pillRow.Children.Add(_statusPillText);
            _statusPill.Child = pillRow;
            titleRow.Children.Add(_statusPill);

            titleStack.Children.Add(titleRow);
            _subtitleText = new TextBlock
            {
                Foreground = TextMuted,
                FontSize = 10,
                Margin = new Thickness(0, 2, 0, 0)
            };
            titleStack.Children.Add(_subtitleText);
            Grid.SetColumn(titleStack, 0);
            header.Children.Add(titleStack);

            var winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            _langBtn = CreateHeaderButton("TR | en", "Türkçe / English");
            _langBtn.Width = 52;
            _langBtn.FontSize = 10;
            _langBtn.Click += (s, e) =>
            {
                string next = Strings.CurrentLang == "tr" ? "en" : "tr";
                Strings.SetLanguage(next);
                _settings.Language = next;
                _settings.Save();
                ApplyStaticLanguage();
            };
            _minBtn = CreateHeaderButton("—", "");
            _minBtn.Click += (s, e) => Hide();
            _closeBtn = CreateHeaderButton("✕", "");
            _closeBtn.Click += (s, e) => Close();
            winBtns.Children.Add(_langBtn);
            winBtns.Children.Add(_minBtn);
            winBtns.Children.Add(_closeBtn);
            Grid.SetColumn(winBtns, 1);
            header.Children.Add(winBtns);

            Grid.SetRow(header, 0);
            rootStack.Children.Add(header);

            // === 1. SMART ALERT BANNER ===
            _alertBanner = new Border
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(10, 8, 10, 8),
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
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_alertText, 0);
            alertGrid.Children.Add(_alertText);

            _alertActionBtn = CreateSmallButton("Apply", AccentAmber, BrushOf("#111827"));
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
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(13),
                CornerRadius = new CornerRadius(12),
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1)
            };
            var heroStack = new StackPanel();

            _heroBtn = new Button
            {
                Height = 52,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(0),
                Background = AccentGreen,
                Foreground = Brushes.White
            };
            ApplyRoundedButtonTemplate(_heroBtn, 10);

            var heroBtnStack = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
            _heroBtnTitle = new TextBlock
            {
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _heroBtnSub = new TextBlock
            {
                FontSize = 10,
                Foreground = BrushOf("#D1FAE5"),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            heroBtnStack.Children.Add(_heroBtnTitle);
            heroBtnStack.Children.Add(_heroBtnSub);
            _heroBtn.Content = heroBtnStack;
            _heroBtn.Click += async (s, e) => await OnHeroToggleClickedAsync();
            heroStack.Children.Add(_heroBtn);

            // 3 Persistent Settings Toggles
            _adbModeCheck = new CheckBox { Foreground = TextPrimary, FontSize = 10.5, Margin = new Thickness(2, 10, 0, 0), Cursor = Cursors.Hand };
            _adbModeCheck.Checked += async (s, e) => await OnAdbModeChangedAsync(true);
            _adbModeCheck.Unchecked += async (s, e) => await OnAdbModeChangedAsync(false);
            heroStack.Children.Add(_adbModeCheck);

            // Multi-device serial picker (visible whenever > 1 ADB device is connected or a device is pinned)
            _devicePickerPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 6, 0, 0), Visibility = Visibility.Collapsed };
            _devicePickerLbl = new TextBlock { Foreground = TextMuted, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            _devicePickerCombo = new ComboBox { Width = 240, Height = 24, FontSize = 10.5 };
            _devicePickerCombo.SelectionChanged += async (s, e) =>
            {
                if (_suppressCheckEvents) return;
                var sel = _devicePickerCombo.SelectedItem as AdbDeviceEntry;
                if (sel != null && !string.Equals(_settings.SelectedDeviceSerial, sel.Serial, StringComparison.OrdinalIgnoreCase))
                {
                    _settings.SelectedDeviceSerial = sel.Serial;
                    _settings.Save();
                    AppendLog("Pinned ADB device -> " + sel.DisplayLabel);
                    await RefreshStatusAsync();
                }
            };
            _devicePickerPanel.Children.Add(_devicePickerLbl);
            _devicePickerPanel.Children.Add(_devicePickerCombo);
            heroStack.Children.Add(_devicePickerPanel);

            _watchdogCheck = new CheckBox { Foreground = TextMuted, FontSize = 10.5, Margin = new Thickness(2, 5, 0, 0), Cursor = Cursors.Hand };
            _watchdogCheck.Checked += (s, e) => { if (_suppressCheckEvents) return; _settings.WatchdogEnabled = true; _settings.Save(); AppendLog("HDMI Watchdog -> ON"); };
            _watchdogCheck.Unchecked += (s, e) => { if (_suppressCheckEvents) return; _settings.WatchdogEnabled = false; _settings.Save(); AppendLog("HDMI Watchdog -> OFF"); };
            heroStack.Children.Add(_watchdogCheck);

            _startupCheck = new CheckBox { Foreground = TextMuted, FontSize = 10.5, Margin = new Thickness(2, 5, 0, 0), Cursor = Cursors.Hand };
            _startupCheck.Checked += (s, e) => OnStartupToggled(true);
            _startupCheck.Unchecked += (s, e) => OnStartupToggled(false);
            heroStack.Children.Add(_startupCheck);

            heroCard.Child = heroStack;
            Grid.SetRow(heroCard, 2);
            rootStack.Children.Add(heroCard);

            // === 3. 2x2 LIVE TELEMETRY GRID ===
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var c1 = CreateTelemetryCard(out _cardDisplayLbl, out _cardDisplayMain, out _cardDisplaySub);
            Grid.SetRow(c1, 0); Grid.SetColumn(c1, 0); grid.Children.Add(c1);

            var c2 = CreateTelemetryCard(out _cardUsbLbl, out _cardUsbMain, out _cardUsbSub);
            Grid.SetRow(c2, 0); Grid.SetColumn(c2, 2); grid.Children.Add(c2);

            var c3 = CreateTelemetryCard(out _cardDeviceLbl, out _cardDeviceMain, out _cardDeviceSub);
            Grid.SetRow(c3, 2); Grid.SetColumn(c3, 0); grid.Children.Add(c3);

            var c4 = CreateTelemetryCard(out _cardHealthLbl, out _cardHealthMain, out _cardHealthSub);
            Grid.SetRow(c4, 2); Grid.SetColumn(c4, 2); grid.Children.Add(c4);

            Grid.SetRow(grid, 3);
            rootStack.Children.Add(grid);

            // === 4. QUICK TOOLS ===
            var toolsGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            toolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            toolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(7) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(7) });
            toolsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _amoledBtn = CreateToolButton("");
            _amoledBtn.Click += async (s, e) => await OnAmoledBrightnessClickedAsync();
            Grid.SetRow(_amoledBtn, 0); Grid.SetColumn(_amoledBtn, 0); toolsGrid.Children.Add(_amoledBtn);

            _taskbarToggleBtn = CreateToolButton("");
            _taskbarToggleBtn.Click += (s, e) =>
            {
                bool hidden = ApolloController.ToggleSecondaryTaskbar();
                _taskbarToggleBtn.Content = hidden ? Strings.T("btn_taskbar_hidden") : Strings.T("btn_taskbar_shown");
                AppendLog(hidden ? "AMOLED: 2nd display taskbar hidden." : "2nd display taskbar restored.");
            };
            Grid.SetRow(_taskbarToggleBtn, 0); Grid.SetColumn(_taskbarToggleBtn, 2); toolsGrid.Children.Add(_taskbarToggleBtn);

            _dpiBtn = CreateToolButton("");
            _dpiBtn.Click += (s, e) => ApolloController.OpenWindowsDisplaySettings();
            Grid.SetRow(_dpiBtn, 2); Grid.SetColumn(_dpiBtn, 0); toolsGrid.Children.Add(_dpiBtn);

            _repairBtn = CreateToolButton("");
            _repairBtn.Click += async (s, e) => await RunInstallOrRevertAsync(false);
            Grid.SetRow(_repairBtn, 2); Grid.SetColumn(_repairBtn, 2); toolsGrid.Children.Add(_repairBtn);

            _revertBtn = CreateToolButton("");
            _revertBtn.Height = 30;
            _revertBtn.Foreground = TextMuted;
            _revertBtn.Background = BrushOf("#131823");
            _revertBtn.Click += async (s, e) => await OnRevertAllClickedAsync();
            Grid.SetRow(_revertBtn, 4); Grid.SetColumn(_revertBtn, 0); Grid.SetColumnSpan(_revertBtn, 3);
            toolsGrid.Children.Add(_revertBtn);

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
            _logTitleText = new TextBlock { Foreground = TextMuted, FontSize = 9.5, FontWeight = FontWeights.SemiBold };
            logHeader.Children.Add(_logTitleText);

            _exitLink = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = TextMuted,
                FontSize = 9.5,
                Cursor = Cursors.Hand,
                Padding = new Thickness(4, 0, 4, 0)
            };
            _exitLink.Click += (s, e) => ExitApplication();
            logHeader.Children.Add(_exitLink);
            DockPanel.SetDock(logHeader, Dock.Top);
            logDock.Children.Add(logHeader);

            _logBox = new TextBox
            {
                Background = Brushes.Transparent,
                Foreground = BrushOf("#9CA3AF"),
                BorderThickness = new Thickness(0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 9.5,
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

        private async Task OnAdbModeChangedAsync(bool enabled)
        {
            if (_suppressCheckEvents) return;
            _settings.AutoAdbEnabled = enabled;
            if (!enabled) _settings.WatchdogEnabled = false;
            _settings.Save();
            SyncSettingsToCheckboxes();
            AppendLog(enabled ? "Mode -> Full Auto (ADB)" : "Mode -> Safe Mode (Zero ADB)");
            await RefreshStatusAsync();
        }

        private void OnStartupToggled(bool enabled)
        {
            if (_suppressCheckEvents) return;
            string targetExe = File.Exists(_exePath) ? _exePath : System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (AppSettings.SetStartWithWindows(enabled, targetExe))
            {
                _settings.StartWithWindows = enabled;
                _settings.Save();
                AppendLog(enabled ? "Windows Startup (Tray --minimized) -> ON" : "Windows Startup -> OFF");
            }
        }

        private async Task RunInstallOrRevertAsync(bool isRevert)
        {
            if (_isBusy) return;
            _isBusy = true;
            _repairBtn.IsEnabled = false;
            _revertBtn.IsEnabled = false;
            try
            {
                string adapter = (_lastSnapshot != null && _lastSnapshot.UsbNetwork != null && _lastSnapshot.UsbNetwork.Found)
                    ? _lastSnapshot.UsbNetwork.AdapterName
                    : "";

                if (!string.IsNullOrEmpty(adapter))
                {
                    AppendLog((isRevert ? "Revert" : "Install/Repair") + " -> Adapter: " + adapter);
                }

                var res = await Task.Run(() => isRevert
                    ? _apollo.RunRevertAllElevated(adapter)
                    : _apollo.RunInstallAndRepairElevated(adapter));

                AppendLog((res.Success ? "[OK] " : "[INFO/FAIL] ") + res.Message);

                if (isRevert && res.Success)
                {
                    _settings.StartWithWindows = false;
                    _settings.LastSyncedIp = "";
                    _settings.Save();
                    SyncSettingsToCheckboxes();
                }
            }
            catch (Exception ex)
            {
                AppendLog("[ERR] " + ex.Message);
            }
            finally
            {
                _isBusy = false;
                _repairBtn.IsEnabled = true;
                _revertBtn.IsEnabled = true;
            }
            await RefreshStatusAsync();
        }

        private async Task OnRevertAllClickedAsync()
        {
            var ans = MessageBox.Show(
                Strings.T("revert_confirm_msg"),
                Strings.T("revert_confirm_title"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (ans == MessageBoxResult.Yes)
            {
                await RunInstallOrRevertAsync(true);
            }
        }

        private async Task RefreshStatusAsync()
        {
            if (_isPolling) return;
            _isPolling = true;
            try
            {
                bool allowAdb = _settings.AutoAdbEnabled;
                var snap = await Task.Run(() => CaptureSnapshot(allowAdb));
                _lastSnapshot = snap;
                RenderSnapshot(snap);

                // 40°C Thermal Protection Alert (with 15-minute cooldown so it never spams)
                if (allowAdb && snap.Android != null && snap.Android.Connected && snap.Android.BatteryTempC >= 40.0)
                {
                    if ((DateTime.UtcNow - _lastThermalAlertUtc).TotalMinutes >= 15)
                    {
                        _lastThermalAlertUtc = DateTime.UtcNow;
                        string warnMsg = Strings.F("thermal_msg_fmt", snap.Android.BatteryTempC);
                        AppendLog("[THERMAL] " + warnMsg);
                        _tray.ShowBalloon(Strings.T("thermal_title"), warnMsg, System.Windows.Forms.ToolTipIcon.Warning);
                    }
                }

                // Controlled Watchdog retry with backoff (15s, 30s, 60s; max 3 attempts; resets on unplug!)
                if (_settings.AutoAdbEnabled && _settings.WatchdogEnabled && !_isBusy)
                {
                    string curIp = (snap.UsbNetwork != null && snap.UsbNetwork.Found && !snap.UsbNetwork.IsApipa)
                        ? snap.UsbNetwork.IpAddress : null;

                    if (string.IsNullOrEmpty(curIp))
                    {
                        if (!string.IsNullOrEmpty(_watchdogConnectedIp) || _watchdogFailCount > 0)
                        {
                            _watchdogConnectedIp = null;
                            _watchdogFailCount = 0;
                            _watchdogNextRetryUtc = DateTime.MinValue;
                            AppendLog("[Watchdog] USB disconnected (retry state reset).");
                        }
                    }
                    else if (!snap.IsAndroidSessionActive && !snap.IsStaleVirtualDisplay && !snap.IsSubnetMismatch &&
                             snap.Apollo.Running && snap.Android.Connected && !snap.Android.SelectionRequired)
                    {
                        if (curIp != _watchdogConnectedIp && _watchdogFailCount < 3 && DateTime.UtcNow >= _watchdogNextRetryUtc)
                        {
                            AppendLog("[Watchdog] USB -> " + curIp);
                            bool connectedOk = await OnHeroToggleClickedAsync();
                            if (connectedOk)
                            {
                                _watchdogConnectedIp = curIp;
                                _watchdogFailCount = 0;
                                _watchdogNextRetryUtc = DateTime.MinValue;
                            }
                            else
                            {
                                _watchdogFailCount++;
                                if (_watchdogFailCount < 3)
                                {
                                    int waitSec = _watchdogFailCount == 1 ? 15 : 30;
                                    _watchdogNextRetryUtc = DateTime.UtcNow.AddSeconds(waitSec);
                                    AppendLog(Strings.F("log_watchdog_retry_fmt", _watchdogFailCount, waitSec));
                                }
                                else
                                {
                                    AppendLog(Strings.T("log_watchdog_paused"));
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog("Poll error: " + ex.Message);
            }
            finally
            {
                _isPolling = false;
            }
        }

        private SystemSnapshot CaptureSnapshot(bool allowAdb)
        {
            var displays = DisplayMonitor.GetActiveDisplays();
            DisplayInfo primary, apolloVirtual;
            System.Collections.Generic.List<DisplayInfo> otherPhysical;
            DisplayMonitor.ClassifyDisplays(displays, out primary, out apolloVirtual, out otherPhysical);

            return new SystemSnapshot
            {
                PrimaryDisplay = primary,
                ApolloVirtualDisplay = apolloVirtual,
                OtherPhysicalDisplays = otherPhysical,
                UsbNetwork = NetworkManager.Inspect(),
                Android = _adb.InspectDevice(allowAdb, _settings.SelectedDeviceSerial),
                Apollo = _apollo.Inspect()
            };
        }

        private void RenderSnapshot(SystemSnapshot s)
        {
            if (s == null) return;

            bool active = s.IsAndroidSessionActive;
            bool staleVda = s.IsStaleVirtualDisplay;
            bool canStop = active || staleVda;
            bool adbOn = _settings.AutoAdbEnabled;
            bool hasWarning = staleVda || s.IsSubnetMismatch || (s.UsbNetwork.Found && s.UsbNetwork.IsApipa) || !s.Apollo.Running || !s.Apollo.InstantDisconnectConfigured;

            // Header pill
            if (active)
            {
                _statusDot.Fill = AccentGreen;
                _statusPillText.Text = Strings.F("status_connected_fmt", s.ApolloVirtualDisplay.RefreshRateHz);
                _statusPill.Background = BrushOf("#064E3B");
            }
            else if (staleVda)
            {
                _statusDot.Fill = AccentAmber;
                _statusPillText.Text = Strings.T("val_stale_vda");
                _statusPill.Background = AccentAmberBg;
            }
            else if (!s.Apollo.Running)
            {
                _statusDot.Fill = AccentRed;
                _statusPillText.Text = Strings.T("status_apollo_off");
                _statusPill.Background = AccentRedDark;
            }
            else if (s.UsbNetwork.Found && !s.UsbNetwork.IsApipa && !s.IsSubnetMismatch)
            {
                _statusDot.Fill = AccentBlue;
                _statusPillText.Text = Strings.T("status_ready");
                _statusPill.Background = BrushOf("#1E3A8A");
            }
            else
            {
                _statusDot.Fill = AccentAmber;
                _statusPillText.Text = Strings.T("status_waiting");
                _statusPill.Background = AccentAmberBg;
            }

            // Hero button (decided strictly by Apollo virtual display + verified session, NEVER physical monitors!)
            if (!_isBusy)
            {
                _heroBtn.IsEnabled = true;
                if (canStop)
                {
                    _heroBtn.Background = AccentRed;
                    _heroBtnTitle.Text = Strings.T("hero_stop");
                    _heroBtnSub.Text = Strings.T("hero_stop_sub");
                    _heroBtnSub.Foreground = BrushOf("#FEE2E2");
                }
                else
                {
                    _heroBtn.Background = adbOn ? AccentGreen : AccentBlue;
                    _heroBtnTitle.Text = adbOn ? Strings.T("hero_start") : Strings.T("hero_start_safe");
                    if (s.UsbNetwork.Found && !string.IsNullOrEmpty(s.UsbNetwork.IpAddress))
                    {
                        _heroBtnSub.Text = adbOn
                            ? Strings.F("hero_start_sub_ip", s.UsbNetwork.IpAddress, s.UsbNetwork.IsStaticIp ? " (Static)" : "")
                            : Strings.T("hero_start_sub_safe");
                    }
                    else
                    {
                        _heroBtnSub.Text = Strings.T("hero_start_sub_wait");
                    }
                    _heroBtnSub.Foreground = adbOn ? BrushOf("#D1FAE5") : BrushOf("#DBEAFE");
                }
            }

            // Card 1: Android Virtual Display (plus informational indicator for any physical external monitors!)
            bool hasPhysExt = s.OtherPhysicalDisplays != null && s.OtherPhysicalDisplays.Count > 0;
            if (active || staleVda)
            {
                _cardDisplayMain.Text = string.Format("{0}×{1} · {2} Hz", s.ApolloVirtualDisplay.Width, s.ApolloVirtualDisplay.Height, s.ApolloVirtualDisplay.RefreshRateHz);
                _cardDisplayMain.Foreground = active ? AccentGreen : AccentAmber;
                string extraPhys = hasPhysExt ? string.Format(" · +{0} HDMI", s.OtherPhysicalDisplays.Count) : "";
                _cardDisplaySub.Text = Strings.F("val_dpi_fmt", s.ApolloVirtualDisplay.DpiPercent, Strings.T("val_virtual")) + extraPhys;
            }
            else
            {
                _cardDisplayMain.Text = Strings.T("val_off");
                _cardDisplayMain.Foreground = TextMuted;
                if (hasPhysExt)
                {
                    var ext = s.OtherPhysicalDisplays[0];
                    _cardDisplaySub.Text = Strings.F("val_phys_ext_fmt", s.OtherPhysicalDisplays.Count, ext.Width, ext.Height);
                }
                else
                {
                    _cardDisplaySub.Text = s.PrimaryDisplay != null
                        ? Strings.F("val_primary_fmt", s.PrimaryDisplay.Width, s.PrimaryDisplay.Height, s.PrimaryDisplay.RefreshRateHz)
                        : Strings.T("val_single");
                }
            }

            // Card 2: USB Network
            if (s.UsbNetwork.Found && !s.UsbNetwork.IsApipa && !string.IsNullOrEmpty(s.UsbNetwork.IpAddress))
            {
                _cardUsbMain.Text = s.UsbNetwork.IpAddress;
                _cardUsbMain.Foreground = s.IsSubnetMismatch ? AccentAmber : TextPrimary;
                string mode = s.UsbNetwork.IsStaticIp ? Strings.T("val_static") : Strings.T("val_dhcp");
                string gwNote = s.UsbNetwork.HasDefaultGateway ? Strings.T("val_has_gw") : Strings.T("val_no_gw");
                _cardUsbSub.Text = mode + " · " + gwNote;
            }
            else if (s.UsbNetwork.Found && s.UsbNetwork.IsApipa)
            {
                _cardUsbMain.Text = Strings.T("val_apipa");
                _cardUsbMain.Foreground = AccentAmber;
                _cardUsbSub.Text = Strings.T("val_apipa_sub");
            }
            else
            {
                _cardUsbMain.Text = Strings.T("val_disconnected");
                _cardUsbMain.Foreground = TextMuted;
                _cardUsbSub.Text = Strings.T("val_enable_tether");
            }

            // Update multi-device ADB picker cleanly
            if (adbOn && s.Android.AvailableDevices != null && s.Android.AvailableDevices.Count > 1)
            {
                _suppressCheckEvents = true;
                try
                {
                    _devicePickerPanel.Visibility = Visibility.Visible;
                    _devicePickerCombo.ItemsSource = s.Android.AvailableDevices;
                    _devicePickerCombo.DisplayMemberPath = "DisplayLabel";
                    var match = s.Android.AvailableDevices.FirstOrDefault(d => string.Equals(d.Serial, _settings.SelectedDeviceSerial, StringComparison.OrdinalIgnoreCase));
                    _devicePickerCombo.SelectedItem = match;
                }
                finally { _suppressCheckEvents = false; }
            }
            else
            {
                _devicePickerPanel.Visibility = Visibility.Collapsed;
            }

            // Card 3: Android Device
            if (!adbOn)
            {
                _cardDeviceMain.Text = Strings.T("val_safe_mode");
                _cardDeviceMain.Foreground = AccentBlue;
                _cardDeviceSub.Text = Strings.T("val_safe_mode_sub");
            }
            else if (s.Android.SelectionRequired)
            {
                _cardDeviceMain.Text = Strings.T("val_adb_select");
                _cardDeviceMain.Foreground = AccentAmber;
                _cardDeviceSub.Text = Strings.T("val_adb_select_sub");
            }
            else if (s.Android.Connected)
            {
                _cardDeviceMain.Text = string.IsNullOrEmpty(s.Android.Model) ? s.Android.Serial : s.Android.Model;
                _cardDeviceMain.Foreground = TextPrimary;
                _cardDeviceSub.Text = string.Format("Android {0} · {1}", s.Android.AndroidVersion, s.Android.Serial);
            }
            else
            {
                _cardDeviceMain.Text = s.Android.AdbFound ? Strings.T("val_adb_wait") : Strings.T("val_adb_missing");
                _cardDeviceMain.Foreground = TextMuted;
                _cardDeviceSub.Text = !string.IsNullOrEmpty(s.Android.LastAdbError)
                    ? s.Android.LastAdbError
                    : (s.Android.AdbFound ? Strings.T("val_adb_wait_sub") : Strings.T("val_adb_missing_sub"));
            }

            // Card 4: AMOLED & Battery Health
            if (adbOn && s.Android.Connected && s.Android.BatteryLevel > 0)
            {
                _cardHealthMain.Text = Strings.F("val_health_fmt", s.Android.BatteryLevel, s.Android.BatteryTempC);
                if (s.Android.BatteryTempC >= 40.0) _cardHealthMain.Foreground = AccentRed;
                else if (s.Android.BatteryTempC >= 35.0) _cardHealthMain.Foreground = AccentAmber;
                else _cardHealthMain.Foreground = AccentGreen;
                _cardHealthSub.Text = Strings.F("val_bright_fmt", s.Android.BrightnessPercent, s.Android.BrightnessPercent <= 45 ? Strings.T("val_amoled_ok") : Strings.T("val_amoled_high"));
            }
            else
            {
                _cardHealthMain.Text = "—";
                _cardHealthMain.Foreground = TextMuted;
                _cardHealthSub.Text = Strings.T("val_health_wait");
            }

            _taskbarToggleBtn.Content = s.Apollo.SecondaryTaskbarHidden ? Strings.T("btn_taskbar_hidden") : Strings.T("btn_taskbar_shown");

            // Smart contextual alert banner
            if (!string.IsNullOrEmpty(_activePairingPin) && DateTime.UtcNow < _pairingPinExpiresUtc && !active)
            {
                ShowAlert(Strings.F("alert_pin_fmt", _activePairingPin), Strings.T("alert_pin_btn"), () => ApolloController.OpenApolloWebUi(true));
            }
            else if (!s.Apollo.Installed || !s.Apollo.Running)
            {
                ShowAlert(Strings.T("alert_apollo_off"), Strings.T("alert_apollo_btn"), async () => await RunInstallOrRevertAsync(false));
            }
            else if (!s.Apollo.InstantDisconnectConfigured)
            {
                ShowAlert(Strings.T("alert_instant_off"), Strings.T("alert_apply_btn"), async () => await RunInstallOrRevertAsync(false));
            }
            else if (adbOn && s.Android.SelectionRequired)
            {
                ShowAlert(Strings.T("alert_multi_adb"), Strings.T("alert_hide_btn"), HideAlert);
            }
            else if (adbOn && s.IsSubnetMismatch)
            {
                ShowAlert(Strings.F("alert_subnet_fmt", s.Android.PhoneUsbSubnet, s.UsbNetwork.SubnetPrefix), Strings.T("alert_subnet_btn"), async () => await RunInstallOrRevertAsync(false));
            }
            else if (staleVda)
            {
                ShowAlert(Strings.T("alert_stale_vda"), Strings.T("alert_hide_btn"), HideAlert);
            }
            else if (active && s.ApolloVirtualDisplay.DpiPercent <= 105)
            {
                ShowAlert(Strings.T("alert_dpi"), Strings.T("alert_dpi_btn"), () => ApolloController.OpenWindowsDisplaySettings());
            }
            else if (s.UsbNetwork.IsVpnActive)
            {
                ShowAlert(Strings.F("alert_vpn_fmt", s.UsbNetwork.ActiveVpnName), Strings.T("alert_hide_btn"), HideAlert);
            }
            else
            {
                HideAlert();
            }

            string tip = active
                ? string.Format("Android USB Display - {0}x{1} {2}Hz", s.ApolloVirtualDisplay.Width, s.ApolloVirtualDisplay.Height, s.ApolloVirtualDisplay.RefreshRateHz)
                : (s.UsbNetwork.Found ? "Android USB Display - " + s.UsbNetwork.IpAddress : "Android USB Display");
            _tray.UpdateState(canStop, hasWarning, tip, _settings.WatchdogEnabled, adbOn);
        }

        private async Task<bool> OnHeroToggleClickedAsync()
        {
            if (_isBusy) return false;
            _isBusy = true;
            _heroBtn.IsEnabled = false;
            bool actionVerified = false;

            try
            {
                var snap = _lastSnapshot ?? await Task.Run(() => CaptureSnapshot(_settings.AutoAdbEnabled));

                if (snap.IsAndroidSessionActive || snap.IsStaleVirtualDisplay)
                {
                    if (!_settings.AutoAdbEnabled)
                    {
                        AppendLog(Strings.T("log_safe_stop"));
                        return false;
                    }
                    if (!snap.Android.Connected || string.IsNullOrEmpty(snap.Android.Serial))
                    {
                        AppendLog("[WARN] " + (snap.Android.LastAdbError ?? Strings.T("val_adb_wait")));
                        return false;
                    }

                    _heroBtnTitle.Text = Strings.T("hero_stopping");
                    _heroBtnSub.Text = Strings.T("hero_stopping_sub");
                    string targetSerial = snap.Android.Serial;
                    var res = await Task.Run(() => _adb.InstantDisconnect(targetSerial));
                    AppendLog(res.Message);

                    bool cleared = false;
                    for (int i = 0; i < 10; i++)
                    {
                        await Task.Delay(500);
                        var check = await Task.Run(() => CaptureSnapshot(false));
                        if (check.ApolloVirtualDisplay == null && !check.IsSessionVerified)
                        {
                            cleared = true;
                            break;
                        }
                    }
                    actionVerified = cleared;
                    AppendLog(cleared ? Strings.T("log_closed_ok") : Strings.T("log_closed_warn"));
                }
                else
                {
                    // Manual click resets watchdog backoff cleanly
                    _watchdogFailCount = 0;
                    _watchdogNextRetryUtc = DateTime.MinValue;

                    if (!snap.Apollo.Running)
                    {
                        AppendLog(Strings.T("alert_apollo_off"));
                        return false;
                    }

                    // Safe Mode (Zero ADB)
                    if (!_settings.AutoAdbEnabled)
                    {
                        if (snap.UsbNetwork.Found && !snap.UsbNetwork.IsApipa && !string.IsNullOrEmpty(snap.UsbNetwork.IpAddress))
                        {
                            try { Clipboard.SetText(snap.UsbNetwork.IpAddress); } catch { }
                            AppendLog(Strings.F("log_safe_copied_fmt", snap.UsbNetwork.IpAddress));
                        }
                        else
                        {
                            AppendLog(Strings.T("val_enable_tether"));
                        }
                        return false;
                    }

                    if (snap.Android.SelectionRequired)
                    {
                        AppendLog("[WARN] " + Strings.T("alert_multi_adb"));
                        return false;
                    }

                    // Full Auto Mode (ADB opted in)
                    _heroBtnTitle.Text = Strings.T("hero_connecting");
                    _heroBtnSub.Text = Strings.T("hero_connecting_sub");

                    string targetSerial = snap.Android.Serial;
                    if ((!snap.UsbNetwork.Found || snap.UsbNetwork.IsApipa) && snap.Android.Connected && !string.IsNullOrEmpty(targetSerial))
                    {
                        var healRes = await Task.Run(() => _adb.HealUsbTethering(targetSerial));
                        AppendLog(healRes.Message);
                        snap = await Task.Run(() => CaptureSnapshot(true));
                    }

                    if (!snap.UsbNetwork.Found || snap.UsbNetwork.IsApipa || string.IsNullOrEmpty(snap.UsbNetwork.IpAddress))
                    {
                        AppendLog(Strings.T("val_enable_tether"));
                        return false;
                    }

                    if (snap.IsSubnetMismatch)
                    {
                        AppendLog(Strings.F("alert_subnet_fmt", snap.Android.PhoneUsbSubnet, snap.UsbNetwork.SubnetPrefix));
                        return false;
                    }

                    if (!snap.Android.Connected || string.IsNullOrEmpty(snap.Android.Serial))
                    {
                        try { Clipboard.SetText(snap.UsbNetwork.IpAddress); } catch { }
                        AppendLog(Strings.F("log_safe_copied_fmt", snap.UsbNetwork.IpAddress));
                        return false;
                    }

                    // Auto-pin single connected serial once confirmed
                    if (string.IsNullOrWhiteSpace(_settings.SelectedDeviceSerial))
                    {
                        _settings.SelectedDeviceSerial = snap.Android.Serial;
                        _settings.Save();
                    }

                    string ip = snap.UsbNetwork.IpAddress;
                    string hostName = snap.Apollo.HostName;
                    string profileName = snap.Apollo.VirtualProfileName;
                    bool skipIpEntry = string.Equals(ip, _settings.LastSyncedIp, StringComparison.OrdinalIgnoreCase);

                    var res = await Task.Run(() => _adb.ConnectStream(
                        snap.Android.Serial,
                        ip,
                        hostName,
                        profileName,
                        skipIpEntry,
                        msg => Dispatcher.BeginInvoke(new Action(() => AppendLog(msg)))));
                    AppendLog(res.Message);

                    if (!string.IsNullOrEmpty(res.PairingPin))
                    {
                        _activePairingPin = res.PairingPin;
                        _pairingPinExpiresUtc = DateTime.UtcNow.AddSeconds(90);
                        ApolloController.OpenApolloWebUi(true);
                        return false;
                    }

                    if (res.Success)
                    {
                        // Verify REAL active Apollo session before saving LastSyncedIp!
                        bool sessionVerified = false;
                        for (int i = 0; i < 12; i++)
                        {
                            await Task.Delay(500);
                            var verifySnap = await Task.Run(() => CaptureSnapshot(true));
                            if (verifySnap.IsAndroidSessionActive)
                            {
                                sessionVerified = true;
                                break;
                            }
                        }

                        if (sessionVerified)
                        {
                            _activePairingPin = null;
                            actionVerified = true;
                            if (_settings.LastSyncedIp != ip)
                            {
                                _settings.LastSyncedIp = ip;
                                _settings.Save();
                            }
                            AppendLog("[OK] Verified active Apollo virtual display session (" + ip + ").");
                        }
                        else
                        {
                            AppendLog(Strings.T("log_session_unverified"));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog("[ERR] " + ex.Message);
            }
            finally
            {
                _isBusy = false;
            }
            await RefreshStatusAsync();
            return actionVerified;
        }

        private async Task OnAmoledBrightnessClickedAsync()
        {
            if (!_settings.AutoAdbEnabled)
            {
                AppendLog(Strings.T("log_need_adb"));
                return;
            }
            string serial = (_lastSnapshot != null && _lastSnapshot.Android != null && _lastSnapshot.Android.Connected)
                ? _lastSnapshot.Android.Serial
                : _settings.SelectedDeviceSerial;
            var res = await Task.Run(() => _adb.SetAmoledSafeBrightness(serial, 38));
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

        private static Border CreateTelemetryCard(out TextBlock labelText, out TextBlock mainText, out TextBlock subText)
        {
            var card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 9, 11, 9)
            };
            var stack = new StackPanel();
            labelText = new TextBlock
            {
                Foreground = TextMuted,
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 3)
            };
            mainText = new TextBlock
            {
                Text = "—",
                Foreground = TextPrimary,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            subText = new TextBlock
            {
                Text = "",
                Foreground = TextMuted,
                FontSize = 9.5,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(labelText);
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
                Height = 34,
                Background = BrushOf("#1C2333"),
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                FontSize = 10.5,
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
                FontSize = 10,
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
                Height = 25,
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
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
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
