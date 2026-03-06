using Godot;

namespace MultiplayerTesting.Game;

/// <summary>
/// Weapon definition resource. Create .tres instances in the Godot editor to
/// define weapons without touching code. Assign to Player.Weapons in the inspector.
/// </summary>
[GlobalClass]
public partial class WeaponData : Resource
{
	[Export] public string DisplayName  { get; set; } = "Weapon";
	[Export] public int    Damage       { get; set; } = 25;
	/// <summary>Shots per second. Converted to ticks via TickSystem.TickRate.</summary>
	[Export] public float  FireRateHz   { get; set; } = 3f;
	[Export] public int    MaxAmmo      { get; set; } = 12;
	[Export] public float  ReloadTime   { get; set; } = 1.5f;
	[Export] public bool   IsHitscan    { get; set; } = true;
}
