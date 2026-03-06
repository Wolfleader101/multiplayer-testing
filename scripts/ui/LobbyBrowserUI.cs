using Godot;
using MultiplayerTesting.Autoloads;
using MultiplayerTesting.Networking;

namespace MultiplayerTesting.UI;

public partial class LobbyBrowserUI : Control
{
	[Export] public VBoxContainer LobbyList;
	[Export] public Label         StatusLabel;
	[Export] public Button        RefreshButton;
	[Export] public Button        CloseButton;

	// Emitted when the user selects a lobby row.
	// lobbyId is non-zero for Steam; address is non-empty for ENet.
	[Signal] public delegate void LobbyJoinRequestedEventHandler(ulong lobbyId, string address);

	private const float RefreshInterval = 10f;
	private float _refreshTimer = 0f; // triggers immediately on first visible _Process

	public override void _Ready()
	{
		RefreshButton.Pressed += OnRefreshPressed;
		CloseButton.Pressed   += OnClosePressed;

		NetworkManager.Instance.LobbyListReceived += OnLobbyListReceived;

		Visible = false;
	}

	public override void _ExitTree()
	{
		NetworkManager.Instance.LobbyListReceived -= OnLobbyListReceived;
	}

	public override void _Process(double delta)
	{
		if (!Visible) return;

		_refreshTimer -= (float)delta;
		if (_refreshTimer <= 0f)
			DoRefresh();
	}

	// ── Internal ──────────────────────────────────────────────────────────────

	private void DoRefresh()
	{
		_refreshTimer        = RefreshInterval;
		StatusLabel.Text     = "Searching...";
		RefreshButton.Disabled = true;
		NetworkManager.Instance.RequestLobbies();
	}

	private void OnLobbyListReceived(LobbyEntry[] entries)
	{
		RefreshButton.Disabled = false;

		foreach (var child in LobbyList.GetChildren())
			child.QueueFree();

		if (entries.Length == 0)
		{
			StatusLabel.Text = NetworkManager.Instance.NetworkMode == NetworkMode.ENet
				? "ENet mode — no discovery. Enter IP address above."
				: "No servers found.";
			return;
		}

		StatusLabel.Text = $"{entries.Length} server(s) found";

		foreach (var entry in entries)
		{
			var captured = entry; // capture for closure
			var btn      = new Button();
			btn.Text     = $"{entry.HostName}    {entry.MapName}    {entry.PlayerCount} players";
			btn.Pressed += () => OnEntrySelected(captured);
			LobbyList.AddChild(btn);
		}
	}

	private void OnEntrySelected(LobbyEntry entry)
	{
		EmitSignal(SignalName.LobbyJoinRequested, entry.LobbyId, entry.Address);
	}

	private void OnRefreshPressed()
	{
		_refreshTimer = 0f; // next _Process will trigger DoRefresh
	}

	private void OnClosePressed() => Visible = false;
}
