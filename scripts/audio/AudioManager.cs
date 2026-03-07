using Godot;
using MultiplayerTesting.Autoloads;
using MultiplayerTesting.Game;

namespace MultiplayerTesting.Audio;

/// <summary>
/// Client-side audio. All sounds are cosmetic — no server involvement.
/// Assign AudioStream assets in the inspector. Null streams are silently skipped.
/// </summary>
public partial class AudioManager : Node
{
	public static AudioManager Instance { get; private set; }

	// ── Stream exports ────────────────────────────────────────────────────────

	[Export] public AudioStream GunshotStream;
	[Export] public AudioStream FootstepStream;
	[Export] public AudioStream HitStream;
	[Export] public AudioStream DeathStream;
	[Export] public AudioStream ReloadStream;

	/// <summary>Audio bus used for all 3-D and 2-D SFX. Defaults to Master.</summary>
	[Export] public string SfxBus = "Master";

	// ── Scene references ──────────────────────────────────────────────────────

	[Export] public GameServer GameServer;
	[Export] public Node3D     PlayerContainer;

	// ── Lifecycle ─────────────────────────────────────────────────────────────

	public override void _Ready()
	{
		Instance = this;

		if (GameServer != null)
		{
			GameServer.HitConfirmed += OnHitConfirmed;
			GameServer.PlayerKilled += OnPlayerKilled;
		}
	}

	// ── Public API ────────────────────────────────────────────────────────────

	/// <summary>Play a gunshot sound at the given world position.</summary>
	public void PlayGunshot(Vector3 position) => PlayAt(GunshotStream, position);

	/// <summary>Play a footstep sound at the given world position.</summary>
	public void PlayFootstep(Vector3 position) => PlayAt(FootstepStream, position);

	/// <summary>Play a reload sound at the given world position.</summary>
	public void PlayReload(Vector3 position) => PlayAt(ReloadStream, position);

	/// <summary>Spawn a temporary AudioStreamPlayer3D at position and auto-free it when done.</summary>
	public void PlayAt(AudioStream stream, Vector3 position)
	{
		if (stream == null) return;

		var player = new AudioStreamPlayer3D();
		player.Stream         = stream;
		player.Bus            = SfxBus;
		player.GlobalPosition = position;
		AddChild(player);
		player.Play();
		player.Finished += player.QueueFree;
	}

	// ── Signal handlers ───────────────────────────────────────────────────────

	private void OnHitConfirmed(int shooterPeerId, int targetPeerId, Vector3 hitPosition)
	{
		// Gunshot for remote shooter — local shooter plays their own sound immediately in Player.
		if (shooterPeerId != NetworkManager.Instance.LocalPeerId)
		{
			var shooter = PlayerContainer?.GetNodeOrNull<Player>(shooterPeerId.ToString());
			if (shooter != null)
				PlayAt(GunshotStream, shooter.GlobalPosition + Vector3.Up * 1.6f);
		}

		// Impact sound at hit point (only when a player was actually hit).
		if (targetPeerId >= 0)
			PlayAt(HitStream, hitPosition);
	}

	private void OnPlayerKilled(int killerPeerId, int victimPeerId)
	{
		var victim = PlayerContainer?.GetNodeOrNull<Player>(victimPeerId.ToString());
		if (victim != null)
			PlayAt(DeathStream, victim.GlobalPosition + Vector3.Up);
	}
}
