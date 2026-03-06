using System;

namespace MultiplayerTesting.Networking;

// Swap-in point for Phase 10 — replace ENetPeer with this when integrating GodotSteam.
// All methods intentionally unimplemented until then.
public class SteamPeer : INetworkPeer
{
    public void Host(int maxPlayers = 16) =>
        throw new NotImplementedException("SteamPeer is not implemented until Phase 10.");

    public void Join(string address, int port) =>
        throw new NotImplementedException("SteamPeer is not implemented until Phase 10.");

    public void Disconnect() =>
        throw new NotImplementedException("SteamPeer is not implemented until Phase 10.");

    public Godot.MultiplayerPeer GetPeer() =>
        throw new NotImplementedException("SteamPeer is not implemented until Phase 10.");
}
