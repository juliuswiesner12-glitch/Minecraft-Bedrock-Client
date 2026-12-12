#include "mods/Keystrokes.h"

#include "hooks/InputHook.h"

#include <format>

namespace bc::mods
{
    namespace
    {
        constexpr float KeySize = 46.0f;
        constexpr float Gap = 4.0f;

        // Zeichnet ein Tastenfeld an der aktuellen Cursor-Position und rückt weiter.
        void KeyBox(const char* label, bool pressed, float width, float height, const char* subLabel = nullptr)
        {
            const ImVec2 min = ImGui::GetCursorScreenPos();
            const ImVec2 max(min.x + width, min.y + height);
            ImDrawList* draw = ImGui::GetWindowDrawList();

            const ImU32 background = pressed ? IM_COL32(255, 255, 255, 200) : IM_COL32(0, 0, 0, 120);
            const ImU32 text = pressed ? IM_COL32(0, 0, 0, 255) : IM_COL32(255, 255, 255, 255);
            draw->AddRectFilled(min, max, background, 6.0f);

            const ImVec2 labelSize = ImGui::CalcTextSize(label);
            float labelY = min.y + (height - labelSize.y) * 0.5f;
            if (subLabel)
                labelY -= labelSize.y * 0.35f;
            draw->AddText(ImVec2(min.x + (width - labelSize.x) * 0.5f, labelY), text, label);

            if (subLabel)
            {
                const ImVec2 subSize = ImGui::CalcTextSize(subLabel);
                draw->AddText(ImVec2(min.x + (width - subSize.x) * 0.5f, labelY + labelSize.y), text, subLabel);
            }

            ImGui::Dummy(ImVec2(width, height));
        }
    }

    void Keystrokes::DrawHud()
    {
        // Größe aus "Aussehen" (HudMod) übernehmen.
        const float keySize = KeySize * Scale();
        const float gap = Gap * Scale();
        ImGui::PushStyleVar(ImGuiStyleVar_ItemSpacing, ImVec2(gap, gap));
        const float fullWidth = keySize * 3 + gap * 2;

        // Obere Reihe: W in der Mitte.
        ImGui::Dummy(ImVec2(keySize, keySize));
        ImGui::SameLine();
        KeyBox("W", input::IsKeyDown('W'), keySize, keySize);

        // Mittlere Reihe: A S D.
        KeyBox("A", input::IsKeyDown('A'), keySize, keySize);
        ImGui::SameLine();
        KeyBox("S", input::IsKeyDown('S'), keySize, keySize);
        ImGui::SameLine();
        KeyBox("D", input::IsKeyDown('D'), keySize, keySize);

        if (m_showMouse)
        {
            const float half = (fullWidth - gap) * 0.5f;
            std::string left = m_showCps ? std::format("{} CPS", input::ClicksPerSecond(input::MouseButton::Left)) : "";
            std::string right = m_showCps ? std::format("{} CPS", input::ClicksPerSecond(input::MouseButton::Right)) : "";
            KeyBox("LMB", input::IsKeyDown(VK_LBUTTON), half, keySize, m_showCps ? left.c_str() : nullptr);
            ImGui::SameLine();
            KeyBox("RMB", input::IsKeyDown(VK_RBUTTON), half, keySize, m_showCps ? right.c_str() : nullptr);
        }

        if (m_showSpace)
            KeyBox("_____", input::IsKeyDown(VK_SPACE), fullWidth, keySize * 0.6f);

        ImGui::PopStyleVar();
    }

    void Keystrokes::OnSettings()
    {
        ImGui::Checkbox(ui::Tr("Show mouse buttons", "Maustasten anzeigen"), &m_showMouse);
        if (m_showMouse)
            ImGui::Checkbox(ui::Tr("CPS on the mouse buttons", "CPS auf den Maustasten"), &m_showCps);
        ImGui::Checkbox(ui::Tr("Show space bar", "Leertaste anzeigen"), &m_showSpace);
    }

    void Keystrokes::Load(const Config& config)
    {
        HudMod::Load(config);
        m_showMouse = config.GetBool(Key("showMouse"), true);
        m_showSpace = config.GetBool(Key("showSpace"), true);
        m_showCps = config.GetBool(Key("showCps"), true);
    }

    void Keystrokes::Save(Config& config) const
    {
        HudMod::Save(config);
        config.SetBool(Key("showMouse"), m_showMouse);
        config.SetBool(Key("showSpace"), m_showSpace);
        config.SetBool(Key("showCps"), m_showCps);
    }
}
