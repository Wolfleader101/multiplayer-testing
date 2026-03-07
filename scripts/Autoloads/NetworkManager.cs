using System;
using Godot;
using MultiplayerTesting.Networking;

namespace MultiplayerTesting.Autoloads;

public enum NetworkMode { ENet, Steam }

public partial class NetworkManager : Node
{
	public static NetworkManager Instance { get; private set; }

	[Export] public NetworkMode NetworkMode = NetworkMode.Steam;

	[Signal] public delegate void HostStartedEventHandler();
	[Signal] public delegate void PeerConnectedEventHandler(long peerId);
	[Signal] public delegate void PeerDisconnectedEventHandler(long peerId);
	[Signal] public delegate void ConnectedToServerEventHandler();
	[Signal] public delegate void ServerDisconnectedEventHandler();

	// C# event — LobbyEntry[] can't cross the Godot signal boundary cleanly.
	public event Action<LobbyEntry[]> LobbyListReceived;

	public bool IsServer      => Multiplayer.IsServer();
	public int  LocalPeerId   => Multiplayer.GetUniqueId();
	/// <summary>Peer ID from the previous session. Non-zero after a server disconnect mid-game.</summary>
	public int  PreviousPeerId { get; private set; }

	private INetworkPeer _peer;
	private float _connectingLogTimer;

	public override void _Ready()
	{
		Instance = this;

		_peer = NetworkMode switch
		{
			NetworkMode.ENet  => new ENetPeer(),
			NetworkMode.Steam => new SteamPeer(),
			_                 => throw new ArgumentOutOfRangeException(nameof(NetworkMode))
		};

		_peer.LobbyListReceived += entries => LobbyListReceived?.Invoke(entries);
	}

	public override void _Process(double delta)
	{
		// Steam requires RunCallbacks() every frame to deliver signals.
		if (NetworkMode == NetworkMode.Steam)
			GodotSteam.Steam.RunCallbacks();

		// Log connection status while waiting to connect (every 2s).
		var peer = Multiplayer.MultiplayerPeer;
		if (peer != null && !IsServer && LocalPeerId <= 0)
		{
			_connectingLogTimer -= (float)delta;
			if (_connectingLogTimer <= 0f)
			{
				_connectingLogTimer = 2f;
				GD.Print($"[NetworkManager] Waiting for connection — status: {peer.GetConnectionStatus()}");
			}
		}
		else
		{
			_connectingLogTimer = 0f;
		}
	}

	public void Host(int maxPlayers = 16)
	{
		_peer.HostReady += OnPeerHostReady;
		_peer.Host(maxPlayers);
	}

	public void Join(string address = "127.0.0.1", int port = 7777)
	{
		_peer.ClientReady += OnPeerClientReady;
		_peer.Join(address, port);
		GD.Print($"[NetworkManager] Joining {address}:{port}");
	}

	public void JoinLobby(ulong lobbyId)
	{
		_peer.ClientReady += OnPeerClientReady;
		_peer.JoinLobby(lobbyId);
		GD.Print($"[NetworkManager] Joining lobby {lobbyId}");
	}

	public void  RequestLobbies()                          => _peer.RequestLobbies();
	public void  UpdateLobbyData(string key, string value) => _peer.UpdateLobbyData(key, value);
	public ulong GetLocalSteamId()                         => _peer.GetLocalSteamId();

	private void OnPeerHostReady()
	{
		_peer.HostReady -= OnPeerHostReady;
		Multiplayer.MultiplayerPeer  = _peer.GetPeer();
		Multiplayer.PeerConnected    += OnPeerConnected;
		Multiplayer.PeerDisconnected += OnPeerDisconnected;
		GD.Print($"[NetworkManager] Hosting — peer ID: {LocalPeerId}");
		EmitSignal(SignalName.HostStarted);
	}

	private void OnPeerClientReady()
	{
		_peer.ClientReady -= OnPeerClientReady;
		Multiplayer.MultiplayerPeer    = _peer.GetPeer();
		Multiplayer.ConnectedToServer  += OnConnectedToServer;
		Multiplayer.ServerDisconnected += OnServerDisconnected;
		GD.Print($"[NetworkManager] Peer ready, connecting...");
	}

	public void Disconnect()
	{
		_peer.Disconnect();
		Multiplayer.MultiplayerPeer = null;
		GD.Print("[NetworkManager] Disconnected");
	}

	private void OnPeerConnected(long peerId)
	{
		GD.Print($"[NetworkManager] Peer connected: {peerId}");
		EmitSignal(SignalName.PeerConnected, peerId);
	}

	private void OnPeerDisconnected(long peerId)
	{
		GD.Print($"[NetworkManager] Peer disconnected: {peerId}");
		EmitSignal(SignalName.PeerDisconnected, peerId);
	}

	private void OnConnectedToServer()
	{
		GD.Print($"[NetworkManager] Connected to server — peer ID: {LocalPeerId}");
		EmitSignal(SignalName.ConnectedToServer);
	}

	private void OnServerDisconnected()
	{
		// Capture peer ID before the peer is cleared so GameServer can request rejoin on next connect.
		PreviousPeerId = LocalPeerId;
		GD.Print("[NetworkManager] Server disconnected");
		EmitSignal(SignalName.ServerDisconnected);
	}
}
