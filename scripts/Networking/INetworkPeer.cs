using System;
using Godot;

namespace MultiplayerTesting.Networking;

public interface INetworkPeer
{
	void   Host(int maxPlayers = 16);
	void   Join(string address, int port);
	void   JoinLobby(ulong lobbyId);
	void   Disconnect();
	void   RequestLobbies();
	void   UpdateLobbyData(string key, string value);
	ulong  GetLocalSteamId();
	MultiplayerPeer GetPeer();

	// Fires when the underlying peer is ready to be assigned to Multiplayer.
	// ENet fires synchronously inside Host()/Join(); Steam fires after the lobby callback.
	event Action             HostReady;
	event Action             ClientReady;
	event Action<LobbyEntry[]> LobbyListReceived;
}
