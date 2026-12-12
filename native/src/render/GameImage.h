#pragma once
#include "hooks/RenderHook.h"

#include <imgui.h>

namespace bc::render
{
    // ---------------------------------------------------------------------------
    // Arbeiten mit dem fertigen Spielbild (nur DirectX, keine Minecraft-Interna).
    //
    // Zoom (Lupe) und Fullbright (Ersatzweg) kopieren das Bild, das Minecraft
    // gerade fertig gezeichnet hat, und zeichnen es verändert wieder darüber.
    // Damit beide das nicht doppelt implementieren, steckt es hier.
    // ---------------------------------------------------------------------------

    // Kopie des Spielbilds (oder eines Ausschnitts davon) als Textur.
    class FrameCopy
    {
    public:
        FrameCopy() = default;
        FrameCopy(const FrameCopy&) = delete;
        FrameCopy& operator=(const FrameCopy&) = delete;
        ~FrameCopy();

        // Kopiert das ganze Bild (box == nullptr) oder den Ausschnitt "box".
        // Der Ausschnitt landet oben links in der Textur. false bei einem Fehler.
        bool Capture(const FrameContext& frame, const D3D11_BOX* box = nullptr);

        // Für ImGui. Nur gültig nach erfolgreichem Capture() in diesem Bild.
        ImTextureID Texture() const;

        void Release();

    private:
        bool EnsureTexture(const FrameContext& frame);

        ID3D11Texture2D* m_texture = nullptr;
        ID3D11ShaderResourceView* m_view = nullptr;
        ID3D11Device* m_device = nullptr;
        UINT m_width = 0;
        UINT m_height = 0;
        DXGI_FORMAT m_format = DXGI_FORMAT_UNKNOWN;
    };

    // Zeichnet eine Spielbild-Kopie deckend über den ganzen Bildschirm, unter allen
    // Overlays und dem Menü. uvMax: welcher Teil der Textur (1,1 = alles).
    // Die aktuellen Bildeffekte (siehe unten) werden dabei angewendet.
    void DrawGameImage(ImTextureID texture, ImVec2 uvMax);

    // ----------------------------------------------------------------------
    // Bildeffekte für das ganze Spielbild (Fullbright-Ersatzweg, Farbfilter).
    //
    // Mods setzen nur Werte (jedes Bild neu, sonst gilt "neutral"). Ist am Ende
    // irgendein Effekt aktiv, kopiert PrepareScreenEffects das Spielbild EINMAL und
    // DrawScreenEffects zeichnet es verändert. Alle Spielbild-Zeichnungen (auch die
    // Zoom-Lupe) benutzen dieselben Werte.
    // ----------------------------------------------------------------------
    struct ScreenEffects
    {
        float brightness = 0.0f; // 0 = aus, 1 = sehr hell (dunkle Stellen stark angehoben)
        float saturation = 1.0f; // 0 = schwarzweiß, 1 = normal, 2 = sehr bunt
        float contrast = 1.0f;   // 0.5 – 1.5, 1 = normal

        bool IsNeutral() const;
    };

    // Zugriff für Mods (nur im Zeichen-Thread).
    ScreenEffects& Effects();

    // Vom ModManager: vor den Mods zurücksetzen ...
    void ResetScreenEffects();
    // ... nach OnFrameStart aller Mods: Bild kopieren, falls nötig ...
    void PrepareScreenEffects(const FrameContext& frame);
    // ... und vor OnRender aller Mods: verändertes Bild zeichnen.
    void DrawScreenEffects();
}
