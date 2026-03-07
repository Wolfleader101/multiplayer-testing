using System.Collections;
using System.Collections.Generic;
using Godot;
using Godot.Collections;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.Game;

public partial class GameServer : Node
{
	[Export] public PackedScene PlayerScene;
	[Export] public PackedScene LevelScene;
	[Export] public Node3D      PlayerContainer;
	[Export] public GameMode    GameMode;
	[Export] public string      MapName = "test_map";

	private const int   InterpolationDelayTicks = 2;
	private const int   MaxRewindTicks          = 16;  // ~533 ms at 30 Hz
	private const float InterestRadius          = 80f; // metres — players outside this are skipped per-tick
	private const int   RelevancyOverrideTicks  = 90;  // ~3 s at 30 Hz — keeps shooter/victim visible after engagement

	// Fallback spawn positions used when the level has no "spawn_point" group nodes.
	private static readonly Vector3[] FallbackSpawnPositions =
	{
		new(0f, 1f,  4f),
		new(4f, 1f, -4f),
		new(-4f, 1f, -4f),
		new(0f, 1f,  0f),
	};

	// Tick → (peerId → position) snapshot of all players after each server tick.
	private readonly System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<int, Vector3>> _worldHistory = new();

	// Records which spawn point each peer was assigned.
	private readonly System.Collections.Generic.Dictionary<int, int> _spawnIndices = new();

	// Peer ID → Steam ID, registered by each client on connect.
	private readonly System.Collections.Generic.Dictionary<int, ulong> _peerSteamIds = new();

	// Disconnected player ghosts kept alive during the 30-second grace period.
	// Key is the OLD peer ID. Entry is removed on rejoin or grace period expiry.
	private readonly System.Collections.Generic.Dictionary<int, (Player Node, ulong SteamId)> _ghostPlayers = new();

	private const double GracePeriodSeconds = 30.0;

	// Peer ID → tick at which the forced-relevance override expires (set on fire or damage).
	private readonly System.Collections.Generic.Dictionary<int, int> _recentlyRelevant = new();

	// Emitted client-side (all peers) when any shot connects with a player.
	[Signal] public delegate void HitConfirmedEventHandler(int shooterPeerId, int targetPeerId, Vector3 hitPosition);

	// Emitted client-side (all peers) when a player is killed.
	[Signal] public delegate void PlayerKilledEventHandler(int killerPeerId, int victimPeerId);

	public override void _Ready()
	{
		var spawner = PlayerContainer.GetNode<MultiplayerSpawner>("MultiplayerSpawner");
		spawner.ClearSpawnableScenes();
		spawner.AddSpawnableScene(PlayerScene.ResourcePath);

		// Load the level on all peers — world geometry must be present everywhere.
		if (LevelScene != null)
			CallDeferred(MethodName.LoadLevel);

		if (!NetworkManager.Instance.IsServer)
		{
			NetworkManager.Instance.ConnectedToServer += OnClientConnectedToServer;
			SetPhysicsProcess(false);
			return;
		}

		NetworkManager.Instance.PeerConnected    += SpawnPlayer;
		NetworkManager.Instance.PeerDisconnected += DespawnPlayer;

		NetworkManager.Instance.UpdateLobbyData("map", MapName);

		CallDeferred(MethodName.SpawnServerPlayer);
	}

	private void LoadLevel()
	{
		var level = LevelScene.Instantiate<Node>();
		GetParent().AddChild(level);
	}

	public override void _PhysicsProcess(double delta)
	{
		var tick      = TickSystem.Instance.CurrentTick;
		var peerIds   = new List<int>();
		var positions = new List<Vector3>();
		var yaws      = new List<float>();

		foreach (var child in PlayerContainer.GetChildren())
		{
			if (child is not Player player) continue;
			if (_ghostPlayers.ContainsKey(player.PeerId)) continue; // skip disconnected ghosts
			player.ServerTick(); // skips dead players internally
			peerIds.Add(player.PeerId);
			positions.Add(player.Position);
			yaws.Add(player.PendingYaw);
		}

		RecordSnapshot(tick);

		foreach (var child in PlayerContainer.GetChildren())
		{
			if (child is Player player && !_ghostPlayers.ContainsKey(player.PeerId)
			    && player.PendingFire && !player.IsDead)
				ProcessFire(player);
		}

		// Prune expired forced-relevance entries.
		var stale = new List<int>();
		foreach (var (id, expiry) in _recentlyRelevant)
			if (expiry < tick) stale.Add(id);
		foreach (var id in stale)
			_recentlyRelevant.Remove(id);

		// Per-peer filtered broadcast — each client only receives players within InterestRadius
		// or who have the forced-relevance override active (recently fired or took damage).
		foreach (var remotePeer in Multiplayer.GetPeers())
		{
			var receiver    = PlayerContainer.GetNodeOrNull<Player>(remotePeer.ToString());
			var receiverPos = receiver?.Position ?? Vector3.Zero;

			var filteredIds = new Array<int>();
			var filteredPos = new Array<Vector3>();
			var filteredYaw = new Array<float>();

			for (var i = 0; i < peerIds.Count; i++)
			{
				if (IsRelevantTo(receiverPos, positions[i], peerIds[i], remotePeer, tick))
				{
					filteredIds.Add(peerIds[i]);
					filteredPos.Add(positions[i]);
					filteredYaw.Add(yaws[i]);
				}
			}

			RpcId(remotePeer, MethodName.ClientReceiveState, tick, filteredIds, filteredPos, filteredYaw);
		}
	}

	// ── State broadcast ───────────────────────────────────────────────────────

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false,
		TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
	private void ClientReceiveState(int tick, Array<int> peerIds, Array<Vector3> positions, Array<float> yaws)
	{
		for (var i = 0; i < peerIds.Count; i++)
		{
			var node = PlayerContainer.GetNodeOrNull<Player>(peerIds[i].ToString());
			node?.ReceiveServerState(tick, positions[i], yaws[i]);
		}
	}

	// ── Hit registration ──────────────────────────────────────────────────────

	private void RecordSnapshot(int tick)
	{
		var snapshot = new System.Collections.Generic.Dictionary<int, Vector3>();
		foreach (var child in PlayerContainer.GetChildren())
			if (child is Player p) snapshot[p.PeerId] = p.Position;

		_worldHistory[tick] = snapshot;

		var cutoff   = tick - MaxRewindTicks;
		var toRemove = new List<int>();
		foreach (var key in _worldHistory.Keys)
			if (key < cutoff) toRemove.Add(key);
		foreach (var key in toRemove)
			_worldHistory.Remove(key);
	}

	private System.Collections.Generic.Dictionary<int, Vector3> FindSnapshot(int targetTick)
	{
		if (_worldHistory.TryGetValue(targetTick, out var exact)) return exact;

		var bestTick = -1;
		foreach (var key in _worldHistory.Keys)
			if (key <= targetTick && key > bestTick) bestTick = key;

		return bestTick >= 0 ? _worldHistory[bestTick] : new System.Collections.Generic.Dictionary<int, Vector3>();
	}

	private void ProcessFire(Player shooter)
	{
		if (GameMode != null && !GameMode.CanFire) return;

		var currentTick = TickSystem.Instance.CurrentTick;
		if (!shooter.FireRateOk(currentTick)) return;

		// Consume ammo immediately — shot is fired regardless of whether it hits.
		shooter.ConsumeAmmo(currentTick);
		MarkRecentlyRelevant(shooter.PeerId, currentTick);

		var yawRad   = Mathf.DegToRad(shooter.PendingYaw);
		var pitchRad = Mathf.DegToRad(shooter.PendingPitch);

		var aimDir = new Vector3(
			-Mathf.Sin(yawRad) * Mathf.Cos(pitchRad),
			 Mathf.Sin(pitchRad),
			-Mathf.Cos(yawRad) * Mathf.Cos(pitchRad)
		);

		var fireTick   = shooter.PendingFireTick >= 0 ? shooter.PendingFireTick : currentTick;
		var rewindTick = Mathf.Max(fireTick - InterpolationDelayTicks, currentTick - MaxRewindTicks);
		var snapshot   = FindSnapshot(rewindTick);

		// Rewind all remote players to historical positions.
		var saved = new System.Collections.Generic.Dictionary<int, Vector3>();
		foreach (var child in PlayerContainer.GetChildren())
		{
			if (child is not Player p || p.PeerId == shooter.PeerId) continue;
			saved[p.PeerId] = p.Position;
			if (snapshot.TryGetValue(p.PeerId, out var histPos))
				p.Position = histPos;
		}

		var origin     = shooter.GlobalPosition + Vector3.Up * 1.6f;
		var spaceState = PlayerContainer.GetWorld3D().DirectSpaceState;
		var exclude    = new Godot.Collections.Array<Rid> { shooter.GetRid() };
		// Collision mask 3 = layer 1 (world geometry) + layer 2 (players).
		var query      = PhysicsRayQueryParameters3D.Create(origin, origin + aimDir * 100f, 3u, exclude);
		var result     = spaceState.IntersectRay(query);

		// Restore remote players before any further processing.
		foreach (var child in PlayerContainer.GetChildren())
			if (child is Player p && saved.TryGetValue(p.PeerId, out var pos))
				p.Position = pos;

		if (result.Count == 0) return;

		var hitPos = result["position"].AsVector3();
		var target = result["collider"].AsGodotObject() as Player;

		Rpc(MethodName.ClientReceiveHit, shooter.PeerId, target?.PeerId ?? -1, hitPos);

		if (target == null || target.IsDead) return;

		target.TakeDamage(shooter.CurrentWeapon?.Damage ?? 25);
		MarkRecentlyRelevant(target.PeerId, currentTick);

		if (!target.IsDead) return;
		GD.Print($"[GameServer] Peer {shooter.PeerId} killed peer {target.PeerId}");
		Rpc(MethodName.ClientPlayerKilled, shooter.PeerId, target.PeerId);
		GameMode?.OnPlayerKilled(shooter.PeerId, target.PeerId);
		ScheduleRespawn(target.PeerId);
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientReceiveHit(int shooterPeerId, int targetPeerId, Vector3 hitPosition)
	{
		EmitSignal(SignalName.HitConfirmed, shooterPeerId, targetPeerId, hitPosition);
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientPlayerKilled(int killerPeerId, int victimPeerId)
	{
		EmitSignal(SignalName.PlayerKilled, killerPeerId, victimPeerId);
	}

	// ── Respawn ───────────────────────────────────────────────────────────────

	private void ScheduleRespawn(int peerId)
	{
		var timer = GetTree().CreateTimer(3.0);
		timer.Timeout += () =>
		{
			// Skip if the round changed to a non-active state while the timer was running.
			// GameMode.EnterWarmup will call RespawnAllPlayers() instead.
			if (GameMode != null && !GameMode.CanRespawn) return;
			RespawnPlayer(peerId);
		};
	}

	private void RespawnPlayer(int peerId)
	{
		var player = PlayerContainer.GetNodeOrNull<Player>(peerId.ToString());
		if (player == null) return;

		var spawnIndex = _spawnIndices.GetValueOrDefault(peerId, 0);
		player.Respawn(GetSpawnPosition(spawnIndex));
		GD.Print($"[GameServer] Respawned peer {peerId}");
	}

	// Called by GameMode at the start of each Warmup to reset all players.
	public void RespawnAllPlayers()
	{
		foreach (var child in PlayerContainer.GetChildren())
		{
			if (child is not Player player) continue;
			var spawnIndex = _spawnIndices.GetValueOrDefault(player.PeerId, 0);
			player.Respawn(GetSpawnPosition(spawnIndex));
		}
	}

	// ── Spawn position ────────────────────────────────────────────────────────

	private Vector3 GetSpawnPosition(int index)
	{
		var points = GetTree().GetNodesInGroup("spawn_point");
		if (points.Count > 0 && points[index % points.Count] is Marker3D marker)
			return marker.GlobalPosition;

		return FallbackSpawnPositions[index % FallbackSpawnPositions.Length];
	}

	// ── Spawn / despawn ───────────────────────────────────────────────────────

	private void SpawnServerPlayer() => SpawnPlayer(NetworkManager.Instance.LocalPeerId);

	private void SpawnPlayer(long peerId)
	{
		if (PlayerScene == null || PlayerContainer == null)
		{
			GD.PrintErr("[GameServer] PlayerScene or PlayerContainer not set.");
			return;
		}

		var spawnIndex = PlayerCount();
		_spawnIndices[(int)peerId] = spawnIndex;

		var player = PlayerScene.Instantiate<Player>();
		player.Name = peerId.ToString();
		PlayerContainer.AddChild(player);
		player.Position = GetSpawnPosition(spawnIndex);

		GD.Print($"[GameServer] Spawned peer {peerId} at spawn {spawnIndex}");
	}

	private void DespawnPlayer(long peerId)
	{
		var id     = (int)peerId;
		var player = PlayerContainer.GetNodeOrNull<Player>(id.ToString());
		if (player == null) return;

		var steamId = _peerSteamIds.GetValueOrDefault(id, 0UL);
		_peerSteamIds.Remove(id);

		// Park the player as a ghost for GracePeriodSeconds rather than freeing immediately.
		// This allows the peer to rejoin and resume their session.
		_ghostPlayers[id] = (player, steamId);
		player.GhostHide();
		GD.Print($"[GameServer] Peer {peerId} disconnected — ghost kept for {GracePeriodSeconds}s");

		var timer = GetTree().CreateTimer(GracePeriodSeconds);
		timer.Timeout += () =>
		{
			if (!_ghostPlayers.ContainsKey(id)) return; // already claimed by rejoin
			_ghostPlayers.Remove(id);
			_spawnIndices.Remove(id);
			player.QueueFree();
			GD.Print($"[GameServer] Ghost {id} grace period expired — removed");
		};
	}

	// ── Reconnection ──────────────────────────────────────────────────────────

	private void OnClientConnectedToServer()
	{
		// Register our Steam ID so the server can validate a future rejoin attempt.
		var steamId = NetworkManager.Instance.GetLocalSteamId();
		RpcId(1, MethodName.ServerRegisterSteamId, steamId);

		// If we have a previous peer ID (i.e. we were in a game before disconnecting), request rejoin.
		var prevId = NetworkManager.Instance.PreviousPeerId;
		if (prevId > 0)
		{
			RpcId(1, MethodName.ServerRequestRejoin, prevId);
			GD.Print($"[GameServer] Requesting rejoin as previous peer {prevId}");
		}
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ServerRegisterSteamId(ulong steamId)
	{
		var caller = Multiplayer.GetRemoteSenderId();
		_peerSteamIds[caller] = steamId;
		GD.Print($"[GameServer] Registered Steam ID {steamId} for peer {caller}");
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ServerRequestRejoin(int previousPeerId)
	{
		var newPeerId = Multiplayer.GetRemoteSenderId();

		if (!_ghostPlayers.TryGetValue(previousPeerId, out var ghost))
		{
			GD.Print($"[GameServer] Rejoin denied for peer {newPeerId} — no ghost for {previousPeerId}");
			return;
		}

		// Validate Steam ID. If no Steam (ID = 0 on both sides), always allow.
		var newSteamId = _peerSteamIds.GetValueOrDefault(newPeerId, 0UL);
		if (ghost.SteamId != 0 && newSteamId != 0 && ghost.SteamId != newSteamId)
		{
			GD.PrintErr($"[GameServer] Rejoin denied — Steam ID mismatch for peer {newPeerId}");
			return;
		}

		var newPlayer = PlayerContainer.GetNodeOrNull<Player>(newPeerId.ToString());
		if (newPlayer == null)
		{
			GD.PrintErr($"[GameServer] Rejoin failed — no player node for new peer {newPeerId}");
			return;
		}

		// Restore state from ghost to the newly spawned player node.
		newPlayer.RejoinRestore(
			ghost.Node.Position,
			ghost.Node.Health,
			ghost.Node.CurrentWeaponIndex,
			ghost.Node.AmmoSnapshot);

		// Transfer spawn index to new peer ID.
		if (_spawnIndices.TryGetValue(previousPeerId, out var spawnIdx))
		{
			_spawnIndices[newPeerId] = spawnIdx;
			_spawnIndices.Remove(previousPeerId);
		}

		// Tear down ghost.
		_ghostPlayers.Remove(previousPeerId);
		ghost.Node.QueueFree();

		GD.Print($"[GameServer] Peer {newPeerId} rejoined as previous peer {previousPeerId} " +
		         $"(health={ghost.Node.Health}, pos={ghost.Node.Position})");
	}

	// ── Interest management ───────────────────────────────────────────────────

	private bool IsRelevantTo(Vector3 receiverPos, Vector3 entityPos, int entityPeerId, int receiverPeerId, int tick)
	{
		if (entityPeerId == receiverPeerId) return true;
		if (receiverPos.DistanceTo(entityPos) <= InterestRadius) return true;
		if (_recentlyRelevant.TryGetValue(entityPeerId, out var expiry) && tick <= expiry) return true;
		return false;
	}

	private void MarkRecentlyRelevant(int peerId, int currentTick)
	{
		var expiry = currentTick + RelevancyOverrideTicks;
		if (!_recentlyRelevant.TryGetValue(peerId, out var existing) || existing < expiry)
			_recentlyRelevant[peerId] = expiry;
	}

	private int PlayerCount()
	{
		var count = 0;
		foreach (var child in PlayerContainer.GetChildren())
			if (child is Player) count++;
		return count;
	}
}
