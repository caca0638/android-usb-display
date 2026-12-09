using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AndroidUsbDisplay.Core;

namespace AndroidUsbDisplay.UI
{
    public sealed class TrayManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ToolStripMenuItem _openItem;
        private readonly ToolStripMenuItem _toggleItem;
        private readonly ToolStripMenuItem _amoledItem;
        private readonly ToolStripMenuItem _watchdogItem;
        private readonly ToolStripMenuItem _exitItem;
        private Icon _currentIcon;
        private Color _currentIconColor = Color.Empty;
        private bool _lastActive;
        private bool _disposed;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public event Action OnShowRequested;
        public event Action OnToggleMonitorRequested;
        public event Action OnAmoledBrightnessRequested;
        public event Action<bool> OnWatchdogToggled;
        public event Action OnExitRequested;

        public TrayManager()
        {
            var menu = new ContextMenuStrip();

            _openItem = new ToolStripMenuItem(Strings.T("tray_open"));
            _openItem.Font = new Font(_openItem.Font, FontStyle.Bold);
            _openItem.Click += (s, e) => { if (OnShowRequested != null) OnShowRequested(); };
            menu.Items.Add(_openItem);

            _toggleItem = new ToolStripMenuItem(Strings.T("tray_start"));
            _toggleItem.Click += (s, e) => { if (OnToggleMonitorRequested != null) OnToggleMonitorRequested(); };
            menu.Items.Add(_toggleItem);

            _amoledItem = new ToolStripMenuItem(Strings.T("tray_amoled"));
            _amoledItem.Click += (s, e) => { if (OnAmoledBrightnessRequested != null) OnAmoledBrightnessRequested(); };
            menu.Items.Add(_amoledItem);

            menu.Items.Add(new ToolStripSeparator());

            _watchdogItem = new ToolStripMenuItem(Strings.T("tray_watchdog"));
            _watchdogItem.CheckOnClick = true;
            _watchdogItem.CheckedChanged += (s, e) =>
            {
                if (OnWatchdogToggled != null) OnWatchdogToggled(_watchdogItem.Checked);
            };
            menu.Items.Add(_watchdogItem);

            menu.Items.Add(new ToolStripSeparator());

            _exitItem = new ToolStripMenuItem(Strings.T("tray_exit"));
            _exitItem.Click += (s, e) => { if (OnExitRequested != null) OnExitRequested(); };
            menu.Items.Add(_exitItem);

            _currentIconColor = Color.FromArgb(59, 130, 246);
            _currentIcon = CreateMonitorIcon(_currentIconColor);
            _notifyIcon = new NotifyIcon
            {
                Icon = _currentIcon,
                Text = "Android USB Display",
                ContextMenuStrip = menu,
                Visible = true
            };

            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && OnShowRequested != null)
                {
                    OnShowRequested();
                }
            };
        }

        public void RefreshLanguage()
        {
            if (_disposed) return;
            _openItem.Text = Strings.T("tray_open");
            _toggleItem.Text = _lastActive ? Strings.T("tray_stop") : Strings.T("tray_start");
            _amoledItem.Text = Strings.T("tray_amoled");
            _watchdogItem.Text = Strings.T("tray_watchdog");
            _exitItem.Text = Strings.T("tray_exit");
        }

        public void UpdateState(bool isActive, bool hasWarning, string tooltipText, bool watchdogEnabled, bool adbEnabled)
        {
            if (_disposed) return;
            _lastActive = isActive;

            _toggleItem.Text = isActive ? Strings.T("tray_stop") : Strings.T("tray_start");
            _amoledItem.Enabled = adbEnabled;
            _watchdogItem.Enabled = adbEnabled;
            if (_watchdogItem.Checked != watchdogEnabled)
            {
                _watchdogItem.Checked = watchdogEnabled;
            }

            Color dotColor = isActive
                ? Color.FromArgb(16, 185, 129)
                : (hasWarning ? Color.FromArgb(245, 158, 11) : Color.FromArgb(59, 130, 246));

            if (dotColor != _currentIconColor)
            {
                _currentIconColor = dotColor;
                var newIcon = CreateMonitorIcon(dotColor);
                var oldIcon = _currentIcon;
                _currentIcon = newIcon;
                _notifyIcon.Icon = newIcon;
                if (oldIcon != null) oldIcon.Dispose();
            }

            string safeTip = (tooltipText ?? "Android USB Display");
            if (safeTip.Length > 63) safeTip = safeTip.Substring(0, 63);
            _notifyIcon.Text = safeTip;
        }

        public void ShowBalloon(string title, string text, ToolTipIcon icon)
        {
            if (_disposed) return;
            try
            {
                _notifyIcon.ShowBalloonTip(3000, title, text, icon);
            }
            catch { }
        }

        private static Icon CreateMonitorIcon(Color accentColor)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var bg = new SolidBrush(Color.FromArgb(22, 27, 38)))
                using (var border = new Pen(Color.FromArgb(148, 163, 184), 2f))
                {
                    g.FillRectangle(bg, 3, 5, 26, 18);
                    g.DrawRectangle(border, 3, 5, 26, 18);
                }

                using (var stand = new SolidBrush(Color.FromArgb(148, 163, 184)))
                {
                    g.FillRectangle(stand, 13, 23, 6, 3);
                    g.FillRectangle(stand, 9, 26, 14, 2);
                }

                using (var glow = new SolidBrush(accentColor))
                {
                    g.FillEllipse(glow, 11, 9, 10, 10);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                if (_currentIcon != null) _currentIcon.Dispose();
            }
            catch { }
        }
    }
}
