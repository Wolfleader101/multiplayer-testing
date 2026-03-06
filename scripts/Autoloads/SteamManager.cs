using Godot;
using GodotSteam;

namespace MultiplayerTesting.scripts.Autoloads;

public partial class SteamManager : Node
{
	public static SteamManager Instance { get; private set; }
	
	public bool IsSteamInitialized { get; set; }

	private const int AppId = 480; // Replace with your App ID

	public override void _Ready()
	{
		Instance = this;
		InitializeSteam();
	}

	private void InitializeSteam()
	{
		var result = Steam.SteamInitEx(false, AppId);

		
		IsSteamInitialized = result.Status == SteamInitExStatus.SteamworksActive;
		
		if (!IsSteamInitialized)
		{
			GD.PrintErr("Steam failed to initialize: ", result.Verbal);
			return;
		}

		GD.Print("Steam initialized. User: ", Steam.GetPersonaName());
		
		Steam.InitRelayNetworkAccess();
	}

	public override void _Process(double delta)
	{
		if (IsSteamInitialized)
			Steam.RunCallbacks();
	}
}
