using System.Collections.Generic;
using Godot;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.Game;

public partial class Player : CharacterBody3D
{
	private const float Speed              = 5f;
	private const float MouseSensitivity   = 0.15f;
	private const float PitchMin           = -80f;
	private const float PitchMax           = 80f;
	private const int   InputHistorySize   = 128;
	private const float ReconcileThreshold = 0.05f;
	private const int   InterpolationDelayTicks = 2;
	private const int   SnapshotBufferSize = 32;
	public  const int   MaxHealth          = 100;
	private const int   Damage             = 34; // 3 shots to kill

	private Camera3D       _camera;
	private MeshInstance3D _mesh;

	public int  PeerId { get; private set; }
	public int  Health { get; private set; } = MaxHealth;
	public bool IsDead => Health <= 0;

	// Movement input — server applies each tick.
	public Vector2 PendingMoveDir  { get; private set; }

	// Aim state — server uses for raycasting.
	public float PendingYaw      { get; private set; }
	public float PendingPitch    { get; private set; }
	public bool  PendingFire     { get; private set; }
	public int   PendingFireTick { get; private set; } = -1;

	// Local look angles, driven by mouse on the owning client.
	private float _yaw;
	private float _pitch;

	// Client-side prediction state.
	private readonly Dictionary<int, Vector2> _inputHistory = new();
	private Vector3 _serverPosition;
	private int     _lastServerTick;
	private int     _lastReconciledTick;

	// Remote player interpolation state.
	private readonly record struct Snapshot(int Tick, Vector3 Position);
	private readonly List<Snapshot> _snapshots = new();

	public override void _EnterTree()
	{
		if (!int.TryParse(Name, out var id))
		{
			GD.PrintErr($"[Player] Could not parse peer ID from node name '{Name}'");
			return;
		}
		PeerId = id;
	}

	public override void _Ready()
	{
		_camera = GetNode<Camera3D>("Camera3D");
		_mesh   = GetNode<MeshInstance3D>("MeshInstance3D");

		_camera.Current = PeerId == NetworkManager.Instance.LocalPeerId;

		if (PeerId == NetworkManager.Instance.LocalPeerId)
			Input.MouseMode = Input.MouseModeEnum.Captured;
	}

	public override void _Input(InputEvent @event)
	{
		if (PeerId != NetworkManager.Instance.LocalPeerId) return;
		if (@event is not InputEventMouseMotion motion) return;

		_yaw   -= motion.Relative.X * MouseSensitivity;
		_pitch   = Mathf.Clamp(_pitch - motion.Relative.Y * MouseSensitivity, PitchMin, PitchMax);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (PeerId != NetworkManager.Instance.LocalPeerId) return;
		if (@event is InputEventKey { Keycode: Key.Escape, Pressed: true })
			Input.MouseMode = Input.MouseModeEnum.Visible;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (PeerId != NetworkManager.Instance.LocalPeerId) return;
		if (IsDead) return;

		var tick    = TickSystem.Instance.CurrentTick;
		var rawDir  = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");
		var fire    = Input.IsMouseButtonPressed(MouseButton.Left);

		// Apply look rotation locally for immediate feedback.
		Rotation         = Rotation with { Y = Mathf.DegToRad(_yaw) };
		_camera.Rotation = _camera.Rotation with { X = Mathf.DegToRad(_pitch) };

		// Rotate movement into world space so forward always matches facing direction.
		var worldDir3 = new Vector3(rawDir.X, 0f, rawDir.Y).Rotated(Vector3.Up, Mathf.DegToRad(_yaw));
		var moveDir   = new Vector2(worldDir3.X, worldDir3.Z);

		if (NetworkManager.Instance.IsServer)
		{
			PendingMoveDir = moveDir;
			PendingYaw     = _yaw;
			PendingPitch   = _pitch;
			PendingFire    = fire;
		}
		else
		{
			Reconcile(tick);

			_inputHistory[tick] = moveDir; // stored world-space — replay needs no yaw
			TrimInputHistory(tick);

			Velocity = new Vector3(moveDir.X, 0f, moveDir.Y) * Speed;
			MoveAndSlide();

			RpcId(1, MethodName.ServerReceiveInput, tick, moveDir, _yaw, _pitch, fire);
		}
	}

	// Called by GameServer each physics tick (server-side only).
	public void ServerTick()
	{
		if (IsDead) return;
		Rotation = Rotation with { Y = Mathf.DegToRad(PendingYaw) };
		Velocity = new Vector3(PendingMoveDir.X, 0f, PendingMoveDir.Y) * Speed;
		MoveAndSlide();
		PendingMoveDir = Vector2.Zero;
		// PendingFire intentionally not cleared — GameServer reads it after ServerTick.
	}

	// Called by GameServer (server-side only) when a shot connects with this player.
	public void TakeDamage(int amount)
	{
		if (IsDead) return;
		Health = Mathf.Max(0, Health - amount);
		Rpc(MethodName.ClientSyncHealth, Health);
		if (IsDead)
			Rpc(MethodName.ClientHandleDeath);
	}

	// Called by GameServer (server-side only) after the respawn timer expires.
	public void Respawn(Vector3 spawnPosition)
	{
		Health   = MaxHealth;
		Position = spawnPosition;
		Rpc(MethodName.ClientSyncHealth, Health);
		Rpc(MethodName.ClientHandleRespawn, spawnPosition);
	}

	public override void _Process(double delta)
	{
		if (PeerId == NetworkManager.Instance.LocalPeerId) return;
		InterpolatePosition();
	}

	// Called on all peers by GameServer.ClientReceiveState each tick.
	public void ReceiveServerState(int tick, Vector3 position)
	{
		if (PeerId != NetworkManager.Instance.LocalPeerId)
		{
			_snapshots.Add(new Snapshot(tick, position));
			if (_snapshots.Count > SnapshotBufferSize)
				_snapshots.RemoveAt(0);
		}
		else
		{
			_serverPosition = position;
			_lastServerTick = tick;
		}
	}

	// ── RPCs ──────────────────────────────────────────────────────────────────

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
		TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
	private void ServerReceiveInput(int tick, Vector2 moveDir, float yaw, float pitch, bool fire)
	{
		PendingMoveDir  = moveDir;
		PendingYaw      = yaw;
		PendingPitch    = pitch;
		PendingFire     = fire;
		PendingFireTick = fire ? tick : -1;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientSyncHealth(int health)
	{
		Health = health;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientHandleDeath()
	{
		_mesh.Visible = false;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientHandleRespawn(Vector3 spawnPosition)
	{
		Position      = spawnPosition;
		_mesh.Visible = true;
	}

	// ── Private helpers ───────────────────────────────────────────────────────

	private void InterpolatePosition()
	{
		if (_snapshots.Count < 2) return;

		var renderTick = TickSystem.Instance.CurrentTick - InterpolationDelayTicks;

		Snapshot? from = null;
		Snapshot? to   = null;
		for (var i = _snapshots.Count - 1; i >= 0; i--)
		{
			if (_snapshots[i].Tick <= renderTick)
			{
				from = _snapshots[i];
				if (i + 1 < _snapshots.Count) to = _snapshots[i + 1];
				break;
			}
		}

		if (from == null) { Position = _snapshots[0].Position; return; }
		if (to   == null) { Position = from.Value.Position;    return; }

		var t = (float)(renderTick - from.Value.Tick) / (to.Value.Tick - from.Value.Tick);
		Position = from.Value.Position.Lerp(to.Value.Position, t);
	}

	private void Reconcile(int currentTick)
	{
		if (_lastServerTick <= _lastReconciledTick) return;

		_lastReconciledTick = _lastServerTick;
		var predictedPosition = Position;

		Position = _serverPosition;
		for (var t = _lastServerTick + 1; t < currentTick; t++)
		{
			if (!_inputHistory.TryGetValue(t, out var dir)) continue;
			Velocity = new Vector3(dir.X, 0f, dir.Y) * Speed;
			MoveAndSlide();
		}

		var correction = Position.DistanceTo(predictedPosition);
		if (correction > ReconcileThreshold)
			GD.Print($"[Player] Corrected {correction * 100f:F1} cm at server tick {_lastServerTick}");
	}

	private void TrimInputHistory(int currentTick)
	{
		var cutoff   = currentTick - InputHistorySize;
		var toRemove = new List<int>();
		foreach (var key in _inputHistory.Keys)
			if (key < cutoff) toRemove.Add(key);
		foreach (var key in toRemove)
			_inputHistory.Remove(key);
	}
}
