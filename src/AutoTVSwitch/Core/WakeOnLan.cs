using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AutoTVSwitch.Core
{
    /// <summary>Wakes a TV of any brand from network standby with a Wake-on-LAN magic packet.</summary>
    public static class WakeOnLan
    {
        /// <summary>Parses AA:BB:CC:DD:EE:FF, AA-BB-..., or 12 plain hex digits.</summary>
        internal static byte[]? ParseMac(string? text)
        {
            var hex = new string((text ?? "").Where(c => c is not (':' or '-' or '.' or ' ')).ToArray());
            if (hex.Length != 12 || !hex.All(Uri.IsHexDigit)) return null;
            var mac = Convert.FromHexString(hex);
            return mac.All(b => b == 0) || mac.All(b => b == 0xFF) ? null : mac;
        }

        internal static string Format(byte[] mac) => string.Join(':', mac.Select(b => b.ToString("X2")));

        /// <summary>Six 0xFF bytes followed by the MAC address repeated 16 times.</summary>
        internal static byte[] BuildPacket(byte[] mac) =>
            Enumerable.Repeat((byte)0xFF, 6).Concat(Enumerable.Repeat(mac, 16).SelectMany(m => m)).ToArray();

        /// <summary>
        /// Broadcasts the packet from every active IPv4 adapter, because Windows would otherwise use only one
        /// (often a VPN or virtual switch). Returns true if at least one adapter sent it.
        /// </summary>
        public static bool Send(string macText)
        {
            var mac = ParseMac(macText);
            if (mac == null) return false;
            var packet = BuildPacket(mac);
            bool sent = false;
            foreach (var address in NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork))
            {
                try
                {
                    using var udp = new UdpClient(new IPEndPoint(address, 0)) { EnableBroadcast = true };
                    udp.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
                    sent = true;
                }
                catch (SocketException) { }
            }
            return sent;
        }
    }
}
