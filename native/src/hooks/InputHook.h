#pragma once
#include <windows.h>

namespace bc::input
{
    enum class MouseButton { Left, Right };

    // Startet alles, was nicht vom Spielfenster abhängt
    // (Maus-Zähler für CPS, Umleitung von ClipCursor/SetCursorPos).
    bool Install(HMODULE self);

    // Hängt sich in die Nachrichten des Spielfensters ein (Taste K, Eingaben fürs Menü).
    // Wird beim ersten Bild aufgerufen, sobald wir das Fenster kennen.
    void AttachToWindow(HWND window);

    HWND GameWindow();

    // Ist Minecraft gerade das aktive Fenster? Overlays reagieren nur dann auf Tasten.
    bool IsGameFocused();

    // Ist die Taste gerade gedrückt? (Nur, wenn Minecraft aktiv ist.)
    bool IsKeyDown(int virtualKey);

    // Hält Minecraft gerade die Maus fest (= man spielt, kein Menü offen)?
    // Erkennt das daran, dass Minecraft den Mauszeiger laufend in die Mitte setzt
    // (SetCursorPos) oder ihn im Fenster einsperrt (ClipCursor).
    bool IsMouseCapturedByGame();

    // Anzahl echter Klicks in der letzten Sekunde.
    int ClicksPerSecond(MouseButton button);

    // Mausrad-Bewegung seit dem letzten Aufruf (für Zoom). Positiv = nach vorne gedreht.
    float ConsumeWheelDelta();

    // Muss im Zeichen-Thread vor jedem ImGui-Frame aufgerufen werden.
    // Gibt die gesammelten Fenster-Nachrichten an ImGui weiter (siehe InputHook.cpp).
    void FlushToImGui();

    // Öffnet bzw. schließt das Mod-Menü (wie Taste K).
    void SetMenuOpen(bool open);

    // Gibt die Maus frei bzw. lässt Minecraft sie wieder einfangen.
    void OnMenuToggled(bool open);
}
