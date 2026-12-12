#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Zeigt, welche Tasten gerade gedrückt sind (W A S D, Leertaste, Maustasten).
    class Keystrokes final : public HudMod
    {
    public:
        Keystrokes()
            : HudMod("keystrokes", {"Keystrokes", "Keystrokes"},
                     {"Shows pressed keys – handy for videos and streams.",
                      "Zeigt gedrückte Tasten – praktisch für Videos und Streams."},
                     {10.0f, 120.0f})
        {
        }

        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    protected:
        bool DefaultEnabled() const override { return true; }
        void DrawHud() override;

    private:
        bool m_showMouse = true;
        bool m_showSpace = true;
        bool m_showCps = true;
    };
}
