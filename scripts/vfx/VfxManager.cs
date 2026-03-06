using Godot;
using MultiplayerTesting.Autoloads;
using MultiplayerTesting.Game;

namespace MultiplayerTesting.Vfx;

public partial class VfxManager : Node3D
{
	public static VfxManager Instance { get; private set; }

	[Export] public GameServer GameServer;
	[Export] public Node3D     PlayerContainer;

	private const int ParticlePoolSize  = 8;
	private const int BulletHoleMaxCount = 32;

	private CPUParticles3D[] _impactPool;
	private CPUParticles3D[] _muzzlePool;
	private CPUParticles3D[] _deathPool;

	private MeshInstance3D[] _holePool;
	private int              _holeIndex;

	public override void _Ready()
	{
		Instance = this;

		_impactPool = BuildParticlePool(ParticlePoolSize, MakeImpactParticles);
		_muzzlePool = BuildParticlePool(ParticlePoolSize, MakeMuzzleParticles);
		_deathPool  = BuildParticlePool(ParticlePoolSize, MakeDeathParticles);
		_holePool   = BuildHolePool(BulletHoleMaxCount);

		if (GameServer != null)
		{
			GameServer.HitConfirmed  += OnHitConfirmed;
			GameServer.PlayerKilled  += OnPlayerKilled;
		}
	}

	// ── Signal handlers ───────────────────────────────────────────────────────

	private void OnHitConfirmed(int shooterPeerId, int targetPeerId, Vector3 hitPosition)
	{
		// Muzzle flash at shooter eye position.
		var shooter = PlayerContainer?.GetNodeOrNull<Player>(shooterPeerId.ToString());
		if (shooter != null)
		{
			var muzzle = GetFromPool(_muzzlePool);
			var yawRad = Mathf.DegToRad(shooter.PendingYaw);
			muzzle.GlobalPosition = shooter.GlobalPosition + Vector3.Up * 1.6f;
			muzzle.GlobalRotation = new Vector3(0f, yawRad, 0f);
			muzzle.Restart();
		}

		// Impact spark at hit position.
		var impact = GetFromPool(_impactPool);
		impact.GlobalPosition = hitPosition;
		impact.Restart();

		// Bullet hole decal at hit position.
		PlaceBulletHole(hitPosition);
	}

	private void OnPlayerKilled(int killerPeerId, int victimPeerId)
	{
		var victim = PlayerContainer?.GetNodeOrNull<Player>(victimPeerId.ToString());
		var pos    = victim?.GlobalPosition ?? Vector3.Zero;

		var burst = GetFromPool(_deathPool);
		burst.GlobalPosition = pos + Vector3.Up;
		burst.Restart();
	}

	// ── Pool helpers ──────────────────────────────────────────────────────────

	private CPUParticles3D[] BuildParticlePool(int size, System.Func<CPUParticles3D> factory)
	{
		var pool = new CPUParticles3D[size];
		for (var i = 0; i < size; i++)
		{
			pool[i] = factory();
			AddChild(pool[i]);
		}
		return pool;
	}

	private static CPUParticles3D GetFromPool(CPUParticles3D[] pool)
	{
		foreach (var p in pool)
			if (!p.Emitting) return p;
		return pool[0]; // all busy — reuse oldest
	}

	private MeshInstance3D[] BuildHolePool(int size)
	{
		var mat = new StandardMaterial3D();
		mat.AlbedoColor  = new Color(0.05f, 0.05f, 0.05f);
		mat.CullMode     = BaseMaterial3D.CullModeEnum.Disabled;

		var mesh = new PlaneMesh();
		mesh.Size     = new Vector2(0.08f, 0.08f);
		mesh.Material = mat;

		var pool = new MeshInstance3D[size];
		for (var i = 0; i < size; i++)
		{
			var hole = new MeshInstance3D();
			hole.Mesh    = mesh;
			hole.Visible = false;
			AddChild(hole);
			pool[i] = hole;
		}
		return pool;
	}

	private void PlaceBulletHole(Vector3 position)
	{
		var hole = _holePool[_holeIndex];
		_holeIndex = (_holeIndex + 1) % BulletHoleMaxCount;

		hole.GlobalPosition = position + Vector3.Up * 0.01f;
		hole.Visible        = true;
	}

	// ── Particle factories ────────────────────────────────────────────────────

	private static CPUParticles3D MakeImpactParticles()
	{
		var p = new CPUParticles3D();
		p.OneShot       = true;
		p.Emitting      = false;
		p.Amount        = 12;
		p.Lifetime      = 0.4f;
		p.ExplosionRatio = 1f;
		p.SpreadAngle   = 60f;
		p.InitialVelocityMin = 2f;
		p.InitialVelocityMax = 5f;
		p.Gravity       = new Vector3(0f, -9.8f, 0f);
		p.Color         = new Color(1f, 0.55f, 0.1f);
		return p;
	}

	private static CPUParticles3D MakeMuzzleParticles()
	{
		var p = new CPUParticles3D();
		p.OneShot       = true;
		p.Emitting      = false;
		p.Amount        = 8;
		p.Lifetime      = 0.08f;
		p.ExplosionRatio = 1f;
		p.SpreadAngle   = 25f;
		p.InitialVelocityMin = 4f;
		p.InitialVelocityMax = 8f;
		p.Direction     = new Vector3(0f, 0f, -1f);
		p.Gravity       = Vector3.Zero;
		p.Color         = new Color(1f, 0.9f, 0.3f);
		return p;
	}

	private static CPUParticles3D MakeDeathParticles()
	{
		var p = new CPUParticles3D();
		p.OneShot       = true;
		p.Emitting      = false;
		p.Amount        = 30;
		p.Lifetime      = 0.7f;
		p.ExplosionRatio = 1f;
		p.SpreadAngle   = 180f;
		p.InitialVelocityMin = 3f;
		p.InitialVelocityMax = 7f;
		p.Gravity       = new Vector3(0f, -9.8f, 0f);
		p.Color         = new Color(0.8f, 0.1f, 0.1f);
		return p;
	}
}
