using System;
using Godot;

namespace Godot;

/// <summary>
/// C# wrapper for the SteamMultiplayerPeer GDExtension class provided by GodotSteam.
/// Extends MultiplayerPeerExtension so Godot treats it as a first-class peer implementation.
/// All virtual methods delegate to the underlying GDExtension instance via _classReference.
/// </summary>
public sealed partial class SteamMultiplayerPeer : MultiplayerPeerExtension
{
	public enum DebugLevel : long
	{
		None  = 0,
		Peer  = 1,
		Steam = 2,
	}

	// The actual GDExtension object. All calls pass through here.
	private readonly GodotObject _classReference;

	public SteamMultiplayerPeer()
	{
		var className = new StringName(nameof(SteamMultiplayerPeer));

		if (!ClassDB.ClassExists(className))
			throw new NotSupportedException($"{className} does not exist — is GodotSteam loaded?");

		if (!ClassDB.CanInstantiate(className))
			throw new Exception($"{className} cannot be instantiated.");

		_classReference = ClassDB.Instantiate(className).AsGodotObject();

		// SceneMultiplayer connects peer_connected/peer_disconnected signals on THIS wrapper,
		// but they fire on _classReference. Forward them so the server knows when clients join.
		// connected_to_server / server_disconnected / connection_failed are NOT signals on
		// MultiplayerPeer — SceneMultiplayer detects them by polling _GetConnectionStatus().
		_classReference.Connect("peer_connected",    Callable.From<long>(id => EmitSignal("peer_connected",    id)));
		_classReference.Connect("peer_disconnected", Callable.From<long>(id => EmitSignal("peer_disconnected", id)));
	}

	// ── Host / client setup ───────────────────────────────────────────────────

	/// <summary>Configure this peer as a host. Call before assigning to Multiplayer.MultiplayerPeer.</summary>
	public Error CreateHost(int virtualPort = 0)
		=> _classReference.Call(Methods.CreateHost, virtualPort).As<Error>();

	/// <summary>Configure this peer as a client connecting to <paramref name="hostSteamId"/>.</summary>
	public Error CreateClient(ulong hostSteamId, int virtualPort = 0)
		=> _classReference.Call(Methods.CreateClient, hostSteamId, virtualPort).As<Error>();

	/// <summary>Manually add a peer by Steam ID (advanced / non-lobby topologies).</summary>
	public Error AddPeer(ulong steamId, int virtualPort = 0)
		=> _classReference.Call(Methods.AddPeer, steamId, virtualPort).As<Error>();

	// ── Lobby helpers ─────────────────────────────────────────────────────────

	/// <summary>Host and automatically accept connections from all current lobby members.</summary>
	public Error HostWithLobby(ulong lobbyId)
		=> _classReference.Call(Methods.HostWithLobby, lobbyId).As<Error>();

	/// <summary>Connect to the host of a Steam lobby.</summary>
	public Error ConnectToLobby(ulong lobbyId)
		=> _classReference.Call(Methods.ConnectToLobby, lobbyId).As<Error>();

	// ── ID mapping ────────────────────────────────────────────────────────────

	/// <summary>Returns the Steam64 ID for a given Godot peer ID, or 0 if unknown.</summary>
	public ulong GetSteamIdForPeerId(int peerId)
		=> _classReference.Call(Methods.GetSteamIdForPeerId, peerId).As<ulong>();

	/// <summary>Returns the Godot peer ID for a given Steam64 ID, or 0 if unknown.</summary>
	public int GetPeerIdForSteamId(ulong steamId)
		=> _classReference.Call(Methods.GetPeerIdForSteamId, steamId).As<int>();

	// ── Transport options ─────────────────────────────────────────────────────

	/// <summary>Disable Nagle algorithm — lower latency, more packets.</summary>
	public bool NoNagle
	{
		get => _classReference.Call(Methods.GetNoNagle).As<bool>();
		set => _classReference.Call(Methods.SetNoNagle, value);
	}

	/// <summary>Disable send-delay buffering — packets sent as soon as queued.</summary>
	public bool NoDelay
	{
		get => _classReference.Call(Methods.GetNoDelay).As<bool>();
		set => _classReference.Call(Methods.SetNoDelay, value);
	}

	/// <summary>Allow Valve relay network. Disable to force direct / LAN connections.</summary>
	public bool ServerRelay
	{
		get => _classReference.Call(Methods.GetServerRelay).As<bool>();
		set => _classReference.Call(Methods.SetServerRelay, value);
	}

	/// <summary>Verbosity of internal Steam networking debug output.</summary>
	public DebugLevel DebugLevelMode
	{
		get => (DebugLevel)_classReference.Call(Methods.GetDebugLevel).As<long>();
		set => _classReference.Call(Methods.SetDebugLevel, (long)value);
	}

	// ── MultiplayerPeerExtension overrides ────────────────────────────────────

	private ConnectionStatus _lastLoggedStatus = (ConnectionStatus)(-1);
	public override ConnectionStatus _GetConnectionStatus()
	{
		var s = _classReference.Call(Methods.GetConnectionStatus).As<ConnectionStatus>();
		if (s != _lastLoggedStatus)
		{
			GD.Print($"[SteamMultiplayerPeer] ConnectionStatus → {s}");
			_lastLoggedStatus = s;
		}
		return s;
	}

	public override int _GetUniqueId()
		=> _classReference.Call(Methods.GetUniqueId).As<int>();

	public override bool _IsServer()
		=> _classReference.Call(Methods.IsServer).As<bool>();

	public override bool _IsServerRelaySupported()
		=> _classReference.Call(Methods.IsServerRelaySupported).As<bool>();

	public override void _Poll()
		=> _classReference.Call(Methods.Poll);

	public override void _Close()
		=> _classReference.Call(Methods.Close);

	public override void _DisconnectPeer(int pPeer, bool pForce)
		=> _classReference.Call(Methods.DisconnectPeer, pPeer, pForce);

	public override void _SetTargetPeer(int pPeer)
		=> _classReference.Call(Methods.SetTargetPeer, pPeer);

	public override int _GetAvailablePacketCount()
		=> _classReference.Call(Methods.GetAvailablePacketCount).As<int>();

	public override int _GetMaxPacketSize()
		=> _classReference.Call(Methods.GetMaxPacketSize).As<int>();

	public override int _GetPacketPeer()
		=> _classReference.Call(Methods.GetPacketPeer).As<int>();

	public override TransferModeEnum _GetPacketMode()
		=> _classReference.Call(Methods.GetPacketMode).As<TransferModeEnum>();

	public override int _GetPacketChannel()
		=> _classReference.Call(Methods.GetPacketChannel).As<int>();

	public override Error _GetPacket(out byte[] rBuffer)
	{
		rBuffer = _classReference.Call(Methods.GetPacket).As<byte[]>();
		return Error.Ok;
	}

	public override Error _PutPacket(byte[] pBuffer)
		=> _classReference.Call(Methods.PutPacket, pBuffer).As<Error>();

	public override int _GetTransferChannel()
		=> _classReference.Call(Methods.GetTransferChannel).As<int>();

	public override void _SetTransferChannel(int pChannel)
		=> _classReference.Call(Methods.SetTransferChannel, pChannel);

	public override TransferModeEnum _GetTransferMode()
		=> _classReference.Call(Methods.GetTransferMode).As<TransferModeEnum>();

	public override void _SetTransferMode(TransferModeEnum pMode)
		=> _classReference.Call(Methods.SetTransferMode, (long)pMode);

	public override bool _IsRefusingNewConnections()
		=> _classReference.Call(Methods.IsRefusingNewConnections).As<bool>();

	public override void _SetRefuseNewConnections(bool pEnable)
		=> _classReference.Call(Methods.SetRefuseNewConnections, pEnable);

	// ── Cached StringName constants ───────────────────────────────────────────

	private static class Methods
	{
		// Host / client
		public static readonly StringName CreateHost         = new("create_host");
		public static readonly StringName CreateClient       = new("create_client");
		public static readonly StringName AddPeer            = new("add_peer");
		// Lobby
		public static readonly StringName HostWithLobby      = new("host_with_lobby");
		public static readonly StringName ConnectToLobby     = new("connect_to_lobby");
		// ID mapping
		public static readonly StringName GetSteamIdForPeerId = new("get_steam_id_for_peer_id");
		public static readonly StringName GetPeerIdForSteamId = new("get_peer_id_for_steam_id");
		// Options
		public static readonly StringName GetNoNagle         = new("get_no_nagle");
		public static readonly StringName SetNoNagle         = new("set_no_nagle");
		public static readonly StringName GetNoDelay         = new("get_no_delay");
		public static readonly StringName SetNoDelay         = new("set_no_delay");
		public static readonly StringName GetServerRelay     = new("get_server_relay");
		public static readonly StringName SetServerRelay     = new("set_server_relay");
		public static readonly StringName GetDebugLevel      = new("get_debug_level");
		public static readonly StringName SetDebugLevel      = new("set_debug_level");
		// MultiplayerPeerExtension virtuals
		public static readonly StringName GetConnectionStatus     = new("get_connection_status");
		public static readonly StringName GetUniqueId             = new("get_unique_id");
		public static readonly StringName IsServer                = new("is_server");
		public static readonly StringName IsServerRelaySupported  = new("is_server_relay_supported");
		public static readonly StringName Poll                    = new("poll");
		public static readonly StringName Close                   = new("close");
		public static readonly StringName DisconnectPeer          = new("disconnect_peer");
		public static readonly StringName SetTargetPeer           = new("set_target_peer");
		public static readonly StringName GetAvailablePacketCount = new("get_available_packet_count");
		public static readonly StringName GetMaxPacketSize        = new("get_max_packet_size");
		public static readonly StringName GetPacketPeer           = new("get_packet_peer");
		public static readonly StringName GetPacketMode           = new("get_packet_mode");
		public static readonly StringName GetPacketChannel        = new("get_packet_channel");
		public static readonly StringName GetPacket               = new("get_packet");
		public static readonly StringName PutPacket               = new("put_packet");
		public static readonly StringName GetTransferChannel      = new("get_transfer_channel");
		public static readonly StringName SetTransferChannel      = new("set_transfer_channel");
		public static readonly StringName GetTransferMode         = new("get_transfer_mode");
		public static readonly StringName SetTransferMode         = new("set_transfer_mode");
		public static readonly StringName IsRefusingNewConnections = new("is_refusing_new_connections");
		public static readonly StringName SetRefuseNewConnections  = new("set_refuse_new_connections");
	}
}
