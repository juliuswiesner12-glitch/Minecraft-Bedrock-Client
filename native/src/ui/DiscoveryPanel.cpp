#include "ui/DiscoveryPanel.h"

#include "ui/Lang.h"
#include "ui/Style.h"

#include <imgui.h>

#include <string>

namespace bc::ui
{
    void DiscoveryPanel(game::discovery::Target target, const char* sliderName)
    {
        using game::discovery::Status;
        ImGui::PushID(static_cast<int>(target));

        ImGui::Spacing();
        ImGui::Separator();
        ImGui::Spacing();
        ImGui::TextDisabled("%s", Tr("DETECT AUTOMATICALLY", "AUTOMATISCH ERKENNEN"));

        const Status status = game::discovery::GetStatus(target);
        const std::string message = game::discovery::Message(target);

        switch (status)
        {
        case Status::Idle:
        case Status::Failed:
            if (status == Status::Failed)
            {
                ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(1.0f, 0.65f, 0.4f, 1.0f));
                ImGui::TextWrapped("%s", message.c_str());
                ImGui::PopStyleColor();
            }
            ImGui::TextWrapped("%s", Tr("If this mod doesn't match your Minecraft version, the client can find the spot "
                                        "by itself. It takes about half a minute:",
                                        "Passt dieser Mod nicht zu deiner Minecraft-Version, kann der Client die Stelle selbst "
                                        "finden. Das dauert eine halbe Minute:"));
            // Der Text enthält "%s" für den Namen des Reglers, deshalb als Format übergeben.
            ImGui::TextWrapped(Tr("1. Click \"Start detection\".\n"
                                  "2. Wait briefly (2 seconds), then close this menu and open\n"
                                  "   Settings > Video in Minecraft.\n"
                                  "3. Move the \"%s\" slider all the way to the left and all the way to the right once.\n"
                                  "4. Done. A confirmation appears here.",
                                  "1. Auf \"Erkennung starten\" klicken.\n"
                                  "2. Kurz warten (2 Sekunden), dann dieses Menü schließen und in\n"
                                  "   Minecraft Einstellungen > Video öffnen.\n"
                                  "3. Den Regler \"%s\" einmal ganz nach links und ganz nach rechts schieben.\n"
                                  "4. Fertig. Hier steht dann \"Erkannt\"."),
                               sliderName);
            if (ImGui::Button(Tr("Start detection", "Erkennung starten")))
                game::discovery::Start(target);
            break;

        case Status::Listening:
            ImGui::TextColored(Accent(), Tr("Waiting for you to move the \"%s\" slider ...",
                                            "Warte darauf, dass du den Regler \"%s\" bewegst ..."),
                               sliderName);
            ImGui::TextDisabled("%s", Tr("Close the menu, Settings > Video, slider all the way left and right.",
                                         "Menü schließen, Einstellungen > Video, Regler ganz links und ganz rechts."));
            if (ImGui::SmallButton(Tr("Cancel", "Abbrechen")))
                game::discovery::Cancel(target);
            break;

        case Status::Found:
            ImGui::TextColored(Accent(), "%s", message.c_str());
            break;
        }
        ImGui::PopID();
    }
}
