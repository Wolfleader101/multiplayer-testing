using System;
using Godot;

namespace MultiplayerTesting.Networking;

public class ENetPeer : INetworkPeer
{
    private const int DefaultPort = 7777;

    private readonly ENetMultiplayerPeer _peer = new();

    public event Action HostReady;
    public event Action ClientReady;

    public void Host(int maxPlayers = 16)
    {
        var error = _peer.CreateServer(DefaultPort, maxPlayers);
        if (error != Error.Ok) { GD.PrintErr($"[ENetPeer] CreateServer failed: {error}"); return; }
        HostReady?.Invoke();
    }

    public void Join(string address, int port)
    {
        var error = _peer.CreateClient(address, port);
        if (error != Error.Ok) { GD.PrintErr($"[ENetPeer] CreateClient failed connecting to {address}:{port} — {error}"); return; }
        ClientReady?.Invoke();
    }

    public void Disconnect() => _peer.Close();

    public MultiplayerPeer GetPeer() => _peer;
}
