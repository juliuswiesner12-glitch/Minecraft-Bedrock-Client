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

    // Wird für jedes empfangene Paket aufgerufen, BEVOR Minecraft es verarbeitet.
    // Läuft im Netzwerk-/Spiel-Thread von Minecraft: kurz halten, nichts blockieren.
    using Observer = void (*)(const Received& received);

    // Sucht alles Nötige und setzt die Hooks. Mehrfacher Aufruf ist harmlos.
    // false + error, wenn etwas nicht passt (dann ist nichts eingehängt).
    bool Install(std::string& error);

    bool IsInstalled();

    // Beobachter setzen (nullptr = keiner). Es gibt genau einen.
    void SetObserver(Observer observer);

    // Name der Paketart, z. B. "StartGamePacket". Leer, wenn unbekannt.
    const std::string& Name(int id);

    // Paket in die Bytes umwandeln, die auch über das Netz gehen würden (ohne Paket-Kopf).
    // false, wenn das nicht ging (dann ist out leer).
    bool Serialize(const void* packet, std::string& out);

    // Für Diagnose-Dateien: was wurde gefunden, wie viele Hooks, Selbsttest.
    std::string Describe();
}
