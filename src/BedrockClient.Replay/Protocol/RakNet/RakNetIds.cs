namespace BedrockClient.Replay.Protocol.RakNet;

/// <summary>
/// Nachrichtennummern und Konstanten von RakNet, dem Netzwerkprotokoll unter Minecraft Bedrock.
/// </summary>
/// <remarks>
/// Ablauf einer Verbindung:
/// <list type="number">
///   <item>"Unverbundene" Nachrichten ohne Zuverlässigkeit: Ping/Pong (Serverliste), dann
///         OpenConnectionRequest 1 und 2 (handeln die Paketgröße "MTU" aus).</item>
///   <item>Ab dann Datagramme (erstes Byte 0x80–0x8F) mit Bestätigungen (ACK/NACK).
///         Darin: ConnectionRequest → ConnectionRequestAccepted → NewIncomingConnection.</item>
///   <item>Danach Minecraft-Daten: Nachrichten mit erstem Byte 0xFE ("Batch").</item>
/// </list>
/// Quelle für die Feldreihenfolge: die quelloffenen Umsetzungen go-raknet und gophertunnel.
/// </remarks>
internal static class RakNetIds
{
    public const byte ConnectedPing = 0x00;
    public const byte UnconnectedPing = 0x01;
    public const byte UnconnectedPingOpenConnections = 0x02;
    public const byte ConnectedPong = 0x03;
    public const byte DetectLostConnections = 0x04;
    public const byte OpenConnectionRequest1 = 0x05;
    public const byte OpenConnectionReply1 = 0x06;
    public const byte OpenConnectionRequest2 = 0x07;
    public const byte OpenConnectionReply2 = 0x08;
    public const byte ConnectionRequest = 0x09;
    public const byte ConnectionRequestAccepted = 0x10;
    public const byte NewIncomingConnection = 0x13;
    public const byte DisconnectNotification = 0x15;
    public const byte IncompatibleProtocolVersion = 0x19;
    public const byte UnconnectedPong = 0x1C;

    /// <summary>Minecraft-Daten ("Game Packet Batch").</summary>
    public const byte GamePacket = 0xFE;

    /// <summary>RakNet-Version, die Minecraft Bedrock spricht.</summary>
    public const byte ProtocolVersion = 11;

    /// <summary>Kennzeichen-Bits im ersten Byte eines Datagramms.</summary>
    public const byte FlagDatagram = 0x80;
    public const byte FlagAck = 0x40;
    public const byte FlagNack = 0x20;
    public const byte FlagNeedsBAndAS = 0x04;

    /// <summary>Größe von IP- und UDP-Kopf. Die MTU zählt sie mit, der UDP-Inhalt nicht.</summary>
    public const int UdpIpHeaderSize = 28;

    /// <summary>Kleinste und größte MTU, die wir annehmen (wie go-raknet).</summary>
    public const int MinMtu = 400;
    public const int MaxMtu = 1492;

    /// <summary>
    /// Die feste 16-Byte-Kennung ("Magic") in allen unverbundenen Nachrichten.
    /// Ohne sie ignoriert das Spiel eine Antwort.
    /// </summary>
    public static ReadOnlySpan<byte> Magic =>
    [
        0x00, 0xFF, 0xFF, 0x00, 0xFE, 0xFE, 0xFE, 0xFE,
        0xFD, 0xFD, 0xFD, 0xFD, 0x12, 0x34, 0x56, 0x78,
    ];
}
