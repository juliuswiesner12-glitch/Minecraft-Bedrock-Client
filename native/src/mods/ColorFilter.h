#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Farbfilter: Sättigung und Kontrast des Spielbilds anpassen ("lebendigere Farben").
    // Rein optisch, über einen Shader auf dem fertigen Bild (render/GameImage).
    // Hinweis: Wirkt auch auf Minecrafts eigene Oberfläche (Hotbar, Chat).
    class ColorFilter final : public Mod
    {
    public:
        ColorFilter() : Mod("colorfilter", {"Color filter", "Farbfilter"},
                                  {"Adjust saturation and contrast of the game image.", "Sättigung und Kontrast des Spielbilds anpassen."}) {}

        Category GetCategory() const override { return Category::Visual; }

        void OnFrameStart(const render::FrameContext& frame) override;
        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    private:
        float m_saturation = 1.3f;
        float m_contrast = 1.1f;
    };
}
