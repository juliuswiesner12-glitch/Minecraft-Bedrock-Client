using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using BedrockClient.Replay.Playback;
using BedrockClient.Replay.Protocol;
using BedrockClient.Replay.Protocol.RakNet;

namespace BedrockClient.Replay;

/// <summary>Einstellungen des Replay-Servers.</summary>
public sealed record ReplayServerOptions
{
    /// <summary>Gewünschter UDP-Port. Ist er belegt, nimmt der Server einen freien.</summary>
    public int Port { get; init; } = 19140;

    /// <summary>Name in der Serverliste von Minecraft.</summary>
    public string ServerName { get; init; } = "Kairo Replay";

    /// <summary>Spielversion für die Serverliste (nur Anzeige).</summary>
    public string GameVersion { get; init; } = "1.26.70";

    /// <summary>Protokollnummer für die Serverliste, falls die Aufnahme keine enthält.</summary>
    public int FallbackProtocolVersion { get; init; } = 2259;
}

/// <summary>Momentaufnahme des Server-Zustands für die Oberfläche.</summary>
public sealed record ReplayServerStatus(
    bool IsRunning,
    bool ClientConnected,
    ReplayPhase? Phase,
    TimeSpan Position,
    TimeSpan Duration,
    int SentPackets,
    int TotalPackets,
    long BytesSent,
    long Resends,
    bool Paused = false,
    double Speed = 1,
    TimeSpan? PendingSeek = null);

/// <summary>
/// Ein winziger Minecraft-Server nur für das eigene Spiel: Er lauscht auf 127.0.0.1 (nicht aus dem Netz erreichbar)
/// und spielt eine Aufnahme ab.
/// </summary>
/// <remarks>
/// <para>
/// Alles läuft in EINEM Hintergrund-Thread: Datagramme empfangen, beantworten, fällige Pakete senden.
/// Deshalb brauchen <see cref="RakNetConnection"/> und <see cref="ReplaySession"/> keine Sperren.
/// Die Oberfläche liest nur <see cref="GetStatus"/> und bekommt Meldungen über <see cref="Log"/>.
/// </para>
/// <para>
/// Es gibt immer höchstens eine Verbindung. Verbindet sich das Spiel neu, beginnt die Wiedergabe von vorn
/// (oder bei der gemerkten Spul-Stelle, siehe <see cref="Seek"/>).
/// </para>
/// <para>
/// Bedienung (<see cref="SetPaused"/>, <see cref="SetSpeed"/>, <see cref="Seek"/>, <see cref="SeekBy"/>) darf aus
/// jedem Thread kommen: Die Befehle landen in einer Warteschlange und werden im Server-Thread ausgeführt.
/// </para>
/// </remarks>
public sealed class ReplayServer : IDisposable
{
    private ReplayScript _script; // nur im Server-Thread ändern (SwitchTo)
    private readonly ReplayServerOptions _options;
    private readonly long _guid = Random.Shared.NextInt64(1, long.MaxValue);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _statusLock = new();

    private Socket? _socket;
    private Thread? _thread;
    private volatile bool _stopRequested;

    // Nur im Server-Thread benutzt:
    private RakNetConnection? _connection;
    private ReplaySession? _session;

    private ReplayServerStatus _status;
    private readonly HashSet<string> _pingedFrom = new();

    // Bedienung: Befehle aus der Oberfläche, abgearbeitet im Server-Thread.
    private readonly ConcurrentQueue<Action> _commands = new();
    private bool _paused;
    private double _speed = 1;
    private TimeSpan? _pendingSeek; // Ziel fürs Zurückspulen: gilt für die nächste Verbindung

    public ReplayServer(ReplayScript script, ReplayServerOptions? options = null)
    {
        _script = script;
        _options = options ?? new ReplayServerOptions();
        _status = new ReplayServerStatus(false, false, null, TimeSpan.Zero, script.Duration, 0, script.Entries.Count, 0, 0);
    }

    /// <summary>Meldungen für das Protokoll (aus dem Server-Thread!).</summary>
    public event Action<string>? Log;

    /// <summary>Tatsächlich benutzter Port (nach <see cref="Start"/>).</summary>
    public int Port { get; private set; }

    /// <summary>Link, mit dem Minecraft sich direkt verbindet.</summary>
    public string ConnectUri => $"minecraft://connect/?serverUrl=127.0.0.1&serverPort={Port}";

    /// <summary>Öffnet den UDP-Port auf 127.0.0.1 und startet den Hintergrund-Thread.</summary>
    /// <exception cref="SocketException">Kein Port verfügbar.</exception>
    public void Start()
    {
        if (_thread is not null)
        {
            throw new InvalidOperationException("Der Replay-Server läuft schon.");
        }
        _socket = Bind(_options.Port);
        Port = ((IPEndPoint)_socket.LocalEndPoint!).Port;
        _stopRequested = false;
        _thread = new Thread(Run) { IsBackground = true, Name = "Kairo Replay-Server" };
        _thread.Start();
        Write($"Replay-Server läuft auf 127.0.0.1:{Port}. {_script.Entries.Count} Pakete, {_script.Duration.TotalSeconds:0} s.");
        if (_script.SpectatorSummary is { } spectator)
        {
            Write(spectator);
        }
    }

    /// <summary>Beendet den Server (meldet ein verbundenes Spiel vorher ab).</summary>
    public void Stop()
    {
        if (_thread is null)
        {
            return;
        }
        _stopRequested = true;
        _thread.Join(TimeSpan.FromSeconds(3));
        _thread = null;
        _socket?.Dispose();
        _socket = null;
        lock (_statusLock)
        {
            _status = _status with { IsRunning = false, ClientConnected = false };
        }
    }

    public ReplayServerStatus GetStatus()
    {
        lock (_statusLock)
        {
            return _status;
        }
    }

    /// <summary>Pausiert die Wiedergabe oder setzt sie fort. Gilt auch nach einem Neuverbinden.</summary>
    public void SetPaused(bool paused) => _commands.Enqueue(() =>
    {
        _paused = paused;
        if (_session is not null)
        {
            _session.Paused = paused;
        }
        Write(paused ? "Wiedergabe pausiert." : "Wiedergabe läuft weiter.");
    });

    /// <summary>Setzt die Geschwindigkeit (1 = normal, 0,1 bis 16).</summary>
    public void SetSpeed(double speed) => _commands.Enqueue(() =>
    {
        _speed = Math.Clamp(speed, ReplaySession.MinSpeed, ReplaySession.MaxSpeed);
        if (_session is not null)
        {
            _session.Speed = _speed;
        }
        Write($"Geschwindigkeit: {_speed:0.##}×");
    });

    /// <summary>Springt um <paramref name="delta"/> vor (positiv) oder zurück (negativ).</summary>
    public void SeekBy(TimeSpan delta) => _commands.Enqueue(() =>
        SeekNow((_pendingSeek ?? _session?.Position ?? TimeSpan.Zero) + delta));

    /// <summary>
    /// Springt zu einer Stelle (Zeit ab Beginn). Vorwärts gehen die Pakete bis dahin sofort raus.
    /// Rückwärts geht das nicht direkt: Das Spiel wird per "Transfer" zu uns selbst neu verbunden, und die neue
    /// Verbindung spult bis zur Stelle vor. Klappt der Transfer nicht, gilt die Stelle beim nächsten Verbinden.
    /// </summary>
    public void Seek(TimeSpan target) => _commands.Enqueue(() => SeekNow(target));

    private void SeekNow(TimeSpan target)
    {
        target = TimeSpan.FromMilliseconds(Math.Clamp(target.TotalMilliseconds, 0, _script.Duration.TotalMilliseconds));
        var session = _session;
        if (session is null || _connection is not { IsConnected: true, IsClosed: false })
        {
            _pendingSeek = target;
            Write($"Spul-Stelle {Format(target)} gemerkt: Sie gilt, sobald Minecraft verbunden ist.");
            return;
        }
        if (session.Phase != ReplayPhase.LoggingIn && session.SeekForward(target))
        {
            _pendingSeek = null;
            Write($"Vorgespult zu {Format(target)}.");
            return;
        }
        if (session.Phase == ReplayPhase.LoggingIn)
        {
            // Während der Anmeldung nur merken: Die Welt wird gleich bis dahin vorgespult.
            session.SeekForward(target);
            _pendingSeek = null;
            return;
        }
        _pendingSeek = target;
        Write($"Zurückspulen zu {Format(target)}: Minecraft verbindet sich neu …");
        session.SendNow(ReplaySession.TransferPacket(Port));
    }

    /// <summary>
    /// Wechselt zu einer anderen Aufnahme, ohne dass man das Replay verlassen muss: Ist Minecraft verbunden,
    /// schickt der Server ein "Transfer" zu sich selbst, und die neue Verbindung spielt die neue Aufnahme ab
    /// (wie beim Zurückspulen). Pause wird aufgehoben, die Geschwindigkeit bleibt.
    /// </summary>
    public void SwitchTo(ReplayScript script) => _commands.Enqueue(() =>
    {
        _script = script;
        _pendingSeek = null;
        _paused = false;
        Write($"Neue Aufnahme: {script.Entries.Count} Pakete, {script.Duration.TotalSeconds:0} s.");
        if (script.SpectatorSummary is { } spectator)
        {
            Write(spectator);
        }
        if (_session is not null && _connection is { IsConnected: true, IsClosed: false })
        {
            Write("Minecraft verbindet sich für die neue Aufnahme neu …");
            _session.SendNow(ReplaySession.TransferPacket(Port));
        }
    });

    /// <summary>
    /// Beendet das Replay für das Spiel: Minecraft geht ohne Fehlermeldung zurück ins Hauptmenü.
    /// Danach kann der Server mit <see cref="Stop"/> beendet werden (kurz warten, damit das Paket noch rausgeht).
    /// </summary>
    public void Leave() => _commands.Enqueue(() =>
    {
        if (_session is not null && _connection is { IsConnected: true, IsClosed: false })
        {
            Write("Replay beendet: Minecraft geht zurück ins Hauptmenü.");
            _session.SendNow(ReplaySession.DisconnectPacket());
        }
    });

    private static string Format(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    public void Dispose() => Stop();

    private static Socket Bind(int preferredPort)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.ReceiveBufferSize = 4 * 1024 * 1024;
        socket.SendBufferSize = 4 * 1024 * 1024;
        if (OperatingSystem.IsWindows())
        {
            // Ohne diese Einstellung meldet Windows nach einem "Port nicht erreichbar" (ICMP) bei jedem
            // weiteren Empfang einen Fehler. SIO_UDP_CONNRESET = 0x9800000C.
            socket.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null);
        }
        try
        {
            socket.Bind(new IPEndPoint(IPAddress.Loopback, preferredPort));
        }
        catch (SocketException)
        {
            socket.Bind(new IPEndPoint(IPAddress.Loopback, 0)); // belegt: freien Port nehmen
        }
        return socket;
    }

    private long Now => _clock.ElapsedMilliseconds;

    private void Run()
    {
        var socket = _socket!;
        var buffer = new byte[RakNetIds.MaxMtu + 64];
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        try
        {
            while (!_stopRequested)
            {
                // Bis zu 2 ms auf Daten warten, dann alles Angekommene lesen.
                if (socket.Poll(2000, SelectMode.SelectRead))
                {
                    while (socket.Available > 0)
                    {
                        int length;
                        try
                        {
                            length = socket.ReceiveFrom(buffer, ref from);
                        }
                        catch (SocketException)
                        {
                            break;
                        }
                        HandleUdp(buffer.AsMemory(0, length).ToArray(), (IPEndPoint)from);
                    }
                }
                while (_commands.TryDequeue(out var command))
                {
                    command();
                }
                TickConnection();
                PublishStatus();
            }
            _connection?.Disconnect(Now);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or SocketException)
        {
            Write($"Netzwerkfehler: {ex.Message}");
        }
        catch (Exception ex)
        {
            Write($"Unerwarteter Fehler im Replay-Server: {ex}");
        }
        finally
        {
            PublishStatus(running: false);
        }
    }

    private void HandleUdp(byte[] data, IPEndPoint from)
    {
        if (data.Length == 0)
        {
            return;
        }
        try
        {
            if ((data[0] & RakNetIds.FlagDatagram) != 0)
            {
                if (_connection is not null && _connection.Remote.Equals(from))
                {
                    _connection.HandleDatagram(data, Now);
                }
                return;
            }
            HandleOffline(data, from);
        }
        catch (ProtocolException ex)
        {
            Write($"Ungültiges Paket vom Spiel ignoriert: {ex.Message}");
        }
    }

    /// <summary>Nachrichten vor dem Verbindungsaufbau: Serverliste und MTU-Aushandlung.</summary>
    private void HandleOffline(byte[] data, IPEndPoint from)
    {
        var reader = new ByteReader(data);
        var id = reader.U8();
        switch (id)
        {
            case RakNetIds.UnconnectedPing:
            case RakNetIds.UnconnectedPingOpenConnections:
                {
                    var pingTime = reader.I64BE();
                    if (_pingedFrom.Add("ping"))
                    {
                        // Nur beim ersten Mal: zeigt, dass der Server erreichbar ist. Die NetherNet-Brücke fragt alle
                        // 5 Sekunden (jedes Mal von einem anderen Port), das würde das Protokoll nur füllen.
                        Write($"Serverliste: erste Anfrage nach dem Server ({from}). Der Server ist erreichbar.");
                    }
                    var pong = new ByteWriter(128);
                    pong.U8(RakNetIds.UnconnectedPong);
                    pong.I64BE(pingTime);
                    pong.I64BE(_guid);
                    pong.Bytes(RakNetIds.Magic);
                    pong.RakString(Motd());
                    SendTo(pong.ToArray(), from);
                    break;
                }
            case RakNetIds.OpenConnectionRequest1:
                {
                    ExpectMagic(reader);
                    var protocol = reader.U8();
                    if (protocol != RakNetIds.ProtocolVersion)
                    {
                        var reply = new ByteWriter(26);
                        reply.U8(RakNetIds.IncompatibleProtocolVersion);
                        reply.U8(RakNetIds.ProtocolVersion);
                        reply.Bytes(RakNetIds.Magic);
                        reply.I64BE(_guid);
                        SendTo(reply.ToArray(), from);
                        Write($"Spiel spricht RakNet-Version {protocol}, erwartet {RakNetIds.ProtocolVersion}.");
                        return;
                    }
                    if (_pingedFrom.Add("ocr1:" + from))
                    {
                        Write($"Minecraft beginnt den Verbindungsaufbau ({from}, Paketgröße {data.Length + RakNetIds.UdpIpHeaderSize}).");
                    }
                    // Das Spiel füllt die Anfrage mit Nullen auf: Ihre Größe (+ IP/UDP-Kopf) ist die gewünschte MTU.
                    var mtu = Math.Clamp(data.Length + RakNetIds.UdpIpHeaderSize, RakNetIds.MinMtu, RakNetIds.MaxMtu);
                    var reply1 = new ByteWriter(28);
                    reply1.U8(RakNetIds.OpenConnectionReply1);
                    reply1.Bytes(RakNetIds.Magic);
                    reply1.I64BE(_guid);
                    reply1.Bool(false); // keine "Security" → kein Cookie
                    reply1.U16BE((ushort)mtu);
                    SendTo(reply1.ToArray(), from);
                    break;
                }
            case RakNetIds.OpenConnectionRequest2:
                {
                    ExpectMagic(reader);
                    reader.Address(); // Adresse des Servers aus Sicht des Spiels
                    var mtu = Math.Clamp((int)reader.U16BE(), RakNetIds.MinMtu, RakNetIds.MaxMtu);
                    reader.I64BE(); // GUID des Spiels

                    var reply2 = new ByteWriter(40);
                    reply2.U8(RakNetIds.OpenConnectionReply2);
                    reply2.Bytes(RakNetIds.Magic);
                    reply2.I64BE(_guid);
                    reply2.Address(from);
                    reply2.U16BE((ushort)mtu);
                    reply2.Bool(false); // keine Verschlüsselung auf RakNet-Ebene
                    SendTo(reply2.ToArray(), from);

                    if (_connection is { IsClosed: false } old && !old.Remote.Equals(from))
                    {
                        old.Disconnect(Now);
                    }
                    if (_connection is null || _connection.IsClosed || !_connection.Remote.Equals(from) || _connection.IsConnected)
                    {
                        NewConnection(from, mtu);
                    }
                    break;
                }
            default:
                break; // Unbekannt: ignorieren
        }
    }

    private void NewConnection(IPEndPoint from, int mtu)
    {
        var connection = new RakNetConnection(from, mtu, data => SendTo(data, from), Now);
        var session = new ReplaySession(_script, message => connection.Send(message), Write)
        {
            Paused = _paused,
            Speed = _speed,
        };
        if (_pendingSeek is { } seek)
        {
            session.SeekForward(seek);
            _pendingSeek = null;
            Write($"Neue Verbindung spult bis {Format(seek)} vor.");
        }
        connection.Connected += () => Write($"Spiel verbunden (MTU {connection.Mtu}). Anmeldung läuft …");
        connection.GameMessage += message =>
        {
            try
            {
                session.OnGameMessage(message);
            }
            catch (ProtocolException ex)
            {
                Write($"Minecraft-Paket vom Spiel nicht lesbar: {ex.Message}");
            }
        };
        _connection = connection;
        _session = session;
        Write($"Verbindungsaufbau von {from} …");
    }

    private void TickConnection()
    {
        if (_connection is null || _session is null)
        {
            return;
        }
        var now = Now;
        if (_connection.IsConnected && !_connection.IsClosed)
        {
            _session.Tick(now);
        }
        _connection.Tick(now);
        if (_connection.IsClosed)
        {
            Write($"Verbindung beendet: {_connection.CloseReason} " +
                  $"({_session.SentPackets} von {_script.Entries.Count} Paketen gesendet, {_connection.Resends} Mal nachgesendet).");
            if (_session.AnsweredSubChunkRequests > 0)
            {
                Write($"Nach dem Spulen {_session.AnsweredSubChunkRequests} Blöcke-Anfragen aus der Aufnahme beantwortet.");
            }
            if (_session.ReceivedCounts.Count > 0)
            {
                Write("Vom Spiel empfangen: " + string.Join(", ",
                    _session.ReceivedCounts.OrderBy(p => p.Key).Select(p => $"{p.Key}×{p.Value}")));
            }
            _connection = null;
            _session = null;
        }
    }

    private void PublishStatus(bool running = true)
    {
        var connection = _connection;
        var session = _session;
        lock (_statusLock)
        {
            _status = new ReplayServerStatus(
                IsRunning: running,
                ClientConnected: connection is { IsConnected: true, IsClosed: false },
                Phase: session?.Phase,
                Position: session?.Position ?? TimeSpan.Zero,
                Duration: _script.Duration,
                SentPackets: session?.SentPackets ?? 0,
                TotalPackets: _script.Entries.Count,
                BytesSent: connection?.BytesSent ?? _status.BytesSent,
                Resends: connection?.Resends ?? _status.Resends,
                Paused: _paused,
                Speed: _speed,
                PendingSeek: _pendingSeek);
        }
    }

    /// <summary>Text für die Serverliste. Aufbau wie bei echten Bedrock-Servern, durch ";" getrennt.</summary>
    private string Motd()
    {
        var protocol = _script.ProtocolVersion ?? _options.FallbackProtocolVersion;
        return $"MCPE;{_options.ServerName};{protocol};{_options.GameVersion};0;1;{_guid};Kairo Client;Survival;1;{Port};{Port};0;";
    }

    private static void ExpectMagic(ByteReader reader)
    {
        if (!reader.Slice(16).Span.SequenceEqual(RakNetIds.Magic))
        {
            throw new ProtocolException("RakNet-Kennung (Magic) fehlt.");
        }
    }

    private void SendTo(byte[] data, IPEndPoint to)
    {
        try
        {
            _socket?.SendTo(data, to);
        }
        catch (SocketException ex)
        {
            Write($"Senden fehlgeschlagen: {ex.Message}");
        }
    }

    private void Write(string message) => Log?.Invoke(message);
}
