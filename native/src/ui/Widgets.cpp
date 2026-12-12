#include "ui/Widgets.h"

#include "core/State.h"
#include "ui/KeyNames.h"
#include "ui/Lang.h"
#include "ui/Style.h"

#include <windows.h>

namespace bc::ui
{
    bool ToggleSwitch(const char* id, bool* value)
    {
        const float height = ImGui::GetFrameHeight() * 0.8f;
        const float width = height * 1.8f;
        const ImVec2 pos = ImGui::GetCursorScreenPos();

        const bool clicked = ImGui::InvisibleButton(id, ImVec2(width, height));
        if (clicked)
            *value = !*value;

        ImDrawList* draw = ImGui::GetWindowDrawList();
        const ImU32 track = *value ? ImGui::GetColorU32(Accent()) : IM_COL32(0x3A, 0x40, 0x4B, 255);
        draw->AddRectFilled(pos, ImVec2(pos.x + width, pos.y + height), track, height * 0.5f);

        const float radius = height * 0.5f - 3.0f;
        const float knobX = *value ? pos.x + width - radius - 3.0f : pos.x + radius + 3.0f;
        draw->AddCircleFilled(ImVec2(knobX, pos.y + height * 0.5f), radius, IM_COL32(255, 255, 255, 255));
        return clicked;
    }

    bool ToggleRow(const char* label, bool* value)
    {
        ImGui::PushID(label);
        const float switchWidth = ImGui::GetFrameHeight() * 0.8f * 1.8f;
        const float right = ImGui::GetCursorPosX() + ImGui::GetContentRegionAvail().x;
        ImGui::TextUnformatted(label);
        ImGui::SameLine(right - switchWidth);
        const bool changed = ToggleSwitch("##toggle", value);
        ImGui::PopID();
        return changed;
    }

    bool KeybindButton(const char* id, int* key)
    {
        // Es kann immer nur ein Feld gleichzeitig auf eine Taste warten.
        static const void* waitingFor = nullptr;

        ImGui::PushID(id);
        ImGui::AlignTextToFramePadding();
        ImGui::Text("%s %s", Tr("Key:", "Taste:"), KeyName(*key).c_str());
        ImGui::SameLine();

        bool changed = false;
        if (waitingFor == key)
        {
            ImGui::TextColored(Accent(), "%s", Tr("Press a key … (Esc = cancel)", "Drücke eine Taste … (Esc = abbrechen)"));
            if (GetAsyncKeyState(VK_ESCAPE) & 0x8000)
            {
                waitingFor = nullptr;
            }
            else
            {
                for (int vk = 0x08; vk <= 0xFE; ++vk)
                {
                    if (vk == VK_LBUTTON || vk == VK_RBUTTON || vk == VK_ESCAPE || vk == State().menuKey)
                        continue;
                    if (GetAsyncKeyState(vk) & 0x8000)
                    {
                        *key = vk;
                        waitingFor = nullptr;
                        changed = true;
                        break;
                    }
                }
            }
        }
        else if (ImGui::SmallButton(Tr("Change", "Ändern")))
        {
            waitingFor = key;
        }
        ImGui::PopID();
        return changed;
    }

    ImU32 ToImColor(unsigned rgba)
    {
        return IM_COL32((rgba >> 24) & 0xFF, (rgba >> 16) & 0xFF, (rgba >> 8) & 0xFF, rgba & 0xFF);
    }

    bool ColorEdit(const char* label, unsigned* rgba)
    {
        float color[4] = {((*rgba >> 24) & 0xFF) / 255.0f, ((*rgba >> 16) & 0xFF) / 255.0f,
                          ((*rgba >> 8) & 0xFF) / 255.0f, (*rgba & 0xFF) / 255.0f};
        if (!ImGui::ColorEdit4(label, color, ImGuiColorEditFlags_NoInputs | ImGuiColorEditFlags_AlphaBar))
            return false;
        auto byte = [](float v) { return static_cast<unsigned>(v * 255.0f + 0.5f) & 0xFF; };
        *rgba = (byte(color[0]) << 24) | (byte(color[1]) << 16) | (byte(color[2]) << 8) | byte(color[3]);
        return true;
    }
}
