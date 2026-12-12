#pragma once
#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

namespace bc::replay::player
{
    // ---------------------------------------------------------------------------
    // Replay abspielen, direkt aus dem Spiel heraus.
    //
    // Minecraft kann eine Welt nur anzeigen, wenn ein Server sie schickt. Deshalb startet die Mod beim
    // Klick auf "Abspielen" das kleine Programm KairoReplayHost.exe (liegt neben KairoClient.exe). Es spielt
    // die Aufnahme als Server auf 127.0.0.1 ab und verbindet Minecraft damit. Für den Nutzer sieht das
    // wie ein Ladebildschirm aus; der Kairo Client muss dafür nicht offen sein.
    //
    // Die Mod steuert das Programm über eine Named Pipe mit Textbefehlen (siehe ReplayControl.cs):
    // Pause, Geschwindigkeit, Spulen, Verlassen. Das Programm beendet sich mit Minecraft (Job-Objekt),
    // es bleibt also nie etwas im Hintergrund hängen.
    //
    // Alles Blockierende (Programm starten, Pipe lesen/schreiben) läuft in einem eigenen Thread;
    // die Funktionen hier kehren sofort zurück und sind aus dem Zeichen-Thread aufrufbar.
    // ---------------------------------------------------------------------------

    struct Recording
    {
        std::filesystem::path path;
        std::string name;    // Dateiname ohne Endung (UTF-8)
        std::string date;    // "12.12.2026 21:40" (Änderungsdatum der Datei)
        uint64_t bytes = 0;
        int64_t sortKey = 0; // für "neueste zuerst"
    };

    // Alle Aufnahmen (*.bin) in %AppData%\BedrockClient\replays und \replay-test, neueste zuerst.
    std::vector<Recording> ListRecordings();

    enum class State
    {
        Idle,       // kein Replay
        Starting,   // Programm wird gestartet, Aufnahme wird geladen
        Connecting, // Server läuft, Minecraft verbindet sich
        Playing,    // Minecraft ist im Replay
        Failed,     // Fehler, Text in Status::message
    };

    struct Status
    {
        State state = State::Idle;
        double position = 0.0; // Sekunden
        double duration = 0.0;
        double speed = 1.0;
        double pendingSeek = -1.0; // >= 0: Minecraft verbindet sich gerade neu (Zurückspulen)
        bool paused = false;
        bool finished = false;     // alle Pakete gesendet
        int port = 0;              // Port des Replay-Servers (zum manuellen Eintragen)
        std::string name;          // Name der Aufnahme
        std::string message;       // Fehlertext (bei Failed)
    };

    // Startet ein Replay. Ein laufendes wird vorher beendet.
    void Play(const Recording& recording);

    void SetPaused(bool paused);
    void SetSpeed(double speed);
    void Seek(double seconds);
    void SeekBy(double seconds);

    // Öffnet den Verbindungs-Link noch einmal (falls Minecraft sich nicht von selbst verbunden hat).
    void Reconnect();

    // Replay beenden: Minecraft geht zurück ins Hauptmenü, das Programm beendet sich.
    void Leave();

    Status GetStatus();

    // Ordner für eigene Aufnahmen (zum Anzeigen im Menü).
    std::string RecordingsFolder();
}
