using Godot;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.UI;

public partial class LobbyUI : Control
{
	[Export] public Button   HostButton;
	[Export] public Button   JoinButton;
	[Export] public Label    StatusLabel;
	[Export] public LineEdit AddressInput;  // IP address (ENet) or lobby ID (Steam)
	[Export] public PackedScene GameScene;

	public override void _Ready()
	{
		var nm = NetworkManager.Instance;
		nm.HostStarted        += OnHostStarted;
		nm.PeerConnected      += OnPeerConnected;
		nm.PeerDisconnected   += OnPeerDisconnected;
		nm.ConnectedToServer  += OnConnectedToServer;
		nm.ServerDisconnected += OnServerDisconnected;

		TickSystem.Instance.TickProcessed += OnTickProcessed;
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
	}

	public void OnHostButtonPressed()
	{
		NetworkManager.Instance.Host();
		HostButton.Disabled = true;
		JoinButton.Disabled = true;
	}

	public void OnJoinButtonPressed()
	{
		var address = AddressInput?.Text.Trim();
		if (string.IsNullOrEmpty(address)) address = "127.0.0.1";
		NetworkManager.Instance.Join(address);
		HostButton.Disabled = true;
		JoinButton.Disabled = true;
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
		HostButton.Disabled = false;
		JoinButton.Disabled = false;
	}

	private void OnTickProcessed(int tick)
	{
		var nm = NetworkManager.Instance;
		if (nm.LocalPeerId <= 0) return;
		var role = nm.IsServer ? "SERVER" : "CLIENT";
		StatusLabel.Text = $"[{role}] Peer: {nm.LocalPeerId} | Tick: {tick}";
	}
}
