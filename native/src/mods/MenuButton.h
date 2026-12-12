#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Button "Mods" im Start- und Pause-Menü von Minecraft. Ein Klick öffnet das Mod-Menü.
    //
    // Wie erkennen wir "ein Minecraft-Menü ist offen"? Ohne Minecraft-Interna:
    // Im Spiel hält Minecraft die Maus fest und versteckt den Zeiger. Sobald ein
    // Menü offen ist (Start, Pause, aber auch Inventar oder Chat), gibt es die Maus
    // frei und zeigt den Zeiger. Genau dann zeigen wir den Button in einer Ecke.
    // Vorteil: übersteht Minecraft-Updates. Nachteil: Der Button erscheint auch im
    // Inventar und Chat – deshalb klein und in einer Ecke, die man wählen kann.
    class MenuButton final : public Mod
    {
    public:
        MenuButton()
            : Mod("menubutton", {"Menu button", "Menü-Button"},
                  {"Shows a button in the start and pause menu that opens this menu.",
                   "Zeigt im Start- und Pause-Menü einen Button, der dieses Menü öffnet."})
        {
        }

        Category GetCategory() const override { return Category::Utility; }

        void OnFrameStart(const render::FrameContext& frame) override;
        void OnDisabledFrame() override;
        void OnRender() override;
        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    protected:
        bool DefaultEnabled() const override { return true; }

    private:
        enum Corner { TopLeft = 0, TopRight = 1, BottomLeft = 2, BottomRight = 3 };

        int m_corner = TopLeft;
        float m_freeSeconds = 0.0f; // wie lange die Maus schon frei ist
        bool m_loggedFirstShow = false;
    };
}
