#include "mods/Crosshair.h"

#include "core/State.h"
#include "hooks/InputHook.h"
#include "ui/Widgets.h"

#include <algorithm>

namespace bc::mods
{
    void Crosshair::OnRender()
    {
        const bool menuOpen = State().menuOpen;
        const bool inGame = input::IsGameFocused() && (input::IsMouseCapturedByGame() || m_alwaysShow);
        if (!menuOpen && !inGame)
            return;

        ImDrawList* draw = ImGui::GetForegroundDrawList();
        const ImVec2 display = ImGui::GetIO().DisplaySize;
        const ImVec2 c(static_cast<float>(static_cast<int>(display.x * 0.5f)),
                       static_cast<float>(static_cast<int>(display.y * 0.5f)));
        const ImU32 color = ui::ToImColor(m_color);
        const ImU32 outline = IM_COL32(0, 0, 0, std::min<int>(200, m_color & 0xFF));
        const float t = m_thickness;
        const float half = t * 0.5f;

        // Ein Rechteck mit optionalem schwarzem Rand (besser sichtbar auf hellem Grund).
        auto bar = [&](ImVec2 min, ImVec2 max)
        {
            if (m_outline)
                draw->AddRectFilled(ImVec2(min.x - 1, min.y - 1), ImVec2(max.x + 1, max.y + 1), outline);
            draw->AddRectFilled(min, max, color);
        };

        if (m_shape == Cross || m_shape == CrossWithDot)
        {
            const float g = m_gap;
            const float s = m_size;
            bar(ImVec2(c.x - half, c.y - g - s), ImVec2(c.x + half, c.y - g)); // oben
            bar(ImVec2(c.x - half, c.y + g), ImVec2(c.x + half, c.y + g + s)); // unten
            bar(ImVec2(c.x - g - s, c.y - half), ImVec2(c.x - g, c.y + half)); // links
            bar(ImVec2(c.x + g, c.y - half), ImVec2(c.x + g + s, c.y + half)); // rechts
        }
        if (m_shape == Dot || m_shape == CrossWithDot)
        {
            const float r = m_shape == Dot ? std::max(1.0f, m_size * 0.35f) : std::max(1.0f, t);
            if (m_outline)
                draw->AddCircleFilled(c, r + 1.0f, outline);
            draw->AddCircleFilled(c, r, color);
        }
        if (m_shape == Circle)
        {
            if (m_outline)
                draw->AddCircle(c, m_size, outline, 0, t + 2.0f);
            draw->AddCircle(c, m_size, color, 0, t);
        }
    }

    void Crosshair::OnSettings()
    {
        const char* shapes[] = {ui::Tr("Cross", "Kreuz"), ui::Tr("Dot", "Punkt"), ui::Tr("Circle", "Kreis"),
                                ui::Tr("Cross with dot", "Kreuz mit Punkt")};
        ImGui::SetNextItemWidth(200.0f);
        ImGui::Combo(ui::Tr("Shape", "Form"), &m_shape, shapes, 4);
        ImGui::SliderFloat(ui::Tr("Size", "Größe"), &m_size, 2.0f, 30.0f, "%.0f");
        ImGui::SliderFloat(ui::Tr("Thickness", "Dicke"), &m_thickness, 1.0f, 6.0f, "%.0f");
        if (m_shape == Cross || m_shape == CrossWithDot)
            ImGui::SliderFloat(ui::Tr("Gap", "Lücke"), &m_gap, 0.0f, 15.0f, "%.0f");
        ui::ColorEdit(ui::Tr("Color", "Farbe"), &m_color);
        ui::ToggleRow(ui::Tr("Black outline", "Schwarzer Rand"), &m_outline);
        ui::ToggleRow(ui::Tr("Also show in menus", "Auch in Menüs anzeigen"), &m_alwaysShow);
        ImGui::TextDisabled("%s", ui::Tr("Preview: center of the screen. In game only while you play (no menu open).",
                                         "Vorschau: Mitte des Bildschirms. Im Spiel nur, solange du spielst (kein Menü offen)."));
    }

    void Crosshair::Load(const Config& config)
    {
        Mod::Load(config);
        m_shape = std::clamp(config.GetInt(Key("shape"), Cross), 0, 3);
        m_size = std::clamp(config.GetFloat(Key("size"), 8.0f), 2.0f, 30.0f);
        m_thickness = std::clamp(config.GetFloat(Key("thickness"), 2.0f), 1.0f, 6.0f);
        m_gap = std::clamp(config.GetFloat(Key("gap"), 3.0f), 0.0f, 15.0f);
        m_color = static_cast<unsigned>(config.GetInt(Key("color"), static_cast<int>(0xFFFFFFFF)));
        m_outline = config.GetBool(Key("outline"), true);
        m_alwaysShow = config.GetBool(Key("alwaysShow"), false);
    }

    void Crosshair::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetInt(Key("shape"), m_shape);
        config.SetFloat(Key("size"), m_size);
        config.SetFloat(Key("thickness"), m_thickness);
        config.SetFloat(Key("gap"), m_gap);
        config.SetInt(Key("color"), static_cast<int>(m_color));
        config.SetBool(Key("outline"), m_outline);
        config.SetBool(Key("alwaysShow"), m_alwaysShow);
    }
}
