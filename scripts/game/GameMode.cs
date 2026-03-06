using System.Collections.Generic;
using Godot;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.Game;

/// <summary>
/// Server-authoritative round state machine.
/// Clients receive state transitions via reliable RPCs and emit local Godot signals
/// that the HUD subscribes to. The server is the only peer that runs _Process.
/// </summary>
public partial class GameMode : Node
{
	public enum RoundState { Warmup, Active, RoundEnd }

	[Export] public GameServer GameServer;

	private const int   KillLimit        = 10;
	private const float WarmupDuration   = 5f;
	private const float RoundEndDuration = 5f;

	// Emitted on all peers when a state transition occurs.
	[Signal] public delegate void RoundWarmupEventHandler(float duration);
	[Signal] public delegate void RoundActiveEventHandler();
	[Signal] public delegate void RoundEndedEventHandler(int winnerPeerId);
	[Signal] public delegate void ScoreUpdatedEventHandler(int peerId, int kills);

	public RoundState State      { get; private set; } = RoundState.Warmup;
	public bool       CanFire    => State == RoundState.Active;
	public bool       CanRespawn => State == RoundState.Active;

	private readonly Dictionary<int, int> _kills = new();
	private float _timer;

	public override void _Ready()
	{
		if (!NetworkManager.Instance.IsServer)
		{
			SetProcess(false);
			return;
		}

		EnterWarmup();
	}

	public override void _Process(double delta)
	{
		_timer -= (float)delta;
		if (_timer > 0) return;

		switch (State)
		{
			case RoundState.Warmup:   EnterActive();  break;
			case RoundState.RoundEnd: EnterWarmup();  break;
		}
	}

	// Called by GameServer after a confirmed kill.
	public void OnPlayerKilled(int killerPeerId, int victimPeerId)
	{
		if (State != RoundState.Active) return;

		_kills.TryGetValue(killerPeerId, out var current);
		_kills[killerPeerId] = current + 1;

		Rpc(MethodName.ClientScoreUpdated, killerPeerId, _kills[killerPeerId]);

		if (_kills[killerPeerId] >= KillLimit)
			EnterRoundEnd(killerPeerId);
	}

	// ── State transitions (server-side) ───────────────────────────────────────

	private void EnterWarmup()
	{
		_kills.Clear();
		_timer = WarmupDuration;
		GameServer?.RespawnAllPlayers();
		Rpc(MethodName.ClientRoundWarmup, WarmupDuration);
	}

	private void EnterActive()
	{
		_timer = float.MaxValue; // held until kill limit or explicit transition
		Rpc(MethodName.ClientRoundActive);
	}

	private void EnterRoundEnd(int winnerPeerId)
	{
		_timer = RoundEndDuration;
		Rpc(MethodName.ClientRoundEnded, winnerPeerId);
	}

	// ── RPCs (run on all peers via CallLocal = true) ──────────────────────────

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientRoundWarmup(float duration)
	{
		State = RoundState.Warmup;
		EmitSignal(SignalName.RoundWarmup, duration);
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientRoundActive()
	{
		State = RoundState.Active;
		EmitSignal(SignalName.RoundActive);
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientRoundEnded(int winnerPeerId)
	{
		State = RoundState.RoundEnd;
		EmitSignal(SignalName.RoundEnded, winnerPeerId);
	}

	[Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true,
		TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
	private void ClientScoreUpdated(int peerId, int kills)
	{
		EmitSignal(SignalName.ScoreUpdated, peerId, kills);
	}
}
