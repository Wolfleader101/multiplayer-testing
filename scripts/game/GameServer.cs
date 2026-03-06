using Godot;
using MultiplayerTesting.Autoloads;

namespace MultiplayerTesting.Game;

public partial class GameServer : Node
{
	[Export] public PackedScene PlayerScene;
	[Export] public Node3D PlayerContainer;

	public override void _Ready()
	{
		// Register the spawnable scene from the exported resource — no hardcoded paths.
		var spawner = PlayerContainer.GetNode<MultiplayerSpawner>("MultiplayerSpawner");
		spawner.ClearSpawnableScenes();
		spawner.AddSpawnableScene(PlayerScene.ResourcePath);

		if (!NetworkManager.Instance.IsServer)
		{
			SetPhysicsProcess(false);
			return;
		}

		NetworkManager.Instance.PeerConnected    += SpawnPlayer;
		NetworkManager.Instance.PeerDisconnected += DespawnPlayer;

		// Defer so MultiplayerSpawner._Ready() has run before we add the first node.
		// GameServer is before PlayerContainer in the scene, so _Ready() fires first —
		// adding a child to PlayerContainer before the spawner is initialized means it
		// never gets tracked and clients never receive it.
		CallDeferred(MethodName.SpawnServerPlayer);
	}

	public override void _PhysicsProcess(double delta)
	{
		// Tick all players: apply buffered input and move.
		// MultiplayerSynchronizer on each player replicates position automatically.
		foreach (var child in PlayerContainer.GetChildren())
		{
			if (child is Player player)
				player.ServerTick();
		}
	}

	private void SpawnServerPlayer()
	{
		SpawnPlayer(NetworkManager.Instance.LocalPeerId);
	}

	private void SpawnPlayer(long peerId)
	{
		if (PlayerScene == null || PlayerContainer == null)
		{
			GD.PrintErr("[GameServer] PlayerScene or PlayerContainer not set.");
			return;
		}

		var spawnIndex = PlayerCount();

		var player = PlayerScene.Instantiate<Player>();
		player.Name = peerId.ToString();
		PlayerContainer.AddChild(player);
		player.Position = new Vector3(spawnIndex * 2f, 1f, 0f);

		GD.Print($"[GameServer] Spawned player for peer {peerId} at index {spawnIndex}");
	}

	private void DespawnPlayer(long peerId)
	{
		var node = PlayerContainer.GetNodeOrNull(peerId.ToString());
		if (node == null) return;
		node.QueueFree();
		GD.Print($"[GameServer] Despawned player for peer {peerId}");
	}

	private int PlayerCount()
	{
		var count = 0;
		foreach (var child in PlayerContainer.GetChildren())
			if (child is Player) count++;
		return count;
	}
}
