using Godot;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.Game;

public partial class Player : CharacterBody3D
{
	private const float Speed = 5f;

	private Camera3D _camera;

	// Which peer this player belongs to. Parsed from node name on all peers.
	public int PeerId { get; private set; }

	// Server reads this each tick to move the player.
	public Vector2 PendingMoveDir { get; private set; }

	public override void _EnterTree()
	{
		if (!int.TryParse(Name, out var id))
		{
			GD.PrintErr($"[Player] Could not parse peer ID from node name '{Name}'");
			return;
		}
		PeerId = id;
		// Authority stays at server (default 1) so MultiplayerSynchronizer
		// broadcasts server-side position to all clients automatically.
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

		var moveDir = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");

		if (NetworkManager.Instance.IsServer)
		{
			// Host: write input directly — no round-trip needed.
			PendingMoveDir = moveDir;
		}
		else
		{
			// Client: send input to server and wait for authoritative state.
			RpcId(1, MethodName.ServerReceiveInput, TickSystem.Instance.CurrentTick, moveDir);
		}
	}

	// Called by GameServer each tick (server-side only) to apply buffered input.
	public void ServerTick()
	{
		Velocity = new Vector3(PendingMoveDir.X, 0f, PendingMoveDir.Y) * Speed;
		MoveAndSlide();
		PendingMoveDir = Vector2.Zero;
	}

	[Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
		TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
	private void ServerReceiveInput(int tick, Vector2 moveDir)
	{
		// Runs on the server. Store latest input for the next ServerTick().
		PendingMoveDir = moveDir;
	}
}
