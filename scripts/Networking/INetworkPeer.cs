using Godot;

namespace MultiplayerTesting.Networking;

public interface INetworkPeer
{
    void Host(int maxPlayers = 16);
    void Join(string address, int port);
    void Disconnect();
    MultiplayerPeer GetPeer();
}
