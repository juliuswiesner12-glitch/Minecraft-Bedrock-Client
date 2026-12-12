// ===========================================================================
// Mod-Menü (Taste K)
//
// Aufbau:
//   ┌────────────────────────────────────────────────────────────┐
//   │ BEDROCK CLIENT                                  Esc  [X]   │
//   ├──────────────┬─────────────────────────────────────────────┤
//   │ [Suchen...]  │  Zoom                         [Schalter]    │
//   │ ANZEIGE      │  Taste halten zum Heranzoomen ...           │
//   │  Keystrokes ●│  ─────────────────────────────────────────  │
//   │  CPS        ●│  Einstellungen dieser einen Mod             │
//   │ GRAFIK       │                                             │
//   │  Zoom       ●│                                             │
//   │ ...          │                                             │
//   │ Allgemein    │                                             │
//   └──────────────┴─────────────────────────────────────────────┘
// Links die Mods (nach Gruppen), rechts nur die Einstellungen der gewählten.
// Neue Mods erscheinen automatisch in der richtigen Gruppe (Mod::GetCategory).
// ===========================================================================
#include "ui/ModMenu.h"

#include "core/State.h"
#include "game/GameHooks.h"
#include "game/GameVersion.h"
#include "mods/ModManager.h"
#include "ui/KeyNames.h"
#include "ui/Style.h"
#include "ui/Widgets.h"

#include <imgui.h>

#include <algorithm>
#include <cctype>
#include <string>

namespace bc::ui
{
    namespace
    {
        // Welche Seite rechts gezeigt wird: Index in Manager().All() oder "Allgemein".
        constexpr int kGeneralPage = -1;
        int g_selected = 0;
        char g_search[64] = "";

        const char* CategoryTitle(mods::Category category)
        {
            switch (category)
            {
            case mods::Category::Hud: return "ANZEIGE";
            case mods::Category::Visual: return "GRAFIK";
            case mods::Category::Utility: return "KOMFORT";
            }
            return "";
        }

        bool MatchesSearch(const std::string& name)
        {
            if (!g_search[0])
                return true;
            auto lower = [](std::string text)
            {
                std::transform(text.begin(), text.end(), text.begin(),
                               [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
                return text;
            };
            return lower(name).find(lower(g_search)) != std::string::npos;
        }

        // Ein Eintrag in der Seitenleiste: Name links, Punkt rechts (grün = an).
        void SidebarEntry(const char* label, bool selected, const bool* enabled, int page)
        {
            ImGui::PushID(page);
            const ImVec2 start = ImGui::GetCursorScreenPos();
            const float width = ImGui::GetContentRegionAvail().x;
            if (ImGui::Selectable("##entry", selected, 0, ImVec2(width, ImGui::GetFrameHeight())))
                g_selected = page;

            ImDrawList* draw = ImGui::GetWindowDrawList();
            const float textY = start.y + (ImGui::GetFrameHeight() - ImGui::GetFontSize()) * 0.5f;
            draw->AddText(ImVec2(start.x + 10.0f, textY),
                          ImGui::GetColorU32(ImGuiCol_Text, selected ? 1.0f : 0.85f), label);
            if (enabled)
            {
                const ImU32 dot = *enabled ? ImGui::GetColorU32(Accent()) : IM_COL32(0x3A, 0x40, 0x4B, 255);
                draw->AddCircleFilled(ImVec2(start.x + width - 12.0f, start.y + ImGui::GetFrameHeight() * 0.5f), 4.0f,
                                      dot);
            }
            ImGui::PopID();
        }

        void DrawSidebar()
        {
            ImGui::SetNextItemWidth(-1);
            ImGui::InputTextWithHint("##search", "Mods suchen …", g_search, sizeof(g_search));
            ImGui::Spacing();

            const auto& all = mods::Manager().All();
            for (mods::Category category : {mods::Category::Hud, mods::Category::Visual, mods::Category::Utility})
            {
                bool headerShown = false;
                for (int i = 0; i < static_cast<int>(all.size()); ++i)
                {
                    const auto& mod = all[i];
                    if (mod->GetCategory() != category || !MatchesSearch(mod->Name()))
                        continue;
                    if (!headerShown)
                    {
                        ImGui::Spacing();
                        ImGui::TextDisabled("%s", CategoryTitle(category));
                        headerShown = true;
                    }
                    SidebarEntry(mod->Name().c_str(), g_selected == i, &mod->enabled, i);
                }
            }

            ImGui::Spacing();
            ImGui::Separator();
            ImGui::Spacing();
            SidebarEntry("Allgemein", g_selected == kGeneralPage, nullptr, kGeneralPage);
        }

        void DrawModPage(mods::Mod& mod)
        {
            auto& state = State();

            ImGui::PushFont(nullptr, 26.0f);
            ImGui::TextUnformatted(mod.Name().c_str());
            ImGui::PopFont();

            // Hauptschalter rechts neben dem Titel.
            const float switchWidth = ImGui::GetFrameHeight() * 0.8f * 1.8f;
            ImGui::SameLine(ImGui::GetWindowWidth() - switchWidth - ImGui::GetStyle().WindowPadding.x);
            ImGui::SetCursorPosY(ImGui::GetCursorPosY() + 6.0f);
            if (ToggleSwitch("##enabled", &mod.enabled))
                state.saveRequested = true;

            ImGui::PushStyleColor(ImGuiCol_Text, ImGui::GetStyleColorVec4(ImGuiCol_TextDisabled));
            ImGui::TextWrapped("%s", mod.Description().c_str());
            ImGui::PopStyleColor();

            ImGui::Spacing();
            ImGui::Separator();
            ImGui::Spacing();

            // Einstellungen des Mods. Schreibt der Mod nichts, zeigen wir einen Hinweis.
            const float before = ImGui::GetCursorPosY();
            mod.OnSettings();
            if (ImGui::GetCursorPosY() == before)
                ImGui::TextDisabled("Für diesen Mod gibt es keine weiteren Einstellungen.");

            if (auto* hud = dynamic_cast<mods::HudMod*>(&mod))
            {
                ImGui::Spacing();
                ImGui::Separator();
                ImGui::Spacing();
                ImGui::TextDisabled("AUSSEHEN");
                hud->DrawStyleSettings();
                ImGui::Spacing();
                ImGui::TextDisabled("Tipp: Solange das Menü offen ist, kannst du die Anzeige mit der Maus verschieben.");
            }
        }

        void DrawGeneralPage()
        {
            auto& state = State();

            ImGui::PushFont(nullptr, 26.0f);
            ImGui::TextUnformatted("Allgemein");
            ImGui::PopFont();
            ImGui::Spacing();

            // Menü-Taste ändern (wird im Fenster-Hook abgefangen, siehe InputHook.cpp).
            ImGui::AlignTextToFramePadding();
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

            ImGui::Spacing();
            ImGui::Separator();
            ImGui::Spacing();

            // Hooks in Minecraft-Interna: Hauptschalter + Status.
            auto& manager = mods::Manager();
            if (ToggleRow("Spiel-Hooks verwenden (Fullbright, FOV-Zoom)", &manager.gameHooksEnabled))
                state.saveRequested = true;
            ImGui::TextDisabled("Wirkt ab dem nächsten Start von Minecraft.");

            ImGui::Spacing();
            const std::string& version = game::MinecraftVersion();
            ImGui::Text("Minecraft-Version: %s", version.empty() ? "unbekannt" : version.c_str());

            if (const std::string reason = game::SkipReason(); !reason.empty())
            {
                ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(1.0f, 0.75f, 0.3f, 1.0f));
                ImGui::TextWrapped("%s", reason.c_str());
                ImGui::PopStyleColor();
            }

            if (ImGui::BeginTable("##hooks", 2, ImGuiTableFlags_RowBg | ImGuiTableFlags_BordersInnerV))
            {
                ImGui::TableSetupColumn("Funktion", ImGuiTableColumnFlags_WidthStretch);
                ImGui::TableSetupColumn("Status", ImGuiTableColumnFlags_WidthFixed, 160.0f);
                ImGui::TableHeadersRow();
                for (const auto& hook : game::Snapshot())
                {
                    ImGui::TableNextRow();
                    ImGui::TableNextColumn();
                    ImGui::Text("%s", hook.feature.c_str());
                    if (ImGui::IsItemHovered())
                        ImGui::SetTooltip("%s\n%s", hook.name.c_str(), hook.detail.c_str());
                    ImGui::TableNextColumn();
                    const bool ok = hook.state == game::HookState::Active;
                    ImGui::TextColored(ok ? Accent() : ImVec4(1.0f, 0.6f, 0.4f, 1.0f), "%s",
                                       game::StateText(hook.state));
                }
                ImGui::EndTable();
            }
            ImGui::TextDisabled("Details stehen in %%AppData%%\\BedrockClient\\mods.log.");
        }
    }

    void DrawModMenu()
    {
        auto& state = State();
        if (!state.menuOpen)
            return;

        const auto& all = mods::Manager().All();
        if (g_selected != kGeneralPage && (g_selected < 0 || g_selected >= static_cast<int>(all.size())))
            g_selected = all.empty() ? kGeneralPage : 0;

        // Bildschirm leicht abdunkeln, damit das Menü besser lesbar ist.
        const ImVec2 display = ImGui::GetIO().DisplaySize;
        ImGui::GetBackgroundDrawList()->AddRectFilled(ImVec2(0, 0), display, IM_COL32(0, 0, 0, 90));

        const ImVec2 size(std::min(820.0f, display.x - 40.0f), std::min(520.0f, display.y - 40.0f));
        ImGui::SetNextWindowSize(size, ImGuiCond_Appearing);
        ImGui::SetNextWindowSizeConstraints(ImVec2(560, 340), ImVec2(display.x, display.y));
        ImGui::SetNextWindowPos(ImVec2(display.x * 0.5f, display.y * 0.5f), ImGuiCond_Appearing, ImVec2(0.5f, 0.5f));

        bool open = true;
        const ImGuiWindowFlags flags = ImGuiWindowFlags_NoCollapse | ImGuiWindowFlags_NoSavedSettings |
                                       ImGuiWindowFlags_NoScrollbar | ImGuiWindowFlags_NoTitleBar;
        if (ImGui::Begin("##bedrockclient_menu", &open, flags))
        {
            // Kopfzeile: Name links, Hinweis + Schließen rechts. Fenster lässt sich hier verschieben.
            ImGui::PushFont(nullptr, 20.0f);
            ImGui::TextColored(Accent(), "BEDROCK CLIENT");
            ImGui::PopFont();
            ImGui::SameLine();
            ImGui::TextDisabled("Mods");

            const char* hint = "Esc oder Menü-Taste schließt";
            const float closeWidth = ImGui::GetFrameHeight();
            const float hintWidth = ImGui::CalcTextSize(hint).x;
            ImGui::SameLine(ImGui::GetWindowWidth() - hintWidth - closeWidth - ImGui::GetStyle().WindowPadding.x - 12.0f);
            ImGui::TextDisabled("%s", hint);
            ImGui::SameLine();
            if (ImGui::Button("X", ImVec2(closeWidth, 0)))
                open = false;

            ImGui::Spacing();

            // Seitenleiste.
            ImGui::BeginChild("##sidebar", ImVec2(220.0f, 0), ImGuiChildFlags_Borders);
            DrawSidebar();
            ImGui::EndChild();

            ImGui::SameLine();

            // Inhalt.
            ImGui::PushStyleColor(ImGuiCol_ChildBg, ImVec4(0, 0, 0, 0));
            ImGui::BeginChild("##content", ImVec2(0, 0), ImGuiChildFlags_AlwaysUseWindowPadding);
            if (g_selected == kGeneralPage)
                DrawGeneralPage();
            else
                DrawModPage(*all[g_selected]);
            ImGui::EndChild();
            ImGui::PopStyleColor();
        }
        ImGui::End();

        if (!open)
        {
            state.menuOpen = false;
            state.saveRequested = true;
        }
    }
}
