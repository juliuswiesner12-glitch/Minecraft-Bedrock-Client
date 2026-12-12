#include "ui/ReplayPage.h"

#include "replay/PacketDiagnostics.h"
#include "ui/Lang.h"
#include "ui/Style.h"

#include <imgui.h>

#include <string>

namespace bc::ui
{
    namespace
    {
        void DrawDiagnostics()
        {
            using replay::diagnostics::Status;
            namespace diag = replay::diagnostics;

            ImGui::TextDisabled("%s", Tr("REPLAY TEST 1: PACKET CHECK", "REPLAY-TEST 1: PAKET-DIAGNOSE"));
            ImGui::TextWrapped("%s", Tr("Before the Replay Mod is built, this test checks whether Minecraft receives the "
                                        "world as network packets, in your own worlds and on servers. It only reads, "
                                        "nothing in the game is changed.",
                                        "Bevor die Replay Mod gebaut wird, prüft dieser Test, ob Minecraft die Welt als "
                                        "Netzwerkpakete empfängt, in eigenen Welten und auf Servern. Er liest nur mit, "
                                        "im Spiel wird nichts verändert."));
            ImGui::Spacing();

            const Status status = diag::GetStatus();
            const diag::Summary summary = diag::GetSummary();

            switch (status)
            {
            case Status::Idle:
            case Status::Stopped:
            case Status::Failed:
                if (status == Status::Failed)
                {
                    ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(1.0f, 0.65f, 0.4f, 1.0f));
                    ImGui::TextWrapped("%s %s", Tr("Not possible:", "Nicht möglich:"), diag::Message().c_str());
                    ImGui::PopStyleColor();
                }
                if (status == Status::Stopped)
                    ImGui::TextColored(Accent(), "%s",
                                       Tr("Finished. Please send the files from the folder below.",
                                          "Fertig. Bitte schicke die Dateien aus dem Ordner unten."));
                if (ImGui::Button(Tr("Start packet check", "Paket-Diagnose starten")))
                    diag::Start();
                break;

            case Status::Preparing:
                ImGui::TextColored(Accent(), "%s",
                                   Tr("Looking for the packet functions in Minecraft (a few seconds) ...",
                                      "Suche die Paket-Funktionen in Minecraft (ein paar Sekunden) ..."));
                break;

            case Status::Running:
                ImGui::TextColored(Accent(), "%s", Tr("Running. Play normally now.", "Läuft. Spiel jetzt ganz normal."));
                if (ImGui::Button(Tr("Stop packet check", "Paket-Diagnose beenden")))
                    diag::Stop();
                break;
            }

            if (status == Status::Running || status == Status::Stopped)
            {
                ImGui::Spacing();
                ImGui::Text("%s %.0f s", Tr("Duration:", "Laufzeit:"), summary.seconds);
                ImGui::Text("%s %llu", Tr("Packets:", "Pakete:"), static_cast<unsigned long long>(summary.packets));
                ImGui::Text("%s %.2f MB", Tr("Packet data:", "Paketdaten:"), summary.bytes / (1024.0 * 1024.0));
                if (summary.failures > 0)
                    ImGui::Text("%s %llu", Tr("Could not convert:", "Nicht umwandelbar:"),
                                static_cast<unsigned long long>(summary.failures));
                ImGui::Text("%s %s", Tr("World start received:", "Welt-Start empfangen:"),
                            summary.startGameSeen ? Tr("yes", "ja")
                                                  : Tr("not yet (join a world or server now)",
                                                       "noch nicht (jetzt eine Welt oder einen Server betreten)"));
            }

            ImGui::Spacing();
            ImGui::TextDisabled("%s", Tr("Results:", "Ergebnis:"));
            ImGui::SameLine();
            ImGui::TextDisabled("%s", diag::ResultFolder().c_str());
        }
    }

    void DrawReplayPage()
    {
        ImGui::PushFont(nullptr, 26.0f);
        ImGui::TextUnformatted("Replays");
        ImGui::PopFont();
        ImGui::PushStyleColor(ImGuiCol_Text, ImGui::GetStyleColorVec4(ImGuiCol_TextDisabled));
        ImGui::TextWrapped("%s", Tr("Record sessions and watch them again with a free camera. Under construction.",
                                    "Sessions aufnehmen und mit freier Kamera noch einmal ansehen. Im Aufbau."));
        ImGui::PopStyleColor();
        ImGui::Spacing();
        ImGui::Separator();
        ImGui::Spacing();
        DrawDiagnostics();
    }
}
