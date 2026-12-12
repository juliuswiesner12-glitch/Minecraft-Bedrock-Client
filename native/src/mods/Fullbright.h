#pragma once
#include "mods/Mod.h"
#include "render/GameImage.h"

namespace bc::mods
{
    // Fullbright: Höhlen und Nächte hell sehen, wie bei Onix/Flarial.
    //
    // Zwei Wege:
    //   1. Spiel-Helligkeit: Wir hängen uns in Minecrafts "Options::getGamma"
    //      und geben einen sehr hohen Helligkeitswert zurück. Minecraft rechnet
    //      dann selbst alles hell, die Oberfläche (Hotbar, Chat) bleibt normal.
    //      Braucht eine passende Signatur (siehe game/Signatures.cpp).
    //   2. Bildaufhellung (Ersatzweg): Wir hellen das fertige Spielbild mit einem
    //      kleinen Shader auf (dunkle Stellen stark, helle kaum). Funktioniert mit
    //      jeder Version, hellt aber auch Minecrafts eigene Oberfläche etwas auf.
    class Fullbright final : public Mod
    {
    public:
        Fullbright()
            : Mod("fullbright", "Fullbright", "Alles hell sehen, auch in Höhlen und nachts.")
        {
        }

        Category GetCategory() const override { return Category::Visual; }

        void InstallHooks() override;
        void OnFrameStart(const render::FrameContext& frame) override;
        void OnDisabledFrame() override;
        void OnRender() override;
        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    private:
        enum Mode { Automatic = 0, ImageOnly = 1 };

        bool UsesGameGamma() const;

        float m_strength = 0.8f; // 0.1 – 1.0
        int m_mode = Automatic;

        render::FrameCopy m_copy;
        bool m_hasImage = false;
    };
}
