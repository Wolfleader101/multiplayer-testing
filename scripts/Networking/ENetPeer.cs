using Godot;

namespace MultiplayerTesting.Networking;

public class ENetPeer : INetworkPeer
{
    private const int DefaultPort = 7777;

    private readonly ENetMultiplayerPeer _peer = new();

    public void Host(int maxPlayers = 16)
    {
        var error = _peer.CreateServer(DefaultPort, maxPlayers);
        if (error != Error.Ok)
            GD.PrintErr($"[ENetPeer] CreateServer failed: {error}");
    }

    public void Join(string address, int port)
    {
        var error = _peer.CreateClient(address, port);
        if (error != Error.Ok)
            GD.PrintErr($"[ENetPeer] CreateClient failed connecting to {address}:{port} — {error}");
    }

    public void Disconnect() => _peer.Close();

    public MultiplayerPeer GetPeer() => _peer;
}
