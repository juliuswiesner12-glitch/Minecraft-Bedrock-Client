#pragma once
#include "mods/Mod.h"
#include "render/GameImage.h"

namespace bc::mods
{
    // Zoom: Taste gedrückt halten, um heranzuzoomen. Mausrad ändert die Stärke.
    //
    // Zwei Wege:
    //   1. Echter Zoom (Sichtfeld/FOV), wie bei Onix/Flarial: Wir hängen uns in
    //      Minecrafts Funktion "LevelRendererPlayer::getFov" und verkleinern das
    //      Sichtfeld. Gestochen scharf. Braucht eine Signatur, die zur
    //      Minecraft-Version passt (siehe game/Signatures.cpp).
    //   2. Lupe (Ersatzweg): Wir kopieren die Bildmitte und zeichnen sie vergrößert.
    //      Funktioniert mit jeder Version, ist aber etwas unschärfer.
    // "Automatisch" nimmt Weg 1, wenn der Hook aktiv ist, sonst Weg 2.
    class Zoom final : public Mod
    {
    public:
        Zoom() : Mod("zoom", "Zoom", "Taste halten zum Heranzoomen. Mausrad ändert die Stärke.") {}

        Category GetCategory() const override { return Category::Visual; }

        void InstallHooks() override;
        void OnFrameStart(const render::FrameContext& frame) override;
        void OnDisabledFrame() override;
        void OnRender() override;
        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    protected:
        bool DefaultEnabled() const override { return true; }

    private:
        enum Mode { Automatic = 0, MagnifierOnly = 1 };

        bool UsesFov() const;

        int m_key = 'C';
        float m_factor = 4.0f;  // eingestellte Stärke
        float m_current = 1.0f; // aktuelle (animierte) Stärke
        bool m_smooth = true;
        int m_mode = Automatic;

        // Nur für die Lupe.
        render::FrameCopy m_copy;
        bool m_hasImage = false;
        float m_uvX = 1.0f;
        float m_uvY = 1.0f;
    };
}
