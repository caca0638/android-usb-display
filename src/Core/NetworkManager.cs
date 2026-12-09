using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace AndroidUsbDisplay.Core
{
    public static class NetworkManager
    {
        private static readonly Regex UsbIncludeRegex = new Regex(
            @"NDIS|NCM|RNDIS|USB.*Ethernet|Android|SAMSUNG|Xiaomi|HUAWEI|OnePlus|Google.*USB|Mobile.*Network",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex UsbExcludeRegex = new Regex(
            @"Realtek|Intel|ExpressVPN|TAP|TUN|WireGuard|Hyper-V|VMware|VirtualBox|Bluetooth|Loopback",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex VpnRegex = new Regex(
            @"VPN|TAP|TUN|WireGuard|Tailscale|ZeroTier",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static UsbNetworkStatus Inspect()
        {
            var status = new UsbNetworkStatus();
            try
            {
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();

                foreach (var ni in all)
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;

                    string desc = ni.Description ?? "";
                    string name = ni.Name ?? "";

                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                        name.IndexOf("Wi-Fi", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        status.IsWifiConnected = true;
                    }

                    if (VpnRegex.IsMatch(desc) || VpnRegex.IsMatch(name))
                    {
                        status.IsVpnActive = true;
                        status.ActiveVpnName = desc;
                    }

                    if (!status.Found && UsbIncludeRegex.IsMatch(desc) && !UsbExcludeRegex.IsMatch(desc))
                    {
                        status.Found = true;
                        status.AdapterName = name;
                        status.Description = desc;

                        var ipProps = ni.GetIPProperties();
                        var ipv4Props = ipProps.GetIPv4Properties();
                        status.IsStaticIp = (ipv4Props != null && !ipv4Props.IsDhcpEnabled);
                        status.HasDefaultGateway = ipProps.GatewayAddresses != null &&
                                                   ipProps.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                                                     !g.Address.ToString().Equals("0.0.0.0"));

                        var v4 = ipProps.UnicastAddresses
                            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                            .Select(a => a.Address.ToString())
                            .FirstOrDefault(ip => !ip.StartsWith("127."));

                        if (!string.IsNullOrEmpty(v4))
                        {
                            status.IpAddress = v4;
                            status.IsApipa = v4.StartsWith("169.254.");
                        }
                    }
                }
            }
            catch
            {
                // Non-fatal; return partial status
            }
            return status;
        }
    }
}
