#pragma once
#include <cstdint>
#include <string>

namespace bc::replay::diagnostics
{
    // ---------------------------------------------------------------------------
    // Replay-Test 1: Paket-Diagnose
    //
    // Bevor wir die Replay Mod bauen, prüfen wir zwei Fragen:
    //   1. Kommen in einer eigenen Welt (Einzelspieler) Chunks, Mobs und Spieler
    //      überhaupt als Pakete beim Spiel an? Auf Servern ja, in eigenen Welten
    //      ist das offen.
    //   2. Lassen sich die Pakete in Bytes umwandeln, und wie viel Speicher braucht
    //      eine Minute Spiel?
    //
    // Die Diagnose zählt jedes empfangene Paket (nach Art und Empfänger) und
    // speichert die ersten Minuten als Rohdaten. Ergebnis in
    // %AppData%\BedrockClient\replay-test\:
    //   packets.txt      Zusammenfassung zum Lesen (wird alle 5 Sekunden aktualisiert)
    //   packets-raw.bin  die Pakete selbst, für die Auswertung beim Entwickeln
    //
    // Nur lesen: Pakete werden nicht verändert, blockiert oder gesendet.
    // ---------------------------------------------------------------------------

    enum class Status
    {
        Idle,      // nicht gestartet
        Preparing, // sucht die Funktionen in Minecraft (dauert ein paar Sekunden)
        Running,   // zählt und speichert
        Stopped,   // beendet, Dateien geschrieben
        Failed,    // nicht möglich, Grund in Message()
    };

    struct Summary
    {
        double seconds = 0.0;
        uint64_t packets = 0;
        uint64_t bytes = 0;      // umgewandelte Paket-Bytes (ohne Komprimierung)
        uint64_t rawBytes = 0;   // davon in packets-raw.bin gespeichert
        uint64_t failures = 0;   // Pakete, die sich nicht umwandeln ließen
        bool startGameSeen = false;
        bool rawCapturing = false;
    };

    void Start();
    void Stop();

    Status GetStatus();
    std::string Message();
    Summary GetSummary();

    // Ordner mit den Ergebnissen, zum Anzeigen im Menü.
    std::string ResultFolder();
}
