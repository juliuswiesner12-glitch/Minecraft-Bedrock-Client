#include "render/GameImage.h"

#include "core/Log.h"

#include <d3dcompiler.h>
#include <imgui_impl_dx11.h>

#include <algorithm>
#include <cstdint>
#include <cstring>

namespace bc::render
{
    namespace
    {
        float g_boost = 0.0f;

        // Manche Bildformate sind "typlos" und lassen sich so nicht direkt lesen.
        DXGI_FORMAT ReadableFormat(DXGI_FORMAT format)
        {
            switch (format)
            {
            case DXGI_FORMAT_R8G8B8A8_TYPELESS: return DXGI_FORMAT_R8G8B8A8_UNORM;
            case DXGI_FORMAT_B8G8R8A8_TYPELESS: return DXGI_FORMAT_B8G8R8A8_UNORM;
            case DXGI_FORMAT_R10G10B10A2_TYPELESS: return DXGI_FORMAT_R10G10B10A2_UNORM;
            case DXGI_FORMAT_R16G16B16A16_TYPELESS: return DXGI_FORMAT_R16G16B16A16_FLOAT;
            default: return format;
            }
        }

        // -------------------------------------------------------------------
        // Eigener Pixel-Shader für das Spielbild.
        //
        // ImGui zeichnet Bilder mit seinem eigenen Shader. Für das Spielbild
        // tauschen wir ihn kurz gegen unseren aus (über einen "Draw-Callback"):
        //   - Alpha immer 1: Das Spielbild hat oft Alpha 0 und wäre sonst unsichtbar.
        //   - Aufhellung: Gamma-Kurve, hebt dunkle Bereiche stark an, Weiß bleibt Weiß.
        // Die Stärke übergeben wir in der Vertex-Farbe (Rotanteil), so brauchen wir
        // keinen eigenen Konstantenpuffer.
        // -------------------------------------------------------------------
        constexpr const char* kPixelShader = R"(
struct PS_INPUT { float4 pos : SV_POSITION; float4 col : COLOR0; float2 uv : TEXCOORD0; };
sampler sampler0;
Texture2D texture0;
float4 main(PS_INPUT input) : SV_Target
{
    float3 color = saturate(texture0.Sample(sampler0, input.uv).rgb);
    float exponent = 1.0 / (1.0 + input.col.r * 4.0);
    return float4(pow(color, exponent), 1.0);
}
)";

        ID3D11PixelShader* g_shader = nullptr;
        ID3D11BlendState* g_opaqueBlend = nullptr; // Ersatz, falls der Shader nicht kompiliert
        ID3D11Device* g_shaderDevice = nullptr;
        bool g_shaderFailed = false;

        void ReleaseShader()
        {
            if (g_shader) g_shader->Release();
            if (g_opaqueBlend) g_opaqueBlend->Release();
            g_shader = nullptr;
            g_opaqueBlend = nullptr;
            g_shaderDevice = nullptr;
            g_shaderFailed = false;
        }

        void EnsureShader(ID3D11Device* device)
        {
            if (g_shaderDevice == device)
                return;
            ReleaseShader(); // gehört evtl. zu einem alten Gerät
            g_shaderDevice = device;

            ID3DBlob* code = nullptr;
            ID3DBlob* errors = nullptr;
            const HRESULT hr = D3DCompile(kPixelShader, std::strlen(kPixelShader), nullptr, nullptr, nullptr, "main",
                                          "ps_4_0", 0, 0, &code, &errors);
            if (SUCCEEDED(hr) && code)
                device->CreatePixelShader(code->GetBufferPointer(), code->GetBufferSize(), nullptr, &g_shader);
            if (!g_shader)
            {
                g_shaderFailed = true;
                log::Info("Spielbild-Shader konnte nicht erstellt werden (0x{:08X}). Aufhellung nicht verfügbar.",
                          static_cast<unsigned>(hr));
            }
            if (code) code->Release();
            if (errors) errors->Release();

            D3D11_BLEND_DESC desc{};
            desc.RenderTarget[0].BlendEnable = FALSE;
            desc.RenderTarget[0].RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
            device->CreateBlendState(&desc, &g_opaqueBlend);
        }

        void UseGameImageShader(const ImDrawList*, const ImDrawCmd*)
        {
            auto* state = static_cast<ImGui_ImplDX11_RenderState*>(ImGui::GetPlatformIO().Renderer_RenderState);
            if (!state)
                return;
            EnsureShader(state->Device);
            if (g_shader)
            {
                state->DeviceContext->PSSetShader(g_shader, nullptr, 0);
            }
            else if (g_opaqueBlend)
            {
                const float factor[4] = {0, 0, 0, 0};
                state->DeviceContext->OMSetBlendState(g_opaqueBlend, factor, 0xFFFFFFFF);
            }
        }
    }

    // ----------------------------------------------------------------------
    // FrameCopy
    // ----------------------------------------------------------------------
    FrameCopy::~FrameCopy() { Release(); }

    void FrameCopy::Release()
    {
        if (m_view) m_view->Release();
        if (m_texture) m_texture->Release();
        m_view = nullptr;
        m_texture = nullptr;
        m_width = m_height = 0;
    }

    bool FrameCopy::EnsureTexture(const FrameContext& frame)
    {
        if (m_texture && m_width == frame.width && m_height == frame.height && m_format == frame.format &&
            m_device == frame.device)
            return true;

        Release();

        D3D11_TEXTURE2D_DESC desc{};
        desc.Width = frame.width;
        desc.Height = frame.height;
        desc.MipLevels = 1;
        desc.ArraySize = 1;
        desc.Format = frame.format;
        desc.SampleDesc.Count = 1;
        desc.Usage = D3D11_USAGE_DEFAULT;
        desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        if (FAILED(frame.device->CreateTexture2D(&desc, nullptr, &m_texture)))
            return false;

        D3D11_SHADER_RESOURCE_VIEW_DESC viewDesc{};
        viewDesc.Format = ReadableFormat(frame.format);
        viewDesc.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
        viewDesc.Texture2D.MipLevels = 1;
        if (FAILED(frame.device->CreateShaderResourceView(m_texture, &viewDesc, &m_view)))
        {
            Release();
            return false;
        }

        m_width = frame.width;
        m_height = frame.height;
        m_format = frame.format;
        m_device = frame.device;
        return true;
    }

    bool FrameCopy::Capture(const FrameContext& frame, const D3D11_BOX* box)
    {
        if (!frame.backBuffer || !EnsureTexture(frame))
            return false;
        if (box)
            frame.context->CopySubresourceRegion(m_texture, 0, 0, 0, 0, frame.backBuffer, 0, box);
        else
            frame.context->CopyResource(m_texture, frame.backBuffer);
        return true;
    }

    ImTextureID FrameCopy::Texture() const
    {
        return static_cast<ImTextureID>(reinterpret_cast<uintptr_t>(m_view));
    }

    // ----------------------------------------------------------------------
    // Zeichnen
    // ----------------------------------------------------------------------
    void DrawGameImage(ImTextureID texture, ImVec2 uvMax)
    {
        ImDrawList* draw = ImGui::GetBackgroundDrawList();
        const ImVec2 size = ImGui::GetIO().DisplaySize;
        // Ohne eigenen Shader färbt ImGui das Bild mit der Vertex-Farbe ein: dann Weiß.
        const auto red = g_shaderFailed ? 255 : static_cast<int>(std::clamp(g_boost, 0.0f, 1.0f) * 255.0f + 0.5f);

        draw->AddCallback(&UseGameImageShader, nullptr);
        draw->AddImage(ImTextureRef(texture), ImVec2(0, 0), size, ImVec2(0, 0), uvMax, IM_COL32(red, 255, 255, 255));
        draw->AddCallback(ImGui::GetPlatformIO().DrawCallback_ResetRenderState, nullptr);
    }

    void SetBrightnessBoost(float boost) { g_boost = boost; }

    float BrightnessBoost() { return g_shaderFailed ? 0.0f : g_boost; }
}
