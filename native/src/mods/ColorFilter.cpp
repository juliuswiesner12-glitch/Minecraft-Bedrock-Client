#include "mods/ColorFilter.h"

#include "render/GameImage.h"

#include <algorithm>

namespace bc::mods
{
    void ColorFilter::OnFrameStart(const render::FrameContext&)
    {
        auto& effects = render::Effects();
        effects.saturation = m_saturation;
        effects.contrast = m_contrast;
    }

    void ColorFilter::OnSettings()
    {
        ImGui::SliderFloat(ui::Tr("Saturation", "Sättigung"), &m_saturation, 0.0f, 2.0f, "%.2f");
        ImGui::SliderFloat(ui::Tr("Contrast", "Kontrast"), &m_contrast, 0.5f, 1.5f, "%.2f");
        if (ImGui::SmallButton(ui::Tr("Default", "Standard")))
        {
            m_saturation = 1.3f;
            m_contrast = 1.1f;
        }
        ImGui::TextDisabled("%s", ui::Tr("Saturation 0 = black and white, 1 = normal. Also affects the hotbar and chat.",
                                         "Sättigung 0 = schwarzweiß, 1 = normal. Wirkt auch auf Hotbar und Chat."));
    }

    void ColorFilter::Load(const Config& config)
    {
        Mod::Load(config);
        m_saturation = std::clamp(config.GetFloat(Key("saturation"), 1.3f), 0.0f, 2.0f);
        m_contrast = std::clamp(config.GetFloat(Key("contrast"), 1.1f), 0.5f, 1.5f);
    }

    void ColorFilter::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetFloat(Key("saturation"), m_saturation);
        config.SetFloat(Key("contrast"), m_contrast);
    }
}
