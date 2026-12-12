#pragma once
#include <atomic>

namespace bc
{
    // Zustand, den mehrere Teile der DLL gemeinsam benutzen.
    //
    // Warum std::atomic? Minecraft zeichnet das Bild in einem anderen Thread, als es
    // Tastatur und Maus verarbeitet. Beide Threads lesen/schreiben diese Werte.
    // "atomic" garantiert, dass dabei nichts durcheinanderkommt.
    struct ClientState
    {
        std::atomic<bool> menuOpen{false};

        // Taste, die das Mod-Menü öffnet (Windows-Tastencode, 'K' = 0x4B).
        std::atomic<int> menuKey{'K'};

        // true, solange das Menü auf "Drücke eine Taste …" wartet.
        std::atomic<bool> waitingForKeybind{false};

        // true, solange die Zoom-Taste gehalten wird. Dann gehört das Mausrad dem Zoom.
        std::atomic<bool> zoomActive{false};

        // Wird gesetzt, wenn sich etwas geändert hat, das gespeichert werden soll.
        std::atomic<bool> saveRequested{false};
    };

    ClientState& State();
}
