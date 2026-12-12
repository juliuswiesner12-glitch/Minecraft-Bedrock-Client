#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Zeigt die Bilder pro Sekunde. Der einfachste Mod – gute Vorlage für eigene.
    class FpsCounter final : public HudMod
    {
    public:
        FpsCounter() : HudMod("fps", {"FPS counter", "FPS-Anzeige"}, {"Shows the frames per second.", "Zeigt die Bilder pro Sekunde."},
                                    {10.0f, 70.0f}) {}

    protected:
        void DrawHud() override;
    };
}
