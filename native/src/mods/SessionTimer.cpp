#include "mods/SessionTimer.h"

namespace bc::mods
{
    void SessionTimer::DrawHud()
    {
        const auto seconds =
            std::chrono::duration_cast<std::chrono::seconds>(std::chrono::steady_clock::now() - m_start).count();
        const long long hours = seconds / 3600;
        const long long minutes = (seconds / 60) % 60;
        if (hours > 0)
            ImGui::Text("%lld:%02lld:%02lld", hours, minutes, seconds % 60);
        else
            ImGui::Text("%02lld:%02lld", minutes, seconds % 60);
    }

    void SessionTimer::OnSettings()
    {
        if (ImGui::Button(ui::Tr("Reset", "Zurücksetzen")))
            m_start = std::chrono::steady_clock::now();
    }
}
