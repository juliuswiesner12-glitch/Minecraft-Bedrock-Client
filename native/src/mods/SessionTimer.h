#pragma once
#include "mods/Mod.h"

#include <chrono>

namespace bc::mods
{
    // Zeigt, wie lange Minecraft schon läuft (seit die Mods geladen wurden).
    // Mit "Zurücksetzen" z. B. als Stoppuhr für eine Runde nutzbar.
    class SessionTimer final : public HudMod
    {
    public:
        SessionTimer() : HudMod("session", {"Play time", "Spielzeit"},
                                      {"Shows how long you have been playing.", "Zeigt, wie lange du schon spielst."},
                                      {10.0f, 130.0f}) {}

        void OnSettings() override;

    protected:
        void DrawHud() override;

    private:
        std::chrono::steady_clock::time_point m_start = std::chrono::steady_clock::now();
    };
}
