using Godot;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.UI;

public partial class LobbyUI : Control
{
	[Export] public Button         HostButton;
	[Export] public Button         JoinButton;
	[Export] public Button         BrowseButton;
	[Export] public Label          StatusLabel;
	[Export] public LineEdit       AddressInput;  // IP address (ENet) or lobby ID (Steam)
	[Export] public PackedScene    GameScene;
	[Export] public LobbyBrowserUI LobbyBrowser;

	public override void _Ready()
	{
		var nm = NetworkManager.Instance;
		nm.HostStarted        += OnHostStarted;
		nm.PeerConnected      += OnPeerConnected;
		nm.PeerDisconnected   += OnPeerDisconnected;
		nm.ConnectedToServer  += OnConnectedToServer;
		nm.ServerDisconnected += OnServerDisconnected;

		TickSystem.Instance.TickProcessed += OnTickProcessed;

		if (LobbyBrowser != null)
			LobbyBrowser.LobbyJoinRequested += OnLobbyJoinRequested;
	}

	public override void _ExitTree()
	{
		var nm = NetworkManager.Instance;
		nm.HostStarted        -= OnHostStarted;
		nm.PeerConnected      -= OnPeerConnected;
		nm.PeerDisconnected   -= OnPeerDisconnected;
		nm.ConnectedToServer  -= OnConnectedToServer;
		nm.ServerDisconnected -= OnServerDisconnected;

		TickSystem.Instance.TickProcessed -= OnTickProcessed;

		if (LobbyBrowser != null)
			LobbyBrowser.LobbyJoinRequested -= OnLobbyJoinRequested;
	}

	public void OnHostButtonPressed()
	{
		NetworkManager.Instance.Host();
		SetButtonsDisabled(true);
	}

	public void OnJoinButtonPressed()
	{
		var address = AddressInput?.Text.Trim();
		if (string.IsNullOrEmpty(address)) address = "127.0.0.1";
		NetworkManager.Instance.Join(address);
		SetButtonsDisabled(true);
	}

	public void OnBrowseButtonPressed()
	{
		if (LobbyBrowser == null) return;
		LobbyBrowser.Visible = true;
	}

	private void OnLobbyJoinRequested(ulong lobbyId, string address)
	{
		SetButtonsDisabled(true);
		if (LobbyBrowser != null) LobbyBrowser.Visible = false;

		if (lobbyId != 0)
			NetworkManager.Instance.JoinLobby(lobbyId);
		else
			NetworkManager.Instance.Join(address);
	}

	private void OnHostStarted()
	{
		GetTree().ChangeSceneToPacked(GameScene);
	}

	private void OnConnectedToServer()
	{
		GetTree().ChangeSceneToPacked(GameScene);
	}

	private void OnPeerConnected(long peerId)
	{
		StatusLabel.Text = $"Peer {peerId} joined";
	}

	private void OnPeerDisconnected(long peerId)
	{
		StatusLabel.Text = $"Peer {peerId} left";
	}

	private void OnServerDisconnected()
	{
		StatusLabel.Text = "Disconnected";
		SetButtonsDisabled(false);
	}

	private void OnTickProcessed(int tick)
	{
		var nm = NetworkManager.Instance;
		if (nm.LocalPeerId <= 0) return;
		var role = nm.IsServer ? "SERVER" : "CLIENT";
		StatusLabel.Text = $"[{role}] Peer: {nm.LocalPeerId} | Tick: {tick}";
	}

	private void SetButtonsDisabled(bool disabled)
	{
		HostButton.Disabled   = disabled;
		JoinButton.Disabled   = disabled;
		BrowseButton.Disabled = disabled;
	}
}
