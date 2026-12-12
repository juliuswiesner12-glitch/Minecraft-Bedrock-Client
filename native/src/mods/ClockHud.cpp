#include "mods/ClockHud.h"

#include <windows.h>

namespace bc::mods
{
    void ClockHud::DrawHud()
    {
        SYSTEMTIME time{};
        GetLocalTime(&time);

        int hour = time.wHour;
        const char* suffix = "";
        if (m_twelveHour)
        {
            suffix = hour < 12 ? " AM" : " PM";
            hour = hour % 12 == 0 ? 12 : hour % 12;
        }

        if (m_seconds)
            ImGui::Text("%02d:%02d:%02d%s", hour, time.wMinute, time.wSecond, suffix);
        else
            ImGui::Text("%02d:%02d%s", hour, time.wMinute, suffix);
    }

    void ClockHud::OnSettings()
    {
        ImGui::Checkbox(ui::Tr("Show seconds", "Sekunden anzeigen"), &m_seconds);
        ImGui::Checkbox(ui::Tr("12-hour format (AM/PM)", "12-Stunden-Format (AM/PM)"), &m_twelveHour);
    }

    void ClockHud::Load(const Config& config)
    {
        HudMod::Load(config);
        m_seconds = config.GetBool(Key("seconds"), false);
        m_twelveHour = config.GetBool(Key("twelveHour"), false);
    }

    void ClockHud::Save(Config& config) const
    {
        HudMod::Save(config);
        config.SetBool(Key("seconds"), m_seconds);
        config.SetBool(Key("twelveHour"), m_twelveHour);
    }
}
