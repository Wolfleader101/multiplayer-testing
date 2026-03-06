using System;
using Godot;
using GodotSteam;
using MultiplayerTesting.scripts.Networking;

namespace MultiplayerTesting.scripts.Autoloads;

public enum NetworkMode
{
	Steam,
	ENet
}

public partial class NetworkManager : Node
{
	public static NetworkManager Instance { get; private set; }

	[Export]
	public PackedScene PlayerScene;

	[Export]
	public Button HostButton;

	[Export]
	public Button JoinButton;

	[Export]
	public LineEdit LobbyIdPrompt;

	[Export]
	public NetworkMode NetworkMode = NetworkMode.Steam;

	private INetworkPeer _networkPeer;
	private ulong _lobbyId;
	private bool _isJoining = false;
	private bool _isHost = false;

	public override void _Ready()
	{
		Instance = this;

		if (NetworkMode == NetworkMode.Steam)
		{
			Steam.LobbyCreated += OnSteamLobbyCreated;
			Steam.LobbyJoined += OnSteamLobbyJoined;
		}

		_networkPeer = NetworkMode switch
		{
			NetworkMode.Steam => new SteamNetworkPeer(),
			NetworkMode.ENet  => new ENetNetworkPeer(),
			_                 => throw new ArgumentOutOfRangeException()
		};

		JoinButton.Disabled = NetworkMode == NetworkMode.Steam;
		LobbyIdPrompt.Editable = NetworkMode == NetworkMode.Steam;
	}

	public void HostLobby()
	{
		_networkPeer.Host();
		
		Multiplayer.MultiplayerPeer = _networkPeer.GetMultiplayerPeer();
		

		if (NetworkMode == NetworkMode.ENet)
		{
			Multiplayer.PeerConnected += AddPlayer;
			Multiplayer.PeerDisconnected += RemovePlayer;
			AddPlayer();
		}

		_isHost = true;
	}

	public void JoinLobby(string lobbyId = "")
	{
		_isJoining = true;
		_networkPeer.Join(lobbyId);
		Multiplayer.MultiplayerPeer = _networkPeer.GetMultiplayerPeer();
	}

	public void OnIdPromptTextChanged(string text)
	{
		JoinButton.Disabled = NetworkMode == NetworkMode.Steam && text.Length == 0;
	}

	public void OnHostButtonPressed()
	{
		HostLobby();
		HostButton.Disabled = true;
		JoinButton.Disabled = true;
	}

	public void OnJoinButtonPressed()
	{
		var text = LobbyIdPrompt.Text;
		// if (string.IsNullOrEmpty(text))
		// {
		// 	GD.PrintErr("Could not parse lobby id");
		// 	return;
		// }
		HostButton.Disabled = true;
		JoinButton.Disabled = true;
		JoinLobby(text);
	}

	private void AddPlayer(long id = 1)
	{
		var player = PlayerScene.Instantiate();
		player.Name = $"{id}";
		CallDeferred("add_child", player);
	}

	private void RemovePlayer(long id)
	{
		if (!HasNode($"{id}")) return;
		GetNode($"{id}").QueueFree();
	}

	private void OnSteamLobbyCreated(long result, ulong lobbyId)
	{
		if (result != (long)ErrorResult.Ok) return;

		_lobbyId = lobbyId;

		var peer = (SteamMultiplayerPeer)_networkPeer.GetMultiplayerPeer();
		peer.SetServerRelay(true);
		peer.CreateHost();

		Multiplayer.PeerConnected += AddPlayer;
		Multiplayer.PeerDisconnected += RemovePlayer;
		AddPlayer();

		GD.Print("Lobby created: ", _lobbyId);
	}

	private void OnSteamLobbyJoined(ulong lobbyId, long permissions, bool locked, long response)
	{
		if (!_isJoining) return;

		_lobbyId = lobbyId;

		var peer = (SteamMultiplayerPeer)_networkPeer.GetMultiplayerPeer();
		peer.SetServerRelay(true);
		peer.CreateClient(Steam.GetLobbyOwner(lobbyId));
		_isJoining = false;
	}


}
