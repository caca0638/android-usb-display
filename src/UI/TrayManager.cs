using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AndroidUsbDisplay.UI
{
    public sealed class TrayManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ToolStripMenuItem _toggleItem;
        private readonly ToolStripMenuItem _watchdogItem;
        private Icon _currentIcon;
        private Color _currentIconColor = Color.Empty;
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

            var openItem = new ToolStripMenuItem("Paneli Aç");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += (s, e) => { if (OnShowRequested != null) OnShowRequested(); };
            menu.Items.Add(openItem);

            _toggleItem = new ToolStripMenuItem("İkinci Monitörü Başlat");
            _toggleItem.Click += (s, e) => { if (OnToggleMonitorRequested != null) OnToggleMonitorRequested(); };
            menu.Items.Add(_toggleItem);

            var amoledItem = new ToolStripMenuItem("AMOLED %38 Parlaklık");
            amoledItem.Click += (s, e) => { if (OnAmoledBrightnessRequested != null) OnAmoledBrightnessRequested(); };
            menu.Items.Add(amoledItem);

            menu.Items.Add(new ToolStripSeparator());

            _watchdogItem = new ToolStripMenuItem("Otomatik Tak-Çıkar (HDMI Modu)");
            _watchdogItem.CheckOnClick = true;
            _watchdogItem.CheckedChanged += (s, e) =>
            {
                if (OnWatchdogToggled != null) OnWatchdogToggled(_watchdogItem.Checked);
            };
            menu.Items.Add(_watchdogItem);

            menu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("Çıkış");
            exitItem.Click += (s, e) => { if (OnExitRequested != null) OnExitRequested(); };
            menu.Items.Add(exitItem);

            _currentIcon = CreateMonitorIcon(Color.FromArgb(59, 130, 246));
            _notifyIcon = new NotifyIcon
            {
                Icon = _currentIcon,
                Text = "Android USB Display - Hazir",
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

        public void UpdateState(bool isActive, bool hasWarning, string tooltipText, bool watchdogEnabled)
        {
            if (_disposed) return;

            _toggleItem.Text = isActive ? "Anında Kapat (HDMI Kes)" : "İkinci Monitörü Başlat";
            if (_watchdogItem.Checked != watchdogEnabled)
            {
                _watchdogItem.Checked = watchdogEnabled;
            }

            Color dotColor = isActive
                ? Color.FromArgb(16, 185, 129)    // Emerald active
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
                _notifyIcon.ShowBalloonTip(2500, title, text, icon);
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

                // Dark sleek monitor frame
                using (var bg = new SolidBrush(Color.FromArgb(22, 27, 38)))
                using (var border = new Pen(Color.FromArgb(148, 163, 184), 2f))
                {
                    g.FillRectangle(bg, 3, 5, 26, 18);
                    g.DrawRectangle(border, 3, 5, 26, 18);
                }

                // Stand
                using (var stand = new SolidBrush(Color.FromArgb(148, 163, 184)))
                {
                    g.FillRectangle(stand, 13, 23, 6, 3);
                    g.FillRectangle(stand, 9, 26, 14, 2);
                }

                // Glowing center status indicator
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
