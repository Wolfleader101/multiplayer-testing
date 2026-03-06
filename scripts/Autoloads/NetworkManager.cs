using Godot;
using GodotSteam;

namespace MultiplayerTesting.scripts.Autoloads;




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
	
	
	private bool _isHost = false;
	private ulong _lobbyId;
	private SteamMultiplayerPeer _peer;
	private bool _isJoining = false;
	

	public override void _Ready()
	{
		Instance = this;
		Steam.LobbyCreated += OnLobbyCreated;
		Steam.LobbyJoined += OnLobbyJoined;
	}
	
	public void HostLobby()
	{
		Steam.CreateLobby(Steam.LobbyType.Public, 16);
		_isHost = true;
	}

	public void JoinLobby(ulong lobbyId)
	{
		_isJoining = true;
		Steam.JoinLobby(lobbyId);
	}


	public void OnIdPromptTextChanged(string text)
	{
		JoinButton.Disabled = text.Length == 0;
	}

	public void OnHostButtonPressed()
	{
		HostLobby();
		HostButton.Disabled = false;
	}

	public void OnJoinButtonPressed()
	{
		var parsed = ulong.TryParse(LobbyIdPrompt.Text, out var lobbyId);
		if (!parsed)
		{
			GD.PrintErr("Could not parse player id");
			return;
		}
		JoinLobby(lobbyId);
	}

	
	private void OnLobbyCreated(long result, ulong lobbyId)
	{
		if (result != (long)ErrorResult.Ok) return;
		
		_lobbyId = lobbyId;

		_peer = new SteamMultiplayerPeer();
		_peer.SetServerRelay(true);
		_peer.CreateHost();

		Multiplayer.MultiplayerPeer = _peer;
		Multiplayer.PeerConnected += AddPlayer;
		Multiplayer.PeerDisconnected += RemovePlayer;
		AddPlayer();
		
		GD.Print("Lobby created: ", _lobbyId);
	}

	private void OnLobbyJoined(ulong lobbyId, long permissions, bool locked, long response)
	{
		if(!_isJoining) return;
		
		_lobbyId = lobbyId;
		_peer = new SteamMultiplayerPeer();
		_peer.SetServerRelay(true);
		
		_peer.CreateClient(Steam.GetLobbyOwner(lobbyId));
		Multiplayer.MultiplayerPeer = _peer;
		
		_isJoining = false;
	}
	
	private void AddPlayer(long id = 1) {
	
		var player = PlayerScene.Instantiate();
		player.Name = $"{id}";
		CallDeferred("add_child", player);
	}

	private void RemovePlayer(long id)
	{
		if (!HasNode($"{id}")) return;
		
		GetNode($"{id}").QueueFree();
	}
}
