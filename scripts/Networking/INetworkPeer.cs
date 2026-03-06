using Godot;
using GodotSteam;

namespace MultiplayerTesting.scripts.Networking;

public interface INetworkPeer
{
    void Host(int maxPlayers = 16);
    void Join(string lobbyId);
    void Disconnect();
    MultiplayerPeer GetMultiplayerPeer();
}

public class SteamNetworkPeer : INetworkPeer
{
    private const int AppId = 480;

    private SteamMultiplayerPeer _peer = new SteamMultiplayerPeer();

    public SteamNetworkPeer()
    {
        var result = Steam.SteamInitEx(false, AppId);
        if (result.Status != SteamInitExStatus.SteamworksActive)
        {
            GD.PrintErr("Steam failed to initialize: ", result.Verbal);
            return;
        }
        GD.Print("Steam initialized. User: ", Steam.GetPersonaName());
        Steam.InitRelayNetworkAccess();
    }

    public void Host(int maxPlayers = 16)
    {
        Steam.CreateLobby(Steam.LobbyType.Public, maxPlayers);
    }

    public void Join(string lobbyId)
    {
        Steam.JoinLobby(ulong.Parse(lobbyId));
    }

    public void Disconnect() => _peer.Close();
    public MultiplayerPeer GetMultiplayerPeer() => _peer;
}

public class ENetNetworkPeer : INetworkPeer
{
    private ENetMultiplayerPeer _peer = new ENetMultiplayerPeer();

    public void Host(int maxPlayers = 16)
    {
        _peer.CreateServer(7777, maxPlayers);
    }

    public void Join(string lobbyId)
    {
        _peer.CreateClient("127.0.0.1", 7777);
    }

    public void Disconnect() => _peer.Close();
    public MultiplayerPeer GetMultiplayerPeer() => _peer;
}
