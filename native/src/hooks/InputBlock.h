#pragma once
#include <windows.h>

namespace bc::input
{
    // ---------------------------------------------------------------------------
    // Spiel-Eingaben sperren, solange das Mod-Menü offen ist
    //
    // Fenster-Nachrichten (WM_KEYDOWN, WM_LBUTTONDOWN, ...) fängt schon
    // InputHook.cpp ab. Minecraft liest Maus und Tasten aber zusätzlich auf
    // anderen Wegen, deshalb hat man sich bei offenem Menü gedreht und Blöcke
    // abgebaut. Hier werden diese Wege bei offenem Menü "stummgeschaltet":
    //
    //   - Raw Input (GetRawInputData / GetRawInputBuffer): Mausbewegung, Mausrad
    //     und "gedrückt"-Ereignisse werden auf 0 gesetzt. "Losgelassen" bleibt,
    //     sonst würde z. B. W nach dem Schließen hängen bleiben.
    //   - GetCursorPos: Minecraft sieht den Mauszeiger dort, wo es ihn zuletzt
    //     hingesetzt hat (Bildmitte), also keine Bewegung.
    //   - GetAsyncKeyState / GetKeyState: Minecraft sieht keine gedrückten Tasten.
    //
    // Unsere eigenen Aufrufe (Menü, Keystrokes, ...) sind ausgenommen: Wir prüfen,
    // ob der Aufruf aus unserer DLL kommt.
    //
    // Damit wir wissen, welchen Weg Minecraft wirklich nutzt, steht beim ersten
    // Aufruf jeder Funktion eine Zeile in mods.log.
    // ---------------------------------------------------------------------------
    void InstallInputBlock(HMODULE self);

    // Beim Öffnen des Menüs: Hält Minecraft gerade die Maus (man spielt)? Dann sieht das
    // Spiel den Zeiger in der Mitte (keine Drehung). Sonst (Minecraft-Menü offen) sieht es
    // ihn weit außerhalb des Fensters, damit nichts hinter dem Mod-Menü markiert wird.
    void OnMenuOpened(bool gameHadMouse);

    // Von HookedSetCursorPos: wohin Minecraft den Zeiger gesetzt hat.
    void NoteGameCursorPosition(int x, int y);
}
