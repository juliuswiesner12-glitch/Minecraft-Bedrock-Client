#include "mods/MenuButton.h"

#include "core/Log.h"
#include "core/State.h"
#include "hooks/InputHook.h"
#include "ui/KeyNames.h"
#include "ui/Style.h"

#include <windows.h>

#include <algorithm>
#include <string>

namespace bc::mods
{
    namespace
    {
        bool CursorVisible()
        {
            CURSORINFO info{};
            info.cbSize = sizeof(info);
            return GetCursorInfo(&info) && (info.flags & CURSOR_SHOWING) && info.hCursor;
        }
    }

    void MenuButton::OnDisabledFrame()
    {
        State().menuButtonVisible = false;
        m_freeSeconds = 0.0f;
    }

    void MenuButton::OnFrameStart(const render::FrameContext&)
    {
        auto& state = State();

        // Maus frei = Minecraft-Menü offen. Erst nach kurzer Zeit zeigen, damit der
        // Button beim Umschalten (z. B. Esc drücken) nicht kurz aufblitzt.
        const bool free = !state.menuOpen && input::IsGameFocused() && !input::IsMouseCapturedByGame() &&
                          CursorVisible();
        m_freeSeconds = free ? m_freeSeconds + ImGui::GetIO().DeltaTime : 0.0f;

        const bool visible = m_freeSeconds > 0.2f;
        if (visible && !m_loggedFirstShow)
        {
            m_loggedFirstShow = true;
            log::Info("Menü-Button: Minecraft-Menü erkannt (Maus frei), Button wird angezeigt.");
        }
        if (!visible)
            state.menuButtonVisible = false;
    }

    void MenuButton::OnRender()
    {
        auto& state = State();
        if (m_freeSeconds <= 0.2f)
            return;

        const std::string label = "Mods  (" + ui::KeyName(state.menuKey) + ")";
        const ImVec2 textSize = ImGui::CalcTextSize(label.c_str());
        const ImVec2 padding(16.0f, 9.0f);
        const ImVec2 size(textSize.x + padding.x * 2.0f + 14.0f, textSize.y + padding.y * 2.0f);
        const ImVec2 display = ImGui::GetIO().DisplaySize;
        const float margin = 14.0f;

        ImVec2 min(margin, margin);
        if (m_corner == TopRight || m_corner == BottomRight)
            min.x = display.x - size.x - margin;
        if (m_corner == BottomLeft || m_corner == BottomRight)
            min.y = display.y - size.y - margin;
        const ImVec2 max(min.x + size.x, min.y + size.y);

        // Für den Klick im Fenster-Hook (anderer Thread) bekanntgeben.
        state.menuButtonLeft = static_cast<int>(min.x);
        state.menuButtonTop = static_cast<int>(min.y);
        state.menuButtonRight = static_cast<int>(max.x);
        state.menuButtonBottom = static_cast<int>(max.y);
        state.menuButtonVisible = true;

        // Maus darüber? ImGui bekommt bei geschlossenem Menü keine Mausdaten,
        // deshalb fragen wir Windows direkt.
        bool hovered = false;
        POINT cursor{};
        if (GetCursorPos(&cursor) && ScreenToClient(input::GameWindow(), &cursor))
            hovered = cursor.x >= min.x && cursor.x < max.x && cursor.y >= min.y && cursor.y < max.y;

        const ImVec4 accent = ui::Accent();
        ImDrawList* draw = ImGui::GetForegroundDrawList();
        draw->AddRectFilled(min, max, hovered ? IM_COL32(0x2A, 0x2F, 0x38, 240) : IM_COL32(0x12, 0x14, 0x18, 225), 8.0f);
        draw->AddRect(min, max, ImGui::GetColorU32(ImVec4(accent.x, accent.y, accent.z, hovered ? 1.0f : 0.7f)), 8.0f,
                      1.5f);
        // Kleiner Punkt in Akzentfarbe als "Logo".
        draw->AddCircleFilled(ImVec2(min.x + padding.x + 4.0f, min.y + size.y * 0.5f), 4.0f,
                              ImGui::GetColorU32(accent));
        draw->AddText(ImVec2(min.x + padding.x + 14.0f, min.y + padding.y), IM_COL32(0xE8, 0xEA, 0xED, 255),
                      label.c_str());
    }

    void MenuButton::OnSettings()
    {
        const char* corners[] = {ui::Tr("Top left", "Oben links"), ui::Tr("Top right", "Oben rechts"),
                                 ui::Tr("Bottom left", "Unten links"), ui::Tr("Bottom right", "Unten rechts")};
        ImGui::SetNextItemWidth(200.0f);
        ImGui::Combo(ui::Tr("Position", "Position"), &m_corner, corners, 4);
        ImGui::TextDisabled("%s", ui::Tr("The button appears as soon as Minecraft releases the mouse: in the start and\n"
                                         "pause menu, but also in the inventory or chat.",
                                         "Der Button erscheint, sobald Minecraft die Maus freigibt: im Start- und\n"
                                         "Pause-Menü, aber auch im Inventar oder Chat."));
    }

    void MenuButton::Load(const Config& config)
    {
        Mod::Load(config);
        m_corner = std::clamp(config.GetInt(Key("corner"), TopLeft), 0, 3);
    }

    void MenuButton::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetInt(Key("corner"), m_corner);
    }
}
