#pragma once
#include <cstdint>
#include <string>

namespace bc::game::packets
{
    // ---------------------------------------------------------------------------
    // Netzwerkpakete von Minecraft mitlesen (Grundlage der Replay Mod)
    //
    // Der Server (oder in einer eigenen Welt der eingebaute Server) schickt dem
    // Spiel kleine Nachrichten: "Chunk sieht so aus", "Spieler steht hier", ...
    // Minecraft baut daraus, was man sieht. Für ein Replay speichern wir diese
    // Nachrichten und schicken sie später noch einmal.
    //
    // So kommen wir an die Pakete (alles in Minecraft 1.26.70 nachgeprüft):
    //
    //   1. MinecraftPackets::createPacket(id) erzeugt ein leeres Paket jeder Art.
    //      Gefunden per Signatur (siehe Signatures.cpp).
    //   2. Jedes Paket kennt seinen "Dispatcher": die kleine Funktion, die ein
    //      empfangenes Paket an den Empfänger weiterreicht. Diese Funktion hängen
    //      wir ein. Sie läuft für JEDES empfangene Paket dieser Art.
    //   3. Jedes Paket kann sich selbst in Bytes umwandeln (Packet::write), genau
    //      so, wie es über das Netz geht. Dafür brauchen wir einen "BinaryStream"
    //      von Minecraft; dessen Bauplan finden wir über einen Fehlertext im Spiel.
    //
    //   4. Fürs Senden hängen wir die write-Funktion einzelner Paketarten ein
    //      (siehe kObservedSentIds). Sie schreibt das Paket in den Sende-Puffer;
    //      wir lesen danach ab, was dazugekommen ist.
    //
    // Wichtig: Die Hooks LESEN nur. Jedes Paket wird unverändert an Minecraft
    // weitergegeben, es wird nichts blockiert, verändert oder zusätzlich gesendet.
    //
    // Sicherheitsnetz wie bei allen Spiel-Hooks (siehe GameHooks.h): Passt etwas
    // nicht genau zum erwarteten Aufbau, werden keine Hooks gesetzt.
    // ---------------------------------------------------------------------------

    // Höchste Paketnummer, die wir berücksichtigen (1.26.70 nutzt bis 367).
    constexpr int kMaxPacketId = 1024;

    // Ein empfangenes Paket, so wie es der Hook sieht.
    struct Received
    {
        int id = 0;                       // Paketnummer, z. B. 11 = StartGame
        const void* packet = nullptr;     // das Paket-Objekt in Minecraft (nur während des Aufrufs gültig)
        const void* receiverType = nullptr; // Wer empfängt? (Bauplan des Empfängers, unterscheidet Spiel und eingebauten Server)
    };

    // Ein Paket, das das Spiel gerade in Bytes umwandelt, um es an einen fremden Server zu SENDEN.
    // (Im Einzelspieler gehen Pakete ohne Umwandlung an den eingebauten Server; die sieht man als Received.)
    struct Sent
    {
        int id = 0;                 // Paketnummer, z. B. 144 = PlayerAuthInput
        const char* data = nullptr; // Inhalt ohne Paket-Kopf, nur während des Aufrufs gültig
        size_t size = 0;
        bool mayHaveHeader = false; // über write(stream, ctx) gelesen: evtl. steht der Paket-Kopf davor
    };

    // Pakete, deren Senden wir mitlesen (Replay: eigene Bewegung, Schläge, Gegenstand in der Hand, Bauen).
    // Bewusst NICHT dabei: Login (enthält Zugangsdaten) und alles andere, was ein Replay nicht braucht.
    constexpr int kObservedSentIds[] = {
        144, // PlayerAuthInput: Position, Blickrichtung, Tasten
        44,  // Animate: Arm schwingen
        31,  // MobEquipment: Gegenstand in der Hand
        30,  // InventoryTransaction: Blöcke setzen, Gegenstände benutzen
        36,  // PlayerAction: Abbauen beginnen/abbrechen, Springen, ...
        33,  // Interact: mit Figuren interagieren
    };

    using SentObserver = void (*)(const Sent& sent);

    // Wird für jedes empfangene Paket aufgerufen, BEVOR Minecraft es verarbeitet.
    // Läuft im Netzwerk-/Spiel-Thread von Minecraft: kurz halten, nichts blockieren.
    using Observer = void (*)(const Received& received);

    // Sucht alles Nötige und setzt die Hooks. Mehrfacher Aufruf ist harmlos.
    // false + error, wenn etwas nicht passt (dann ist nichts eingehängt).
    bool Install(std::string& error);

    bool IsInstalled();

    // Beobachter setzen (nullptr = keiner). Es gibt genau einen.
    void SetObserver(Observer observer);

    // Beobachter fürs Senden setzen (nullptr = keiner). Läuft im Thread, der das Paket sendet.
    void SetSentObserver(SentObserver observer);

    // Name der Paketart, z. B. "StartGamePacket". Leer, wenn unbekannt.
    const std::string& Name(int id);

    // Paket in die Bytes umwandeln, die auch über das Netz gehen würden (ohne Paket-Kopf).
    // false, wenn das nicht ging (dann ist out leer).
    bool Serialize(const void* packet, std::string& out);

    // Für Diagnose-Dateien: wie oft die Sende-Hooks liefen (zeigt, ob sie die richtigen Stellen treffen).
    std::string SendStatistics();

    // Für Diagnose-Dateien: was wurde gefunden, wie viele Hooks, Selbsttest.
    std::string Describe();
}
