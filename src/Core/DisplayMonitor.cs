using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AndroidUsbDisplay.Core
{
    public static class DisplayMonitor
    {
        private const int DISPLAY_DEVICE_ACTIVE = 0x00000001;
        private const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const int MDT_EFFECTIVE_DPI = 0;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        public static List<DisplayInfo> GetActiveDisplays()
        {
            var list = new List<DisplayInfo>();
            var dd = new DISPLAY_DEVICE();
            dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));

            for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++)
            {
                if ((dd.StateFlags & DISPLAY_DEVICE_ACTIVE) != 0)
                {
                    var dm = new DEVMODE();
                    dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                    if (EnumDisplaySettings(dd.DeviceName, ENUM_CURRENT_SETTINGS, ref dm))
                    {
                        int dpiPct = 100;
                        try
                        {
                            var pt = new POINT
                            {
                                X = dm.dmPositionX + (dm.dmPelsWidth / 2),
                                Y = dm.dmPositionY + (dm.dmPelsHeight / 2)
                            };
                            IntPtr hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                            if (hMon != IntPtr.Zero)
                            {
                                uint dx, dy;
                                if (GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out dx, out dy) == 0 && dx > 0)
                                {
                                    dpiPct = (int)Math.Round(dx / 96.0 * 100.0);
                                }
                            }
                        }
                        catch
                        {
                            dpiPct = 100;
                        }

                        bool isPrimary = (dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;
                        bool isApolloVirtual =
                            (!string.IsNullOrEmpty(dd.DeviceString) && dd.DeviceString.IndexOf("SudoMaker", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (!string.IsNullOrEmpty(dd.DeviceID) && dd.DeviceID.IndexOf("sudovda", StringComparison.OrdinalIgnoreCase) >= 0);

                        list.Add(new DisplayInfo
                        {
                            DeviceName = dd.DeviceName,
                            AdapterName = dd.DeviceString,
                            DeviceId = dd.DeviceID,
                            Width = dm.dmPelsWidth,
                            Height = dm.dmPelsHeight,
                            RefreshRateHz = dm.dmDisplayFrequency,
                            PosX = dm.dmPositionX,
                            PosY = dm.dmPositionY,
                            DpiPercent = dpiPct,
                            IsPrimary = isPrimary,
                            IsApolloVirtual = isApolloVirtual,
                            IsPhysicalExternal = !isPrimary && !isApolloVirtual
                        });
                    }
                }
                dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            }
            return list;
        }

        public static void ClassifyDisplays(
            List<DisplayInfo> allDisplays,
            out DisplayInfo primary,
            out DisplayInfo apolloVirtual,
            out List<DisplayInfo> otherPhysical)
        {
            primary = null;
            apolloVirtual = null;
            otherPhysical = new List<DisplayInfo>();
            if (allDisplays == null) return;

            foreach (var d in allDisplays)
            {
                if (d.IsApolloVirtual && apolloVirtual == null)
                {
                    apolloVirtual = d;
                }
                else if (d.IsPrimary && primary == null)
                {
                    primary = d;
                }
                else if (!d.IsApolloVirtual)
                {
                    otherPhysical.Add(d);
                }
            }

            if (primary == null && otherPhysical.Count > 0)
            {
                primary = otherPhysical[0];
                otherPhysical.RemoveAt(0);
            }
        }
    }
}
