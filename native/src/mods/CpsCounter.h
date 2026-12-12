#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Klicks pro Sekunde (links | rechts).
    class CpsCounter final : public HudMod
    {
    public:
        CpsCounter() : HudMod("cps", {"CPS counter", "CPS-Anzeige"},
                                    {"Shows your clicks per second (left | right).", "Zeigt deine Klicks pro Sekunde (links | rechts)."},
                                    {10.0f, 40.0f}) {}

        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    protected:
        bool DefaultEnabled() const override { return true; }
        void DrawHud() override;

    private:
        bool m_showRight = true;
    };
}
