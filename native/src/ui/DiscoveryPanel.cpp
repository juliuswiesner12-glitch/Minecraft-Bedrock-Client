#include "ui/DiscoveryPanel.h"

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
        ImGui::TextDisabled("AUTOMATISCH ERKENNEN");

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
            ImGui::TextWrapped("Passt dieser Mod nicht zu deiner Minecraft-Version, kann der Client die Stelle selbst "
                               "finden. Das dauert eine halbe Minute:");
            ImGui::TextWrapped("1. Auf \"Erkennung starten\" klicken.\n"
                               "2. Kurz warten (2 Sekunden), dann dieses Menü schließen und in\n"
                               "   Minecraft Einstellungen > Video öffnen.\n"
                               "3. Den Regler \"%s\" einmal ganz nach links und ganz nach rechts schieben.\n"
                               "4. Fertig. Hier steht dann \"Erkannt\".",
                               sliderName);
            if (ImGui::Button("Erkennung starten"))
                game::discovery::Start(target);
            break;

        case Status::Listening:
            ImGui::TextColored(Accent(), "Warte darauf, dass du den Regler \"%s\" bewegst ...", sliderName);
            ImGui::TextDisabled("Menü schließen, Einstellungen > Video, Regler ganz links und ganz rechts.");
            if (ImGui::SmallButton("Abbrechen"))
                game::discovery::Cancel(target);
            break;

        case Status::Found:
            ImGui::TextColored(Accent(), "%s", message.c_str());
            break;
        }
        ImGui::PopID();
    }
}
