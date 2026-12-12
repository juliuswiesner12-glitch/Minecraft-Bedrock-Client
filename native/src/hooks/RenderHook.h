#pragma once
#include <d3d11.h>

namespace bc::render
{
    // Was ein Mod pro Bild über die Grafik wissen darf.
    // Egal ob Minecraft mit DirectX 11 oder 12 läuft: Wir arbeiten immer mit
    // DirectX 11 (bei DirectX 12 über die Brücke "D3D11On12", siehe RenderHook.cpp).
    struct FrameContext
    {
        ID3D11Device* device = nullptr;
        ID3D11DeviceContext* context = nullptr;
        ID3D11Resource* backBuffer = nullptr; // das fertige Spielbild dieses Frames
        UINT width = 0;
        UINT height = 0;
        DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;
    };

    // Findet die DirectX-Funktion "Bild anzeigen" (Present) und leitet sie auf uns um.
    bool Install();
}
