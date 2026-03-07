using System;
using Godot;

namespace MultiplayerTesting.Networking;

public class ENetPeer : INetworkPeer
{
	private const int DefaultPort = 7777;

	private readonly ENetMultiplayerPeer _peer = new();

	public event Action             HostReady;
	public event Action             ClientReady;
	public event Action<LobbyEntry[]> LobbyListReceived;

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

	public void JoinLobby(ulong lobbyId) =>
		GD.PrintErr("[ENetPeer] JoinLobby not supported — use Join(ip, port)");

	// ENet has no discovery mechanism; immediately return an empty list.
	public void RequestLobbies() => LobbyListReceived?.Invoke(Array.Empty<LobbyEntry>());

	public void UpdateLobbyData(string key, string value) { } // no-op for ENet

	public void Disconnect() => _peer.Close();

	// ENet has no Steam identity — return 0 to signal "no Steam ID available".
	public ulong GetLocalSteamId() => 0;

	public MultiplayerPeer GetPeer() => _peer;
}
