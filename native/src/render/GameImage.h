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
    // Ist eine Aufhellung gesetzt (SetBrightnessBoost), wird das Bild dabei aufgehellt.
    void DrawGameImage(ImTextureID texture, ImVec2 uvMax);

    // Aufhellung für DrawGameImage: 0 = aus, 1 = sehr hell. Wird jedes Bild auf 0
    // zurückgesetzt; Fullbright setzt sie neu, solange es aktiv ist.
    void SetBrightnessBoost(float boost);
    float BrightnessBoost();
}
