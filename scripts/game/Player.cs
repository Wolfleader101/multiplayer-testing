using System.Collections.Generic;
using Godot;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.Game;

public partial class Player : CharacterBody3D
{
	private const float Speed = 5f;
	private const int InputHistorySize = 128;
	private const float ReconcileThreshold = 0.05f; // 5 cm — ignore smaller deltas
	private const int InterpolationDelayTicks = 2;
	private const int SnapshotBufferSize = 32;

	private Camera3D _camera;

	// Which peer this player belongs to. Parsed from node name on all peers.
	public int PeerId { get; private set; }

	// Server reads this each tick to move the player.
	public Vector2 PendingMoveDir { get; private set; }

	// Client-side prediction state (populated for local client only).
	private readonly Dictionary<int, Vector2> _inputHistory = new();
	private Vector3 _serverPosition;
	private int _lastServerTick;
	private int _lastReconciledTick;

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

		// Activate camera for whichever peer owns this player.
		_camera.Current = PeerId == NetworkManager.Instance.LocalPeerId;
	}

	public override void _PhysicsProcess(double delta)
	{
		// Only the peer who owns this player collects input.
		if (PeerId != NetworkManager.Instance.LocalPeerId) return;

		var tick = TickSystem.Instance.CurrentTick;
		var moveDir = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");

		if (NetworkManager.Instance.IsServer)
		{
			// Host: write input directly — no round-trip needed.
			PendingMoveDir = moveDir;
		}
		else
		{
			// Client: reconcile against latest server state, then predict this tick.
			Reconcile(tick);

			_inputHistory[tick] = moveDir;
			TrimInputHistory(tick);

			Velocity = new Vector3(moveDir.X, 0f, moveDir.Y) * Speed;
			MoveAndSlide();

			RpcId(1, MethodName.ServerReceiveInput, tick, moveDir);
		}
	}

	// Called by GameServer each tick (server-side only) to apply buffered input.
	public void ServerTick()
	{
		Velocity = new Vector3(PendingMoveDir.X, 0f, PendingMoveDir.Y) * Speed;
		MoveAndSlide();
		PendingMoveDir = Vector2.Zero;
	}

	public override void _Process(double delta)
	{
		// Only remote players are interpolated — local player uses physics prediction.
		if (PeerId == NetworkManager.Instance.LocalPeerId) return;
		InterpolatePosition();
	}

	// Called on all peers by GameServer.ClientReceiveState each tick.
	public void ReceiveServerState(int tick, Vector3 position)
	{
		if (PeerId != NetworkManager.Instance.LocalPeerId)
		{
			// Remote player: buffer snapshot for smooth interpolation.
			_snapshots.Add(new Snapshot(tick, position));
			if (_snapshots.Count > SnapshotBufferSize)
				_snapshots.RemoveAt(0);
		}
		else
		{
			// Local player: store for reconciliation.
			_serverPosition = position;
			_lastServerTick = tick;
		}
	}

	private void InterpolatePosition()
	{
		if (_snapshots.Count < 2) return;

		var renderTick = TickSystem.Instance.CurrentTick - InterpolationDelayTicks;

		// Find the pair of snapshots that bracket renderTick.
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

		if (from == null)
		{
			// All snapshots are in the future — show oldest available.
			Position = _snapshots[0].Position;
			return;
		}

		if (to == null)
		{
			// renderTick is past the newest snapshot — hold at last known position.
			Position = from.Value.Position;
			return;
		}

		var t = (float)(renderTick - from.Value.Tick) / (to.Value.Tick - from.Value.Tick);
		Position = from.Value.Position.Lerp(to.Value.Position, t);
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
		TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
	private void ServerReceiveInput(int tick, Vector2 moveDir)
	{
		// Runs on the server. Store latest input for the next ServerTick().
		PendingMoveDir = moveDir;
	}

	private void Reconcile(int currentTick)
	{
		// Nothing new from server yet.
		if (_lastServerTick <= _lastReconciledTick) return;

		_lastReconciledTick = _lastServerTick;

		// Snapshot where prediction currently sits.
		var predictedPosition = Position;

		// Rollback to authoritative server position and replay forward.
		Position = _serverPosition;
		for (var t = _lastServerTick + 1; t < currentTick; t++)
		{
			if (!_inputHistory.TryGetValue(t, out var dir)) continue;
			Velocity = new Vector3(dir.X, 0f, dir.Y) * Speed;
			MoveAndSlide();
		}

		// After replay, Position is the corrected prediction.
		// Log only when the correction is large enough to be meaningful.
		var correction = Position.DistanceTo(predictedPosition);
		if (correction > ReconcileThreshold)
			GD.Print($"[Player] Corrected {correction * 100f:F1} cm at server tick {_lastServerTick}");
	}

	private void TrimInputHistory(int currentTick)
	{
		var cutoff = currentTick - InputHistorySize;
		var toRemove = new List<int>();
		foreach (var key in _inputHistory.Keys)
			if (key < cutoff) toRemove.Add(key);
		foreach (var key in toRemove)
			_inputHistory.Remove(key);
	}
}
