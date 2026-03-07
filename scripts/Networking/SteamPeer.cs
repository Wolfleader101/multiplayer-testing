using System;
using Godot;
using Godot.Collections;
using GodotSteam;

namespace MultiplayerTesting.Networking;

// Steam transport via GodotSteam + SteamMultiplayerPeer.
// Host() creates a Steam lobby; Join() accepts a lobby ID as the address string.
// Both are async — HostReady / ClientReady fire once the peer is fully configured.
public class SteamPeer : INetworkPeer
{
	private const string GameKey     = "game";
	private const string GameVersion = "multiplayer-testing";

	private MultiplayerPeer _peer;
	private ulong           _lobbyId;

	public event Action               HostReady;
	public event Action               ClientReady;
	public event Action<LobbyEntry[]> LobbyListReceived;

	public SteamPeer()
	{
		if (!Steam.SteamInit())
			GD.PrintErr("[SteamPeer] Steam initialisation failed. Is Steam running with a valid app ID?");
	}

	// ── Host ──────────────────────────────────────────────────────────────────

	public void Host(int maxPlayers = 16)
	{
		Steam.LobbyCreated += OnLobbyCreated;
		Steam.CreateLobby(Steam.LobbyType.Public, maxPlayers);
	}

	private void OnLobbyCreated(long result, ulong lobbyId)
	{
		Steam.LobbyCreated -= OnLobbyCreated;

		if (result != 1) // k_EResultOK
		{
			GD.PrintErr($"[SteamPeer] CreateLobby failed — result {result}");
			return;
		}

		_lobbyId = lobbyId;
		GD.Print($"[SteamPeer] Lobby created — ID: {lobbyId}");

		Steam.SetLobbyData(lobbyId, GameKey, GameVersion);

		var peer = ClassDB.Instantiate("SteamMultiplayerPeer");
		peer.AsGodotObject().Call("create_host", 0, new Godot.Collections.Array());
		_peer = peer.As<MultiplayerPeer>();

		HostReady?.Invoke();
	}

	// ── Join ──────────────────────────────────────────────────────────────────

	// address must be the Steam lobby ID as a decimal string.
	public void Join(string address, int port)
	{
		if (!ulong.TryParse(address, out var lobbyId))
		{
			GD.PrintErr($"[SteamPeer] Invalid lobby ID: '{address}' — must be a numeric Steam lobby ID");
			return;
		}

		JoinLobby(lobbyId);
	}

	public void JoinLobby(ulong lobbyId)
	{
		Steam.LobbyJoined += OnLobbyJoined;
		Steam.JoinLobby(lobbyId);
	}

	private void OnLobbyJoined(ulong lobbyId, long permissions, bool locked, long response)
	{
		Steam.LobbyJoined -= OnLobbyJoined;

		if (response != 1) // k_EChatRoomEnterResponseSuccess
		{
			GD.PrintErr($"[SteamPeer] JoinLobby failed — response {response}");
			return;
		}

		_lobbyId = lobbyId;
		var hostSteamId = Steam.GetLobbyOwner(lobbyId);
		GD.Print($"[SteamPeer] Joined lobby {lobbyId} — host Steam ID: {hostSteamId}");

		var peer = ClassDB.Instantiate("SteamMultiplayerPeer");
		peer.AsGodotObject().Call("create_client", hostSteamId, 0, new Godot.Collections.Array());
		_peer = peer.As<MultiplayerPeer>();

		ClientReady?.Invoke();
	}

	// ── Lobby browser ─────────────────────────────────────────────────────────

	public void RequestLobbies()
	{
		Steam.LobbyMatchList += OnLobbyMatchList;
		// Filter to only this game's lobbies. 0 = k_ELobbyComparisonEqual in Steam SDK.
		Steam.AddRequestLobbyListStringFilter(GameKey, GameVersion, 0);
		Steam.RequestLobbyList();
	}

	private void OnLobbyMatchList(Godot.Collections.Array lobbies)
	{
		Steam.LobbyMatchList -= OnLobbyMatchList;

		var entries = new LobbyEntry[lobbies.Count];
		for (var i = 0; i < lobbies.Count; i++)
		{
			var lobbyId     = lobbies[i].AsUInt64();
			var ownerId     = Steam.GetLobbyOwner(lobbyId);
			var hostName    = Steam.GetFriendPersonaName(ownerId);
			var mapName     = Steam.GetLobbyData(lobbyId, "map");
			var playerCount = Steam.GetNumLobbyMembers(lobbyId);
			entries[i] = new LobbyEntry(lobbyId, hostName, mapName, playerCount, "");
		}

		LobbyListReceived?.Invoke(entries);
	}

	public void UpdateLobbyData(string key, string value)
	{
		if (_lobbyId != 0) Steam.SetLobbyData(_lobbyId, key, value);
	}

	// ── Shared ────────────────────────────────────────────────────────────────

	public ulong GetLocalSteamId() => (ulong)Steam.GetSteamID();

	public void Disconnect()
	{
		if (_lobbyId != 0)
		{
			Steam.LeaveLobby(_lobbyId);
			_lobbyId = 0;
		}
		_peer?.Close();
	}

	public MultiplayerPeer GetPeer() => _peer;
}
