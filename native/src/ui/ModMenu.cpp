#include "ui/ModMenu.h"

#include "core/State.h"
#include "mods/ModManager.h"
#include "ui/KeyNames.h"
#include "ui/Style.h"

#include <imgui.h>

namespace bc::ui
{
    namespace
    {
        // Ein Schalter im Stil der App (statt eines Häkchens).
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
    }

    void DrawModMenu()
    {
        auto& state = State();
        if (!state.menuOpen)
            return;

        // Bildschirm leicht abdunkeln, damit das Menü besser lesbar ist.
        const ImVec2 display = ImGui::GetIO().DisplaySize;
        ImGui::GetBackgroundDrawList()->AddRectFilled(ImVec2(0, 0), display, IM_COL32(0, 0, 0, 90));

        ImGui::SetNextWindowSize(ImVec2(460, 0), ImGuiCond_Always);
        ImGui::SetNextWindowPos(ImVec2(display.x * 0.5f, display.y * 0.5f), ImGuiCond_Appearing, ImVec2(0.5f, 0.5f));

        bool open = true;
        if (ImGui::Begin("Bedrock Client  ·  Mods", &open, ImGuiWindowFlags_NoCollapse | ImGuiWindowFlags_NoSavedSettings))
        {
            ImGui::TextDisabled("Overlays kannst du jetzt mit der Maus verschieben.");
            ImGui::Spacing();

            for (const auto& mod : mods::Manager().All())
            {
                ImGui::PushID(mod->Id().c_str());
                ImGui::Separator();
                ImGui::Spacing();

                // Name + Beschreibung links, Schalter rechts.
                const float rowRight = ImGui::GetCursorPosX() + ImGui::GetContentRegionAvail().x;
                ImGui::BeginGroup();
                ImGui::TextUnformatted(mod->Name().c_str());
                ImGui::PushStyleColor(ImGuiCol_Text, ImGui::GetStyleColorVec4(ImGuiCol_TextDisabled));
                ImGui::PushTextWrapPos(ImGui::GetContentRegionAvail().x - 60.0f);
                ImGui::TextWrapped("%s", mod->Description().c_str());
                ImGui::PopTextWrapPos();
                ImGui::PopStyleColor();
                ImGui::EndGroup();

                ImGui::SameLine(rowRight - ImGui::GetFrameHeight() * 1.5f);
                if (ToggleSwitch("##enabled", &mod->enabled))
                    state.saveRequested = true;

                if (mod->enabled)
                {
                    ImGui::Indent(12.0f);
                    mod->OnSettings();
                    ImGui::Unindent(12.0f);
                }
                ImGui::Spacing();
                ImGui::PopID();
            }

            ImGui::Separator();
            ImGui::Spacing();

            // Menü-Taste ändern.
            if (state.waitingForKeybind)
            {
                ImGui::TextColored(Accent(), "Drücke eine Taste … (Esc = abbrechen)");
            }
            else
            {
                ImGui::Text("Menü-Taste: %s", KeyName(state.menuKey).c_str());
                ImGui::SameLine();
                if (ImGui::SmallButton("Ändern"))
                    state.waitingForKeybind = true;
            }
            ImGui::TextDisabled("Esc oder Menü-Taste schließt das Menü.");
        }
        ImGui::End();

        if (!open)
        {
            state.menuOpen = false;
            state.saveRequested = true;
        }
    }
}
