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

        // Kamera beim Zoomen (siehe mods/Zoom.h): Cinematic-Glättung (0 = aus, sonst wie
        // schnell die Kamera nachzieht, 1/s), Anlauf (0 = sofort, sonst wie schnell sie
        // anläuft, 1/s) und Faktor für die Mausempfindlichkeit (1 = unverändert).
        std::atomic<float> zoomCameraSmoothing{0.0f};
        std::atomic<float> zoomCameraRamp{0.0f};
        std::atomic<float> zoomSensitivity{1.0f};

        // Button "Mods" im Start-/Pause-Menü (siehe mods/MenuButton.h). Der Zeichen-Thread
        // setzt Sichtbarkeit und Position (Fensterkoordinaten), der Fenster-Hook prüft Klicks.
        std::atomic<bool> menuButtonVisible{false};
        std::atomic<int> menuButtonLeft{0};
        std::atomic<int> menuButtonTop{0};
        std::atomic<int> menuButtonRight{0};
        std::atomic<int> menuButtonBottom{0};

        // Wird gesetzt, wenn sich etwas geändert hat, das gespeichert werden soll.
        std::atomic<bool> saveRequested{false};
    };

    ClientState& State();
}
