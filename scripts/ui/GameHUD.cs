using System.Collections.Generic;
using Godot;
using MultiplayerTesting.Autoloads;
using MultiplayerTesting.Game;

namespace MultiplayerTesting.UI;

public partial class GameHUD : Control
{
	[Export] public Label      HealthLabel;
	[Export] public Label      AmmoLabel;
	[Export] public Label      HitMarker;
	[Export] public Label      KillFeedLabel;
	[Export] public Label      OverlayLabel;
	[Export] public Label      ScoreLabel;
	[Export] public Node3D     PlayerContainer;
	[Export] public GameServer GameServer;
	[Export] public GameMode   GameMode;

	private Player _localPlayer;
	private float  _hitMarkerTimer;
	private float  _killFeedTimer;
	private float  _warmupTimer;

	// Local copy of scores — updated from GameMode.ScoreUpdated signal.
	private readonly Dictionary<int, int> _scores = new();

	public override void _Ready()
	{
		if (GameServer != null)
		{
			GameServer.HitConfirmed += OnHitConfirmed;
			GameServer.PlayerKilled += OnPlayerKilled;
		}

		if (GameMode != null)
		{
			GameMode.RoundWarmup  += OnRoundWarmup;
			GameMode.RoundActive  += OnRoundActive;
			GameMode.RoundEnded   += OnRoundEnded;
			GameMode.ScoreUpdated += OnScoreUpdated;
		}

		HitMarker.Visible     = false;
		KillFeedLabel.Visible = false;
		OverlayLabel.Visible  = false;
	}

	public override void _ExitTree()
	{
		if (GameServer != null)
		{
			GameServer.HitConfirmed -= OnHitConfirmed;
			GameServer.PlayerKilled -= OnPlayerKilled;
		}

		if (GameMode != null)
		{
			GameMode.RoundWarmup  -= OnRoundWarmup;
			GameMode.RoundActive  -= OnRoundActive;
			GameMode.RoundEnded   -= OnRoundEnded;
			GameMode.ScoreUpdated -= OnScoreUpdated;
		}
	}

	public override void _Process(double delta)
	{
		FindLocalPlayer();
		UpdateHealth();
		TickTimers((float)delta);
	}

	// ── GameServer signals ────────────────────────────────────────────────────

	private void OnHitConfirmed(int shooterPeerId, int targetPeerId, Vector3 hitPosition)
	{
		GD.Print($"[GameHUD] HitConfirmed shooter={shooterPeerId} target={targetPeerId} local={NetworkManager.Instance.LocalPeerId}");
		if (shooterPeerId != NetworkManager.Instance.LocalPeerId) return;
		if (targetPeerId < 0) return;
		HitMarker.Visible = true;
		_hitMarkerTimer   = 0.25f;
	}

	private void OnPlayerKilled(int killerPeerId, int victimPeerId)
	{
		var localId = NetworkManager.Instance.LocalPeerId;
		KillFeedLabel.Text = killerPeerId == localId ? $"You killed {victimPeerId}"
						   : victimPeerId == localId ? $"Killed by {killerPeerId}"
						   :                           $"{killerPeerId} killed {victimPeerId}";
		KillFeedLabel.Visible = true;
		_killFeedTimer        = 3f;
	}

	// ── GameMode signals ──────────────────────────────────────────────────────

	private void OnRoundWarmup(float duration)
	{
		_scores.Clear();
		RebuildScoreLabel();
		_warmupTimer         = duration;
		OverlayLabel.Visible = true;
		UpdateWarmupOverlay();
	}

	private void OnRoundActive()
	{
		_warmupTimer         = 0f;
		OverlayLabel.Visible = false;
	}

	private void OnRoundEnded(int winnerPeerId)
	{
		_warmupTimer         = 0f;
		OverlayLabel.Text    = winnerPeerId == NetworkManager.Instance.LocalPeerId
			? "YOU WIN!"
			: $"PEER {winnerPeerId} WINS!";
		OverlayLabel.Visible = true;
	}

	private void OnScoreUpdated(int peerId, int kills)
	{
		_scores[peerId] = kills;
		RebuildScoreLabel();
	}

	// ── Internal helpers ──────────────────────────────────────────────────────

	private void FindLocalPlayer()
	{
		if (_localPlayer != null && IsInstanceValid(_localPlayer)) return;
		var localId = NetworkManager.Instance.LocalPeerId;
		if (PlayerContainer == null || localId <= 0) return;
		_localPlayer = PlayerContainer.GetNodeOrNull<Player>(localId.ToString());
	}

	private void UpdateHealth()
	{
		if (_localPlayer == null || !IsInstanceValid(_localPlayer)) return;
		HealthLabel.Text = $"HP  {_localPlayer.Health} / {Player.MaxHealth}";

		var weapon = _localPlayer.CurrentWeapon;
		if (weapon != null && AmmoLabel != null)
		{
			var suffix = _localPlayer.IsReloading ? "  RELOADING" : "";
			AmmoLabel.Text = $"{weapon.DisplayName}  {_localPlayer.CurrentAmmo} / {weapon.MaxAmmo}{suffix}";
		}
	}

	private void TickTimers(float delta)
	{
		if (_hitMarkerTimer > 0)
		{
			_hitMarkerTimer -= delta;
			if (_hitMarkerTimer <= 0) HitMarker.Visible = false;
		}

		if (_killFeedTimer > 0)
		{
			_killFeedTimer -= delta;
			if (_killFeedTimer <= 0) KillFeedLabel.Visible = false;
		}

		if (_warmupTimer > 0)
		{
			_warmupTimer -= delta;
			UpdateWarmupOverlay();
		}
	}

	private void UpdateWarmupOverlay()
	{
		var seconds = Mathf.CeilToInt(_warmupTimer);
		OverlayLabel.Text = seconds > 0 ? $"ROUND STARTING\n{seconds}" : "ROUND STARTING";
	}

	private void RebuildScoreLabel()
	{
		if (_scores.Count == 0) { ScoreLabel.Text = string.Empty; return; }

		var lines = new System.Text.StringBuilder();
		var sorted = new List<KeyValuePair<int, int>>(_scores);
		sorted.Sort((a, b) => b.Value.CompareTo(a.Value));

		foreach (var (peerId, kills) in sorted)
			lines.AppendLine($"Peer {peerId}  {kills}");

		ScoreLabel.Text = lines.ToString().TrimEnd();
	}
}
