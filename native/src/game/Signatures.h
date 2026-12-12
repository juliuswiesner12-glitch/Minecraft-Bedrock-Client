#pragma once
#include <cstdint>
#include <string>
#include <vector>

namespace bc::game
{
    // ---------------------------------------------------------------------------
    // Signaturen: Funktionen in Minecraft wiederfinden
    //
    // Minecraft hat keine offizielle Mod-Schnittstelle. Um z. B. den Helligkeits-
    // wert zu ändern, müssen wir eine bestimmte Funktion im Spiel finden. Ihre
    // Adresse ändert sich mit jedem Update, ihr Maschinencode aber oft nur wenig.
    // Eine "Signatur" ist ein Stück dieses Maschinencodes, z. B.
    //     48 83 EC 28 48 8B 01 ? ? 41 B8
    // ("?" = dieses Byte ist egal). Wir suchen das Muster im Programmcode von
    // Minecraft.
    //
    // Sicherheitsregel: Eine Signatur zählt nur, wenn sie GENAU EINMAL vorkommt.
    // Passt sie keinmal (Update hat den Code geändert) oder mehrmals (Muster zu
    // ungenau), geben wir nullptr zurück. Der Mod, der sie braucht, schaltet sich
    // dann ab bzw. nutzt seinen Ersatzweg – lieber kein Feature als ein Absturz.
    //
    // Eigene Signaturen (z. B. nach einem Minecraft-Update) kann man ohne neu zu
    // bauen in %AppData%\BedrockClient\signatures.cfg eintragen:
    //     Options::getGamma=48 83 EC 28 ...
    // Diese werden vor den eingebauten probiert.
    // ---------------------------------------------------------------------------

    struct SignatureResult
    {
        void* address = nullptr;
        std::string detail; // für das Log: welches Muster gepasst hat bzw. warum keins
    };

    // Sucht die Funktion mit diesem Namen (z. B. "Options::getGamma").
    SignatureResult FindFunction(const std::string& name);

    // Gibt es für diesen Namen überhaupt ein Muster (eingebaut oder in signatures.cfg)?
    bool HasSignature(const std::string& name);

    // Wie oft kommt das Muster im Programmcode von Minecraft vor? Zählt höchstens bis "limit".
    // Bei einem ungültigen Muster: 0.
    size_t CountMatches(const std::string& pattern, size_t limit, void** firstMatch);

    // Alle Fundstellen eines Musters (höchstens "limit"). Leer bei ungültigem Muster.
    std::vector<void*> FindAll(const std::string& pattern, size_t limit);

    // Für die Diagnose: Text (mit abschließender 0) in den Daten von Minecraft suchen ...
    std::vector<const void*> FindString(const char* text, size_t limit);
    // ... und Stellen im Code, die per "lea reg, [rip+...]" darauf zeigen.
    std::vector<const void*> FindRipReferences(const void* target, size_t limit);
    // ... und 8-Byte-Zeiger in den Daten von Minecraft, die genau auf "target" zeigen
    // (z. B. Einträge in Bauplänen/vtables). Höchstens "limit" Fundstellen.
    std::vector<const void*> FindPointers(const void* target, size_t limit);
    // ... und 4-Byte-Werte (auf 4 Byte ausgerichtet), z. B. RVAs in den Typ-Informationen (RTTI).
    std::vector<const void*> FindDwords(uint32_t value, size_t limit);
    uintptr_t ModuleBase();
    // Für die Diagnose: Abschnitte und lesbare Bereiche von Minecraft.exe.
    std::string DescribeModule();

    // Liegt die Adresse im Programmcode von Minecraft (und ist lesbar)?
    bool IsCodeAddress(const void* address, size_t length);
}
