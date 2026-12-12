#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Zeigt die aktuelle Uhrzeit des PCs.
    class ClockHud final : public HudMod
    {
    public:
        ClockHud() : HudMod("clock", {"Clock", "Uhrzeit"}, {"Shows the current time.", "Zeigt die aktuelle Uhrzeit."}, {10.0f, 100.0f}) {}

        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    protected:
        void DrawHud() override;

    private:
        bool m_seconds = false;
        bool m_twelveHour = false;
    };
}
