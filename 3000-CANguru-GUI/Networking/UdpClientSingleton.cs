using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

public sealed class UdpClientSingleton
{
    private static bool IsDesigner =>
        LicenseManager.UsageMode == LicenseUsageMode.Designtime ||
        Process.GetCurrentProcess().ProcessName == "devenv";

    private static readonly UdpClientSingleton _inst = new();
    public static UdpClientSingleton Instance => _inst;

    private readonly UdpClient _client;
    // Ziel aller Sendungen: zunächst Broadcast, nach dem Finden der Bridge deren Adresse
    private volatile IPEndPoint _remote;

    private UdpClientSingleton()
    {
        // Designer darf KEIN Netzwerk initialisieren
        if (IsDesigner)
            return;

        _client = new UdpClient();
        _client.Client.ReceiveTimeout = 500;
        _client.EnableBroadcast = true;
        CANguru.Networking.BridgeSession.IgnoreConnectionReset(_client);

        _remote = new IPEndPoint(
            ProtocolConfig.BridgeIP,
            ProtocolConstants.BRIDGE_PORT
        );
    }

    // Search the bridge in every network of this PC. A broadcast to 255.255.255.255 leaves
    // through ONE network card only - on a PC with cable and WLAN it sometimes went out
    // through a card without a proper address; the bridge heard it but answered to an
    // address it cannot reach, and the GUI kept searching. Therefore: one directed broadcast
    // per network (e.g. 192.168.178.255), cards with an emergency address (169.254.x.x)
    // left out; 255.255.255.255 only when no network is found.
    public void SendBroadcast(byte[] packet)
    {
        if (IsDesigner)
            return;

        var targets = DirectedBroadcasts();
        if (targets.Count == 0)
            targets.Add(IPAddress.Broadcast);
        foreach (var target in targets)
        {
            try
            {
                _client.Send(packet, packet.Length, new IPEndPoint(target, ProtocolConfig.BridgePort));
            }
            catch (SocketException)
            {
                // network not usable at the moment: try the others
            }
        }
    }

    private static List<IPAddress> DirectedBroadcasts()
    {
        var result = new List<IPAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null)
                    continue;
                byte[] ip = ua.Address.GetAddressBytes(), mask = ua.IPv4Mask.GetAddressBytes();
                if (ip[0] == 169 && ip[1] == 254)
                    continue; // emergency address: the bridge could not answer there
                var bc = new byte[4];
                for (int i = 0; i < 4; i++)
                    bc[i] = (byte)(ip[i] | ~mask[i]);
                var addr = new IPAddress(bc);
                if (!result.Contains(addr))
                    result.Add(addr);
            }
        }
        return result;
    }

    // Nach dem Finden der Bridge direkt an ihre Adresse senden statt per Broadcast
    // (ein Broadcast an 255.255.255.255 geht auf PCs mit mehreren Netzwerkkarten nur über eine)
    public void SetBridge(IPAddress bridgeIp)
    {
        _remote = new IPEndPoint(bridgeIp, ProtocolConstants.BRIDGE_PORT);
    }

    public void Send(byte[] packet)
    {
        if (IsDesigner)
            return;

        _client.Send(packet, packet.Length, _remote);
    }
}
