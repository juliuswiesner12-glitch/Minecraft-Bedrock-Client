#pragma once
#include <string>
#include <vector>

namespace bc::game
{
    // ---------------------------------------------------------------------------
    // Hooks in Minecraft-Interna – mit Sicherheitsnetz
    //
    // Menü und Overlays hängen nur an DirectX und überstehen Updates. Fullbright
    // und echter FOV-Zoom brauchen dagegen Funktionen IM Spiel (siehe
    // Signatures.h). Die können nach einem Update fehlen oder sich verändert
    // haben. Deshalb gilt für jeden solchen Hook:
    //
    //   1. Signatur nicht eindeutig gefunden -> Hook wird nicht gesetzt, der Mod
    //      nutzt seinen Ersatzweg. Steht in mods.log und im Mod-Menü unter "Status".
    //   2. Hook gesetzt, liefert aber unplausible Werte -> Mod hört sofort auf,
    //      etwas zu ändern (Disable), und reicht nur noch das Original durch.
    //   3. Absturzschutz: Ist Minecraft beim letzten Mal kurz nach dem Aktivieren
    //      der Hooks abgestürzt, bleiben sie diesmal aus (einmalig, steht im Log).
    //   4. Hauptschalter "Spiel-Hooks verwenden" im Mod-Menü (gamehooks.enabled).
    // ---------------------------------------------------------------------------

    enum class HookState
    {
        Active,   // gefunden und eingehängt
        NotFound, // Signatur passt nicht zu dieser Minecraft-Version
        Failed,   // gefunden, aber MinHook konnte nicht umleiten
        Disabled, // zur Laufzeit abgeschaltet (unplausible Werte)
        Skipped,  // nicht versucht (Hauptschalter aus oder Absturzschutz)
    };

    struct HookInfo
    {
        std::string name;    // z. B. "Options::getGamma"
        std::string feature; // z. B. "Fullbright"
        HookState state = HookState::Skipped;
        std::string detail;
    };

    // Beim Start einmal aufrufen. Prüft den Absturzschutz.
    // Rückgabe: dürfen in dieser Sitzung Spiel-Hooks gesetzt werden?
    bool BeginSession(bool enabledInSettings);

    // Sucht die Funktion per Signatur und legt einen MinHook-Hook an
    // (aktiviert wird er zusammen mit allen anderen in dllmain.cpp).
    // Rückgabe true = Hook ist gesetzt, *original zeigt auf die Originalfunktion.
    bool CreateHook(const char* signatureName, const char* feature, void* detour, void** original);

    // Für Hooks, die nicht über CreateHook entstehen (z. B. die vielen Paket-Hooks der Replay Mod):
    // Eintrag für Log und Statusliste im Mod-Menü anlegen bzw. aktualisieren.
    void Report(const char* name, const char* feature, HookState state, const std::string& detail);

    // Dürfen in dieser Sitzung Spiel-Hooks gesetzt werden (Hauptschalter, Absturzschutz)?
    bool HooksAllowed();

    // Absturzschutz (wieder) scharf schalten, z. B. bevor zur Laufzeit neue Hooks gesetzt werden.
    void ArmCrashGuard();

    // Nach dem Anlegen aller Hooks: Wurde keiner gesetzt, braucht es auch keinen Absturzschutz.
    void FinishInstall();

    // Von einem Hook aus aufrufen, wenn ein Wert nicht stimmen kann. Loggt einmalig.
    void Disable(const char* signatureName, const std::string& reason);

    // Von einem Hook aus aufrufen, wenn alles plausibel war (sehr billig).
    void ReportHealthy();

    // Pro Bild aus dem Zeichen-Thread: entfernt die Absturz-Markierung, sobald
    // die Hooks eine Weile fehlerfrei liefen.
    void Tick();

    // Beim normalen Beenden von Minecraft.
    void EndSession();

    // Für die Anzeige im Mod-Menü.
    std::vector<HookInfo> Snapshot();

    // Warum wurden die Hooks in dieser Sitzung übersprungen? Leer = nicht übersprungen.
    std::string SkipReason();

    const char* StateText(HookState state);
}
