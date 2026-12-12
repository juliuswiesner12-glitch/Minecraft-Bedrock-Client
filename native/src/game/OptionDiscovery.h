#pragma once
#include <string>

namespace bc::game::discovery
{
    // ---------------------------------------------------------------------------
    // Automatische Erkennung von Einstellungs-Funktionen im Spiel
    //
    // Problem: Nach einem Minecraft-Update passen die eingebauten Signaturen für
    // Fullbright und echten Zoom oft nicht mehr (so bei 1.26.70).
    //
    // Idee: Minecraft hat für jede Einstellung (Helligkeit, Sichtfeld, ...) eine
    // kleine Funktion, die den Wert liefert ("Getter"). Diese Getter sehen alle
    // gleich aus, nur die Nummer der Einstellung unterscheidet sich. Wir finden
    // also leicht ALLE Getter, wissen aber nicht, welcher die Helligkeit ist.
    //
    // Lösung: Der Spieler bewegt den Regler einmal ganz nach links und rechts.
    // Wir beobachten (ohne etwas zu verändern), welcher Getter dabei von 0 auf 1
    // (Helligkeit) bzw. von 30 auf 110 (Sichtfeld) wandert. Genau einer -> gefunden.
    // Dessen Muster speichern wir in signatures.cfg; ab dem nächsten Start wird es
    // wie eine eingebaute Signatur benutzt. In dieser Sitzung wirkt es sofort.
    //
    // Sicherheit: Die Beobachtungs-Hooks reichen nur durch, bis einer erkannt ist.
    // Es werden nur Funktionen genommen, die nachweislich eine Kommazahl liefern.
    // Der Absturzschutz aus GameHooks gilt auch hier.
    // ---------------------------------------------------------------------------

    enum class Target
    {
        Gamma,       // Helligkeit, Regler 0.0 – 1.0
        FieldOfView, // Sichtfeld, Regler 30 – 110
    };

    enum class Status
    {
        Idle,      // nichts gestartet
        Listening, // wartet darauf, dass der Regler bewegt wird
        Found,     // erkannt und aktiv, Muster gespeichert
        Failed,    // nicht möglich (Grund in Message)
    };

    // Ändert den Wert, den Minecraft vom erkannten Getter bekommt.
    using Transform = float (*)(float original);

    // Beim Start: Getter suchen (setzt noch keine Hooks) und Anzahl ins Log schreiben.
    void Scan();

    // Mods melden hier, wie sie den Wert verändern wollen (Fullbright, Zoom).
    void SetTransform(Target target, Transform transform);

    // Erkennung starten (setzt beim ersten Mal die Beobachtungs-Hooks).
    void Start(Target target);
    void Cancel(Target target);

    Status GetStatus(Target target);
    std::string Message(Target target);

    // Ist für dieses Ziel in dieser Sitzung ein Getter erkannt und aktiv?
    bool IsActive(Target target);

    // Pro Bild aus dem Zeichen-Thread: wertet die Beobachtungen aus.
    void Tick();

    // Name in signatures.cfg, z. B. "Options::getGamma".
    const char* SignatureName(Target target);
}
