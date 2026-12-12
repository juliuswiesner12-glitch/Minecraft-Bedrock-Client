#include "mods/Zoom.h"

#include "core/State.h"
#include "hooks/InputHook.h"
#include "ui/KeyNames.h"

#include <imgui_impl_dx11.h>

#include <algorithm>
#include <cmath>

namespace bc::mods
{
    namespace
    {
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

        // Das Spielbild hat oft einen Alpha-Wert von 0 ("durchsichtig"). ImGui würde
        // es dann unsichtbar zeichnen. Deshalb schalten wir für unser Bild das
        // Überblenden kurz aus und danach wieder ein.
        ID3D11BlendState* g_opaqueBlend = nullptr;

        void SetOpaqueBlend(const ImDrawList*, const ImDrawCmd*)
        {
            auto* state = static_cast<ImGui_ImplDX11_RenderState*>(ImGui::GetPlatformIO().Renderer_RenderState);
            if (!state)
                return;
            if (!g_opaqueBlend)
            {
                D3D11_BLEND_DESC desc{};
                desc.RenderTarget[0].BlendEnable = FALSE;
                desc.RenderTarget[0].RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
                state->Device->CreateBlendState(&desc, &g_opaqueBlend);
            }
            const float factor[4] = {0, 0, 0, 0};
            state->DeviceContext->OMSetBlendState(g_opaqueBlend, factor, 0xFFFFFFFF);
        }
    }

    Zoom::~Zoom() { ReleaseTexture(); }

    void Zoom::ReleaseTexture()
    {
        if (m_view) m_view->Release();
        if (m_texture) m_texture->Release();
        m_view = nullptr;
        m_texture = nullptr;
        m_width = m_height = 0;
    }

    bool Zoom::EnsureTexture(const render::FrameContext& frame)
    {
        if (m_texture && m_width == frame.width && m_height == frame.height && m_format == frame.format &&
            m_device == frame.device)
            return true;

        ReleaseTexture();
        if (g_opaqueBlend)
        {
            g_opaqueBlend->Release(); // gehört evtl. zum alten Gerät
            g_opaqueBlend = nullptr;
        }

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
            ReleaseTexture();
            return false;
        }

        m_width = frame.width;
        m_height = frame.height;
        m_format = frame.format;
        m_device = frame.device;
        return true;
    }

    void Zoom::OnFrameStart(const render::FrameContext& frame)
    {
        auto& state = State();
        const bool holding = !state.menuOpen && input::IsKeyDown(m_key);
        state.zoomActive = holding;

        if (holding)
            m_factor = std::clamp(m_factor + input::ConsumeWheelDelta() * 0.5f, 1.5f, 15.0f);
        else
            input::ConsumeWheelDelta();

        // Weiche Animation hin zur Zielstärke.
        const float target = holding ? m_factor : 1.0f;
        if (m_smooth)
            m_current += (target - m_current) * std::min(1.0f, ImGui::GetIO().DeltaTime * 14.0f);
        else
            m_current = target;

        m_hasImage = false;
        if (m_current < 1.01f || !EnsureTexture(frame))
            return;

        // Ausschnitt in der Bildmitte, 1/Stärke so groß wie das Bild.
        const UINT regionWidth = std::max<UINT>(1, static_cast<UINT>(frame.width / m_current));
        const UINT regionHeight = std::max<UINT>(1, static_cast<UINT>(frame.height / m_current));
        D3D11_BOX box{};
        box.left = (frame.width - regionWidth) / 2;
        box.top = (frame.height - regionHeight) / 2;
        box.right = box.left + regionWidth;
        box.bottom = box.top + regionHeight;
        box.back = 1;

        frame.context->CopySubresourceRegion(m_texture, 0, 0, 0, 0, frame.backBuffer, 0, &box);
        m_uvX = static_cast<float>(regionWidth) / frame.width;
        m_uvY = static_cast<float>(regionHeight) / frame.height;
        m_hasImage = true;
    }

    void Zoom::OnRender()
    {
        if (!m_hasImage)
            return;

        // Hintergrund-Ebene: liegt unter allen anderen Overlays und dem Menü.
        ImDrawList* draw = ImGui::GetBackgroundDrawList();
        const ImVec2 size = ImGui::GetIO().DisplaySize;
        draw->AddCallback(&SetOpaqueBlend, nullptr);
        draw->AddImage(ImTextureRef(static_cast<ImTextureID>(reinterpret_cast<uintptr_t>(m_view))), ImVec2(0, 0),
                       size, ImVec2(0, 0), ImVec2(m_uvX, m_uvY));
        draw->AddCallback(ImGui::GetPlatformIO().DrawCallback_ResetRenderState, nullptr);
    }

    void Zoom::OnSettings()
    {
        ImGui::SliderFloat("Stärke", &m_factor, 1.5f, 15.0f, "%.1fx");
        ImGui::Checkbox("Weich zoomen", &m_smooth);

        ImGui::Text("Taste: %s", ui::KeyName(m_key).c_str());
        ImGui::SameLine();
        if (m_waitingForKey)
        {
            ImGui::TextDisabled("Drücke eine Taste …");
            for (int key = 0x08; key <= 0xFE; ++key)
            {
                if (key == VK_LBUTTON || key == VK_RBUTTON || key == VK_ESCAPE || key == State().menuKey)
                    continue;
                if (GetAsyncKeyState(key) & 0x8000)
                {
                    m_key = key;
                    m_waitingForKey = false;
                    break;
                }
            }
        }
        else if (ImGui::SmallButton("Ändern##zoomkey"))
        {
            m_waitingForKey = true;
        }
    }

    void Zoom::Load(const Config& config)
    {
        Mod::Load(config);
        m_key = config.GetInt(Key("key"), 'C');
        m_factor = std::clamp(config.GetFloat(Key("factor"), 4.0f), 1.5f, 15.0f);
        m_smooth = config.GetBool(Key("smooth"), true);
    }

    void Zoom::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetInt(Key("key"), m_key);
        config.SetFloat(Key("factor"), m_factor);
        config.SetBool(Key("smooth"), m_smooth);
    }
}
