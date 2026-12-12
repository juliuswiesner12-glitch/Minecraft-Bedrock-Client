namespace BedrockClient.Replay.Protocol.Bedrock;

/// <summary>
/// Die Minecraft-Paketnummern, die der Replay-Server selbst kennen muss.
/// Alle anderen Pakete reicht er unverändert aus der Aufnahme weiter.
/// </summary>
/// <remarks>Nummern geprüft gegen Minecraft 1.26.70 (Paket-Diagnose, Test 1) und gophertunnel.</remarks>
internal static class PacketIds
{
    // Vom Spiel an den Server
    public const int Login = 1;
    public const int ResourcePackClientResponse = 8;
    public const int RequestChunkRadius = 69;
    public const int RequestNetworkSettings = 193;

    // Vom Server an das Spiel
    public const int PlayStatus = 2;
    public const int Disconnect = 5;
    public const int ResourcePacksInfo = 6;
    public const int ResourcePackStack = 7;
    public const int StartGame = 11;
    public const int AddPlayer = 12;
    public const int AddActor = 13;
    public const int LevelChunk = 58;
    public const int ChunkRadiusUpdated = 70;
    public const int NetworkSettings = 143;
    public const int SubChunk = 174;

    /// <summary>
    /// Pakete, die nur ein Server an das Spiel schickt. Daran erkennen wir in einer Aufnahme,
    /// welcher Empfänger das Spiel selbst ist (im Einzelspieler gibt es zwei: Spiel und interner Server).
    /// </summary>
    public static readonly IReadOnlySet<int> ClientboundOnly = new HashSet<int>
    {
        PlayStatus, ResourcePacksInfo, ResourcePackStack, StartGame, AddPlayer, AddActor,
        LevelChunk, ChunkRadiusUpdated, NetworkSettings, SubChunk,
    };
}
