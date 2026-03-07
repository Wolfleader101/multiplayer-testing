using System.Collections.Generic;
using Godot;
using MultiplayerTesting.Audio;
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
	private const float CameraHeight       = 1.6f;
	private const float BobFrequency       = 9f;
	private const float BobAmplitude       = 0.03f;

	private Camera3D       _camera;
	private MeshInstance3D _tpBody;
	private MeshInstance3D _fpArms;

	// ── Exported ──────────────────────────────────────────────────────────────

	/// <summary>Weapon definitions. Assign in inspector or left empty to use code defaults.</summary>
	[Export] public WeaponData[] Weapons;

	// ── Identity / health ─────────────────────────────────────────────────────

	public int  PeerId { get; private set; }
	public int  Health { get; private set; } = MaxHealth;
	public bool IsDead => Health <= 0;

	// ── Movement / aim input (server reads these) ─────────────────────────────

	public Vector2 PendingMoveDir    { get; private set; }
	public float   PendingYaw        { get; private set; }
	public float   PendingPitch      { get; private set; }
	public bool    PendingFire       { get; private set; }
	public int     PendingFireTick   { get; private set; } = -1;
	public int     PendingWeaponSlot { get; private set; }

	// ── Weapon state ──────────────────────────────────────────────────────────

	private int  _currentWeaponIndex;
	private int[] _ammo;
	private int  _lastFireTick    = -999;
	private bool _isReloading;
	private int  _reloadGeneration; // incremented on respawn to cancel pending timers

	public WeaponData CurrentWeapon =>
		Weapons != null && Weapons.Length > 0 ? Weapons[_currentWeaponIndex] : null;

	public int   CurrentAmmo        => _ammo != null && _ammo.Length > _currentWeaponIndex ? _ammo[_currentWeaponIndex] : 0;
	public bool  IsReloading        => _isReloading;
	public int   CurrentWeaponIndex => _currentWeaponIndex;
	public int[] AmmoSnapshot       => (int[])_ammo?.Clone();

	// ── Look angles (local player only) ───────────────────────────────────────

	private float _yaw;
	private float _pitch;

	// ── Prediction / reconciliation ───────────────────────────────────────────

	private readonly Dictionary<int, Vector2> _inputHistory = new();
	private Vector3 _serverPosition;
	private int     _lastServerTick;
	private int     _lastReconciledTick;

	// ── Remote interpolation ──────────────────────────────────────────────────

	private readonly record struct Snapshot(int Tick, Vector3 Position, float Yaw);
	private readonly List<Snapshot> _snapshots = new();

	// ── Camera bob ────────────────────────────────────────────────────────────

	private float _bobTimer;
	private float _bobOffset;

	// ── Audio (local player only) ─────────────────────────────────────────────

	private const float FootstepInterval = 0.42f; // seconds between footstep sounds
	private float _footstepTimer;
	private float _gunshotCooldown;

	// ── Lifecycle ─────────────────────────────────────────────────────────────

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
		_tpBody = GetNode<MeshInstance3D>("TPBody");
		_fpArms = GetNode<MeshInstance3D>("Camera3D/FPArms");

		var isLocal = PeerId == NetworkManager.Instance.LocalPeerId;
		_camera.Current = isLocal;
		_tpBody.Visible = !isLocal;
		_fpArms.Visible = isLocal;

		if (isLocal)
			Input.MouseMode = Input.MouseModeEnum.Captured;

		// Use code-defined defaults if no weapons assigned in the inspector.
		if (Weapons == null || Weapons.Length == 0)
			Weapons = CreateDefaultWeapons();

		_ammo = new int[Weapons.Length];
		for (var i = 0; i < Weapons.Length; i++)
			_ammo[i] = Weapons[i].MaxAmmo;
	}

	// ── Input ─────────────────────────────────────────────────────────────────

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

	// ── Per-frame ─────────────────────────────────────────────────────────────

	public override void _PhysicsProcess(double delta)
	{
		if (PeerId != NetworkManager.Instance.LocalPeerId) return;
		if (IsDead) return;

		var tick   = TickSystem.Instance.CurrentTick;
		var rawDir = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");
		var fire   = Input.IsMouseButtonPressed(MouseButton.Left);

		var weaponSlot = _currentWeaponIndex;
		if      (Input.IsKeyPressed(Key.Key1)) weaponSlot = 0;
		else if (Input.IsKeyPressed(Key.Key2)) weaponSlot = 1;

		Rotation         = Rotation with { Y = Mathf.DegToRad(_yaw) };
		_camera.Rotation = _camera.Rotation with { X = Mathf.DegToRad(_pitch) };

		var worldDir3 = new Vector3(rawDir.X, 0f, rawDir.Y).Rotated(Vector3.Up, Mathf.DegToRad(_yaw));
		var moveDir   = new Vector2(worldDir3.X, worldDir3.Z);

		if (NetworkManager.Instance.IsServer)
		{
			PendingMoveDir    = moveDir;
			PendingYaw        = _yaw;
			PendingPitch      = _pitch;
			PendingFire       = fire;
			PendingWeaponSlot = weaponSlot;
		}
		else
		{
			Reconcile(tick);

			_inputHistory[tick] = moveDir;
			TrimInputHistory(tick);

			Velocity = new Vector3(moveDir.X, 0f, moveDir.Y) * Speed;
			MoveAndSlide();

			RpcId(1, MethodName.ServerReceiveInput, tick, moveDir, _yaw, _pitch, fire, weaponSlot);
		}

		HandleLocalAudio((float)delta, fire);
	}

	public override void _Process(double delta)
	{
		if (PeerId == NetworkManager.Instance.LocalPeerId)
		{
			UpdateCameraBob((float)delta);
			return;
		}
		InterpolatePosition();
	}

	// ── Server-side logic ─────────────────────────────────────────────────────

	// Called by GameServer each physics tick.
	public void ServerTick()
	{
		if (IsDead) return;

		// Weapon switch — not while reloading.
		if (PendingWeaponSlot != _currentWeaponIndex
			&& Weapons != null && PendingWeaponSlot < Weapons.Length
			&& !_isReloading)
		{
			_currentWeaponIndex = PendingWeaponSlot;
			Rpc(MethodName.ClientSyncWeapon, _currentWeaponIndex, _ammo[_currentWeaponIndex]);
		}

		Rotation = Rotation with { Y = Mathf.DegToRad(PendingYaw) };
		Velocity = new Vector3(PendingMoveDir.X, 0f, PendingMoveDir.Y) * Speed;
		MoveAndSlide();
		PendingMoveDir = Vector2.Zero;
		// PendingFire intentionally not cleared — GameServer reads it after ServerTick.
	}

	/// <summary>Returns true if fire rate, ammo, and reload state all allow firing.</summary>
	public bool FireRateOk(int tick)
	{
		if (CurrentWeapon == null || _isReloading || _ammo[_currentWeaponIndex] <= 0) return false;
		var interval = Mathf.Max(1, Mathf.RoundToInt(TickSystem.TickRate / CurrentWeapon.FireRateHz));
		return tick - _lastFireTick >= interval;
	}

	/// <summary>Called by GameServer after a confirmed shot. Consumes ammo and triggers reload.</summary>
	public void ConsumeAmmo(int tick)
	{
		_lastFireTick                  = tick;
		_ammo[_currentWeaponIndex]     = Mathf.Max(0, _ammo[_currentWeaponIndex] - 1);
		Rpc(MethodName.ClientSyncAmmo, _currentWeaponIndex, _ammo[_currentWeaponIndex]);

		if (_ammo[_currentWeaponIndex] == 0)
			StartReload();
	}

	// Called by GameServer when a shot connects with this player.
	public void TakeDamage(int amount)
	{
		if (IsDead) return;
		Health = Mathf.Max(0, Health - amount);
		Rpc(MethodName.ClientSyncHealth, Health);
		if (IsDead)
			Rpc(MethodName.ClientHandleDeath);
	}

	/// <summary>Called by GameServer on disconnect — hides visuals on all clients while node stays alive.</summary>
	public void GhostHide() => Rpc(MethodName.ClientHandleDeath);

	/// <summary>Called by GameServer when a peer rejoins — restores state without a fresh spawn.</summary>
	public void RejoinRestore(Vector3 position, int health, int weaponIndex, int[] ammo)
	{
		_reloadGeneration++;
		_isReloading        = false;
		Health              = health;
		Position            = position;
		_currentWeaponIndex = weaponIndex;
		if (_ammo != null && ammo != null)
			for (var i = 0; i < Mathf.Min(_ammo.Length, ammo.Length); i++)
				_ammo[i] = ammo[i];

		Rpc(MethodName.ClientSyncHealth, health);
		Rpc(MethodName.ClientHandleRespawn, position);
		if (_ammo != null && weaponIndex < _ammo.Length)
			Rpc(MethodName.ClientSyncWeapon, _currentWeaponIndex, _ammo[_currentWeaponIndex]);
	}

	// Called by GameServer after the respawn timer expires.
	public void Respawn(Vector3 spawnPosition)
	{
		_reloadGeneration++; // cancel any pending reload timer
		_isReloading        = false;
		_currentWeaponIndex = 0;
		Health              = MaxHealth;
		Position            = spawnPosition;

		if (_ammo != null && Weapons != null)
			for (var i = 0; i < _ammo.Length; i++)
				_ammo[i] = Weapons[i].MaxAmmo;

		Rpc(MethodName.ClientSyncHealth, Health);
		Rpc(MethodName.ClientHandleRespawn, spawnPosition);
		Rpc(MethodName.ClientSyncWeapon, _currentWeaponIndex, _ammo?[_currentWeaponIndex] ?? 0);
		Rpc(MethodName.ClientSyncReloading, false);
	}

	// Called on all peers by GameServer.ClientReceiveState each tick.
	public void ReceiveServerState(int tick, Vector3 position, float yaw)
	{
		if (PeerId != NetworkManager.Instance.LocalPeerId)
		{
			_snapshots.Add(new Snapshot(tick, position, yaw));
			if (_snapshots.Count > SnapshotBufferSize)
				_snapshots.RemoveAt(0);
		}
		else
		{
			// Sync local tick to server tick space on the first receive so that
			// reconciliation's input-replay loop (from _lastServerTick+1 to currentTick)
			// actually covers ticks for which we have stored inputs.
			TickSystem.Instance.SyncTick(tick);
			_serverPosition = position;
			_lastServerTick = tick;
		}
	}

	// ── RPCs ──────────────────────────────────────────────────────────────────

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
		TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
	private void ServerReceiveInput(int tick, Vector2 moveDir, float yaw, float pitch, bool fire, int weaponSlot)
	{
		PendingMoveDir    = moveDir;
		PendingYaw        = yaw;
		PendingPitch      = pitch;
		PendingFire       = fire;
		PendingFireTick   = fire ? tick : -1;
		PendingWeaponSlot = weaponSlot;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientSyncHealth(int health)
	{
		Health = health;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientSyncAmmo(int weaponIndex, int ammo)
	{
		if (_ammo != null && weaponIndex < _ammo.Length)
			_ammo[weaponIndex] = ammo;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientSyncWeapon(int weaponIndex, int ammo)
	{
		_currentWeaponIndex = weaponIndex;
		if (_ammo != null && weaponIndex < _ammo.Length)
			_ammo[weaponIndex] = ammo;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientSyncReloading(bool reloading)
	{
		_isReloading = reloading;
		if (reloading)
			AudioManager.Instance?.PlayReload(GlobalPosition);
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientHandleDeath()
	{
		_tpBody.Visible = false;
		_fpArms.Visible = false;
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientHandleRespawn(Vector3 spawnPosition)
	{
		Position = spawnPosition;
		var isLocal = PeerId == NetworkManager.Instance.LocalPeerId;
		_tpBody.Visible = !isLocal;
		_fpArms.Visible = isLocal;
	}

	// ── Private helpers ───────────────────────────────────────────────────────

	private void StartReload()
	{
		if (_isReloading || CurrentWeapon == null) return;
		_isReloading = true;
		var generation = ++_reloadGeneration;
		Rpc(MethodName.ClientSyncReloading, true);

		var timer = GetTree().CreateTimer(CurrentWeapon.ReloadTime);
		timer.Timeout += () =>
		{
			if (!IsInstanceValid(this))          return;
			if (_reloadGeneration != generation) return; // cancelled by respawn
			_isReloading                   = false;
			_ammo[_currentWeaponIndex]     = CurrentWeapon.MaxAmmo;
			Rpc(MethodName.ClientSyncAmmo,      _currentWeaponIndex, _ammo[_currentWeaponIndex]);
			Rpc(MethodName.ClientSyncReloading, false);
		};
	}

	private void HandleLocalAudio(float delta, bool fire)
	{
		// Footsteps
		if (Velocity.LengthSquared() > 0.5f)
		{
			_footstepTimer -= delta;
			if (_footstepTimer <= 0f)
			{
				AudioManager.Instance?.PlayFootstep(GlobalPosition);
				_footstepTimer = FootstepInterval;
			}
		}
		else
		{
			_footstepTimer = 0f;
		}

		// Gunshot — immediate feedback, rate-limited to match weapon fire rate
		_gunshotCooldown -= delta;
		if (fire && _gunshotCooldown <= 0f && !_isReloading)
		{
			AudioManager.Instance?.PlayGunshot(GlobalPosition + Vector3.Up * CameraHeight);
			_gunshotCooldown = CurrentWeapon != null ? 1f / CurrentWeapon.FireRateHz : 0.1f;
		}
	}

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

		var yawRad = Mathf.LerpAngle(
			Mathf.DegToRad(from.Value.Yaw),
			Mathf.DegToRad(to.Value.Yaw),
			t);
		Rotation = Rotation with { Y = yawRad };
	}

	private void UpdateCameraBob(float delta)
	{
		var moving = Velocity.LengthSquared() > 0.5f;
		if (moving)
		{
			_bobTimer  += delta * BobFrequency;
			_bobOffset  = Mathf.Sin(_bobTimer) * BobAmplitude;
		}
		else
		{
			_bobOffset = Mathf.Lerp(_bobOffset, 0f, delta * 8f);
		}
		_camera.Position = new Vector3(0f, CameraHeight + _bobOffset, 0f);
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

	private static WeaponData[] CreateDefaultWeapons() => new[]
	{
		new WeaponData { DisplayName = "Pistol", Damage = 25, FireRateHz = 3f,   MaxAmmo = 12, ReloadTime = 1.2f },
		new WeaponData { DisplayName = "Rifle",  Damage = 34, FireRateHz = 1.5f, MaxAmmo = 8,  ReloadTime = 2f   },
	};
}
