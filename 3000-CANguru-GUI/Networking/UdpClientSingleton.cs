using System.ComponentModel;
using System.Diagnostics;
using System.Net;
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
        CANguru.Networking.BridgeSession.IgnoreConnectionReset(_client);

        _remote = new IPEndPoint(
            ProtocolConfig.BridgeIP,
            ProtocolConstants.BRIDGE_PORT
        );
    }

    public void SendBroadcast(byte[] packet)
    {
        if (IsDesigner)
            return;

        _client.Send(packet, packet.Length,
            new IPEndPoint(IPAddress.Broadcast, ProtocolConfig.BridgePort));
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
