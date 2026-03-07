using Godot;

namespace MultiplayerTesting.Autoloads;

public partial class TickSystem : Node
{
    public static TickSystem Instance { get; private set; }

    // Single source of truth for tick rate — also set in project.godot under
    // physics/common/physics_ticks_per_second. Both must stay in sync.
    public const int TickRate = 60;

    public int CurrentTick { get; private set; }

    [Signal] public delegate void TickProcessedEventHandler(int tick);

    public override void _Ready()
    {
        Instance = this;

        if (Engine.PhysicsTicksPerSecond != TickRate)
            GD.PrintErr($"[TickSystem] Tick rate mismatch — engine is {Engine.PhysicsTicksPerSecond}Hz, expected {TickRate}Hz. Check project.godot.");
    }

    /// <summary>
    /// Aligns the client's local tick to the server's. Called once on the first state receive
    /// so that reconciliation and input-history replay operate in the server's tick space.
    /// No-op when the local tick is already ahead (avoids going backwards).
    /// </summary>
    public void SyncTick(int serverTick)
    {
        if (CurrentTick < serverTick)
            CurrentTick = serverTick;
    }

    public override void _PhysicsProcess(double delta)
    {
        CurrentTick++;
        EmitSignal(SignalName.TickProcessed, CurrentTick);
    }
}
