namespace MultiplayerTesting.Networking;

public readonly struct LobbyEntry
{
	public ulong  LobbyId     { get; }
	public string HostName    { get; }
	public string MapName     { get; }
	public int    PlayerCount { get; }
	public string Address     { get; } // IP for ENet; empty for Steam

	public LobbyEntry(ulong lobbyId, string hostName, string mapName, int playerCount, string address)
	{
		LobbyId     = lobbyId;
		HostName    = hostName;
		MapName     = mapName;
		PlayerCount = playerCount;
		Address     = address;
	}
}
