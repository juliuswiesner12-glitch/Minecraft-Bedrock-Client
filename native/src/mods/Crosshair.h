#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Eigenes Fadenkreuz in der Bildschirmmitte (Form, Größe, Farbe wählbar).
    // Wird nur im Spiel gezeigt (wenn Minecraft die Maus festhält) und als Vorschau
    // bei offenem Mod-Menü. Minecrafts eigenes Fadenkreuz bleibt sichtbar; es lässt
    // sich z. B. mit einem Ressourcenpaket ausblenden.
    class Crosshair final : public Mod
    {
    public:
        Crosshair() : Mod("crosshair", {"Crosshair", "Fadenkreuz"},
                                  {"Your own crosshair with the shape, size and color you like.",
                                   "Eigenes Fadenkreuz mit Form, Größe und Farbe nach Wahl."}) {}

        Category GetCategory() const override { return Category::Visual; }

        void OnRender() override;
        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    private:
        enum Shape { Cross = 0, Dot = 1, Circle = 2, CrossWithDot = 3 };

        int m_shape = Cross;
        float m_size = 8.0f;      // Länge eines Arms bzw. Radius
        float m_thickness = 2.0f;
        float m_gap = 3.0f;       // Lücke in der Mitte
        unsigned m_color = 0xFFFFFFFF;
        bool m_outline = true;
        bool m_alwaysShow = false;
    };
}
