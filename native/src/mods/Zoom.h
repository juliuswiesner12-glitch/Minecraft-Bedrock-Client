#pragma once
#include "mods/Mod.h"

namespace bc::mods
{
    // Zoom (Lupe): Taste gedrückt halten, um die Bildmitte zu vergrößern.
    //
    // Wie es funktioniert: Wir kopieren pro Bild die Mitte des fertigen Spielbilds
    // und zeichnen sie vergrößert über den ganzen Bildschirm.
    //
    // Warum so und nicht über das Sichtfeld (FOV) wie bei Onix/Flarial?
    // Für einen echten FOV-Zoom muss man Funktionen im Inneren von Minecraft finden
    // und umleiten. Deren Adressen ändern sich mit fast jedem Minecraft-Update.
    // Die Lupe dagegen nutzt nur DirectX und funktioniert mit jeder Version.
    // Nachteil: Das Bild wird hochskaliert und ist dadurch etwas weicher.
    class Zoom final : public Mod
    {
    public:
        Zoom() : Mod("zoom", "Zoom", "Taste halten zum Heranzoomen. Mausrad ändert die Stärke.") {}
        ~Zoom() override;

        Category GetCategory() const override { return Category::Visual; }

        void OnFrameStart(const render::FrameContext& frame) override;
        void OnRender() override;
        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    protected:
        bool DefaultEnabled() const override { return true; }

    private:
        bool EnsureTexture(const render::FrameContext& frame);
        void ReleaseTexture();

        int m_key = 'C';
        float m_factor = 4.0f;  // eingestellte Stärke
        float m_current = 1.0f; // aktuelle (animierte) Stärke
        bool m_smooth = true;
        bool m_waitingForKey = false;

        // Kopie der Bildmitte.
        ID3D11Texture2D* m_texture = nullptr;
        ID3D11ShaderResourceView* m_view = nullptr;
        UINT m_width = 0;
        UINT m_height = 0;
        DXGI_FORMAT m_format = DXGI_FORMAT_UNKNOWN;
        ID3D11Device* m_device = nullptr;
        bool m_hasImage = false;
        float m_uvX = 1.0f;
        float m_uvY = 1.0f;
    };
}
