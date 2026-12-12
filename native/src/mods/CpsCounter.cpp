#include "mods/CpsCounter.h"

#include "hooks/InputHook.h"

namespace bc::mods
{
    void CpsCounter::DrawHud()
    {
        const int left = input::ClicksPerSecond(input::MouseButton::Left);
        if (m_showRight)
            ImGui::Text("%d | %d CPS", left, input::ClicksPerSecond(input::MouseButton::Right));
        else
            ImGui::Text("%d CPS", left);
    }

    void CpsCounter::OnSettings()
    {
        ImGui::Checkbox(ui::Tr("Show right clicks", "Rechtsklicks anzeigen"), &m_showRight);
    }

    void CpsCounter::Load(const Config& config)
    {
        HudMod::Load(config);
        m_showRight = config.GetBool(Key("showRight"), true);
    }

    void CpsCounter::Save(Config& config) const
    {
        HudMod::Save(config);
        config.SetBool(Key("showRight"), m_showRight);
    }
}
