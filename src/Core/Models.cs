using System;

namespace AndroidUsbDisplay.Core
{
    public sealed class DisplayInfo
    {
        public string DeviceName { get; set; }
        public string AdapterName { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int RefreshRateHz { get; set; }
        public int PosX { get; set; }
        public int PosY { get; set; }
        public int DpiPercent { get; set; }
        public bool IsPrimary { get; set; }
        public bool IsVirtual { get; set; }
    }

    public sealed class UsbNetworkStatus
    {
        public bool Found { get; set; }
        public string AdapterName { get; set; }
        public string Description { get; set; }
        public string IpAddress { get; set; }
        public bool IsApipa { get; set; }
        public bool IsStaticIp { get; set; }
        public bool HasDefaultGateway { get; set; }
        public bool IsVpnActive { get; set; }
        public string ActiveVpnName { get; set; }
        public bool IsWifiConnected { get; set; }
        public string SubnetPrefix
        {
            get
            {
                if (string.IsNullOrEmpty(IpAddress)) return "";
                int lastDot = IpAddress.LastIndexOf('.');
                return lastDot > 0 ? IpAddress.Substring(0, lastDot) : "";
            }
        }
    }

    public sealed class AndroidDeviceStatus
    {
        public bool AdbFound { get; set; }
        public string AdbPath { get; set; }
        public bool Connected { get; set; }
        public string Serial { get; set; }
        public string Manufacturer { get; set; }
        public string Model { get; set; }
        public string AndroidVersion { get; set; }
        public string ApiLevel { get; set; }
        public string ScreenSize { get; set; }
        public int BatteryLevel { get; set; }
        public double BatteryTempC { get; set; }
        public int BrightnessPercent { get; set; }
        public string PhoneUsbIp { get; set; }
        public bool IsArtemisStreaming { get; set; }
        public bool IsArtemisInstalled { get; set; }

        public string PhoneUsbSubnet
        {
            get
            {
                if (string.IsNullOrEmpty(PhoneUsbIp)) return "";
                int lastDot = PhoneUsbIp.LastIndexOf('.');
                return lastDot > 0 ? PhoneUsbIp.Substring(0, lastDot) : "";
            }
        }
    }

    public sealed class ApolloStatus
    {
        public bool Installed { get; set; }
        public bool Running { get; set; }
        public string ServiceState { get; set; }
        public string HostName { get; set; }
        public string VirtualProfileName { get; set; }
        public bool HasActiveStreamSession { get; set; }
        public bool InstantDisconnectConfigured { get; set; }
        public bool SecondaryTaskbarHidden { get; set; }
    }

    public sealed class SystemSnapshot
    {
        public DisplayInfo PrimaryDisplay { get; set; }
        public DisplayInfo SecondaryDisplay { get; set; }
        public UsbNetworkStatus UsbNetwork { get; set; }
        public AndroidDeviceStatus Android { get; set; }
        public ApolloStatus Apollo { get; set; }

        public bool IsMonitorActive
        {
            get { return SecondaryDisplay != null; }
        }

        public bool IsSubnetMismatch
        {
            get
            {
                if (UsbNetwork == null || Android == null) return false;
                if (!UsbNetwork.Found || string.IsNullOrEmpty(UsbNetwork.SubnetPrefix)) return false;
                if (string.IsNullOrEmpty(Android.PhoneUsbSubnet)) return false;
                return !string.Equals(UsbNetwork.SubnetPrefix, Android.PhoneUsbSubnet, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    public sealed class ActionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string PairingPin { get; set; }
    }
}
