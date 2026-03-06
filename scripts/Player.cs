using Godot;

namespace MultiplayerTesting.scripts;

public partial class Player : CharacterBody3D
{
	private float _speed = 5f;

	public override void _EnterTree()
	{
		var parsed = int.TryParse(Name, out var id);
		if (!parsed)
		{
			GD.PrintErr("Could not parse player id");
			return;
		}

		SetMultiplayerAuthority(id);
		base._EnterTree();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (!IsMultiplayerAuthority()) return;

		var directionVec2 = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");
		var direction = new Vector3(directionVec2.X, 0f, directionVec2.Y);

		// Always set Velocity — zeros it out when no input so player stops
		Velocity = direction * _speed;

		MoveAndSlide(); // Actually apply the velocity to the CharacterBody3D
	}
}
