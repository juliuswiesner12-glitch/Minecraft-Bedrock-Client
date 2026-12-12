#include "ui/ReplayPage.h"

#include "replay/PacketDiagnostics.h"
#include "replay/ReplayPlayer.h"
#include "ui/Lang.h"
#include "ui/Style.h"

#include <imgui.h>

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <string>
#include <vector>

namespace bc::ui
{
    namespace
    {
        namespace player = replay::player;

        // Stufen für "Langsamer"/"Schneller" (wie im Kairo Client).
        constexpr double kSpeeds[] = {0.25, 0.5, 1.0, 2.0, 4.0, 8.0};

        std::string Clock(double seconds)
        {
            const int total = seconds < 0 ? 0 : static_cast<int>(seconds);
            char text[32];
            std::snprintf(text, sizeof(text), "%d:%02d", total / 60, total % 60);
            return text;
        }

        // Liste der Aufnahmen; wird alle paar Sekunden neu eingelesen, solange die Seite offen ist.
        const std::vector<player::Recording>& Recordings(bool forceRefresh)
        {
            static std::vector<player::Recording> list;
            static auto lastScan = std::chrono::steady_clock::time_point{};
            const auto now = std::chrono::steady_clock::now();
            if (forceRefresh || now - lastScan > std::chrono::seconds(5))
            {
                list = player::ListRecordings();
                lastScan = now;
            }
            return list;
        }

        void DrawRecordingList()
        {
            if (player::GetStatus().state == player::State::Playing)
                ImGui::TextWrapped("%s", Tr("Click Play: Minecraft switches to that recording by itself.",
                                            "Klick auf Abspielen: Minecraft wechselt von selbst zu dieser Aufnahme."));
            else
                ImGui::TextWrapped("%s", Tr("Click Play, then in Minecraft: Play > Servers > Kairo Replay.",
                                            "Klick auf Abspielen, dann in Minecraft: Spielen > Server > Kairo Replay."));
            ImGui::Spacing();
            const bool refresh = ImGui::SmallButton(Tr("Refresh", "Aktualisieren"));
            const auto& list = Recordings(refresh);
            if (list.empty())
            {
                ImGui::TextDisabled("%s", Tr("No recordings yet. Record one with the packet check below.",
                                             "Noch keine Aufnahmen. Nimm unten mit der Paket-Diagnose eine auf."));
                return;
            }

            constexpr ImGuiTableFlags flags = ImGuiTableFlags_RowBg | ImGuiTableFlags_BordersInnerH |
                                              ImGuiTableFlags_ScrollY | ImGuiTableFlags_SizingStretchProp;
            const float height = ImGui::GetTextLineHeightWithSpacing() * static_cast<float>(std::min<size_t>(list.size(), 6) + 1) + 8.0f;
            if (!ImGui::BeginTable("##recordings", 4, flags, ImVec2(0.0f, height)))
                return;
            ImGui::TableSetupScrollFreeze(0, 1);
            ImGui::TableSetupColumn(Tr("Name", "Name"), ImGuiTableColumnFlags_WidthStretch, 3.0f);
            ImGui::TableSetupColumn(Tr("Date", "Datum"), ImGuiTableColumnFlags_WidthStretch, 2.0f);
            ImGui::TableSetupColumn(Tr("Size", "Größe"), ImGuiTableColumnFlags_WidthStretch, 1.0f);
            ImGui::TableSetupColumn("", ImGuiTableColumnFlags_WidthFixed);
            ImGui::TableHeadersRow();
            for (size_t i = 0; i < list.size(); ++i)
            {
                const auto& recording = list[i];
                ImGui::PushID(static_cast<int>(i));
                ImGui::TableNextRow();
                ImGui::TableNextColumn();
                ImGui::TextUnformatted(recording.name.c_str());
                ImGui::TableNextColumn();
                ImGui::TextUnformatted(recording.date.c_str());
                ImGui::TableNextColumn();
                ImGui::Text("%.1f MB", static_cast<double>(recording.bytes) / (1024.0 * 1024.0));
                ImGui::TableNextColumn();
                if (ImGui::SmallButton(Tr("Play", "Abspielen")))
                    player::Play(recording);
                ImGui::PopID();
            }
            ImGui::EndTable();
        }

        void DrawControls(const player::Status& status)
        {
            // Stelle: Schieberegler. Gesprungen wird erst beim Loslassen.
            static float dragValue = 0.0f;
            if (!ImGui::IsPopupOpen("", ImGuiPopupFlags_AnyPopupId) && !ImGui::IsAnyItemActive())
                dragValue = static_cast<float>(status.pendingSeek >= 0 ? status.pendingSeek : status.position);
            ImGui::SetNextItemWidth(-90.0f);
            ImGui::SliderFloat("##position", &dragValue, 0.0f, static_cast<float>(std::max(1.0, status.duration)), "");
            if (ImGui::IsItemDeactivatedAfterEdit())
                player::Seek(dragValue);
            if (ImGui::IsItemHovered())
                ImGui::SetTooltip("%s", Tr("Jumping back briefly reconnects Minecraft.",
                                           "Zurückspringen verbindet Minecraft kurz neu."));
            ImGui::SameLine();
            ImGui::Text("%s / %s", Clock(dragValue).c_str(), Clock(status.duration).c_str());

            if (ImGui::Button("<< 10 s"))
                player::SeekBy(-10.0);
            ImGui::SameLine();
            if (ImGui::Button(status.paused ? Tr("Resume", "Weiter") : Tr("Pause", "Pause"), ImVec2(90.0f, 0.0f)))
                player::SetPaused(!status.paused);
            ImGui::SameLine();
            if (ImGui::Button("10 s >>"))
                player::SeekBy(10.0);

            ImGui::SameLine(0.0f, 24.0f);
            if (ImGui::Button("-"))
            {
                double next = kSpeeds[0];
                for (double step : kSpeeds)
                    if (step < status.speed - 0.001)
                        next = step;
                player::SetSpeed(next);
            }
            ImGui::SameLine();
            ImGui::Text("%.2gx", status.speed);
            ImGui::SameLine();
            if (ImGui::Button("+"))
            {
                double next = kSpeeds[std::size(kSpeeds) - 1];
                for (auto it = std::rbegin(kSpeeds); it != std::rend(kSpeeds); ++it)
                    if (*it > status.speed + 0.001)
                        next = *it;
                player::SetSpeed(next);
            }
        }

        // Seit wann Minecraft sich verbinden soll (für den Hinweis "Passiert nichts?").
        std::chrono::steady_clock::time_point g_connectingSince;
        bool g_wasConnecting = false;

        void DrawPlayer()
        {
            ImGui::TextDisabled("%s", Tr("WATCH REPLAYS", "REPLAYS ANSCHAUEN"));
            const player::Status status = player::GetStatus();
            if (status.state != player::State::Connecting)
                g_wasConnecting = false;
            switch (status.state)
            {
            case player::State::Idle:
                DrawRecordingList();
                return;

            case player::State::Starting:
                ImGui::TextColored(Accent(), "%s", Tr("Preparing replay ...", "Replay wird vorbereitet ..."));
                break;

            case player::State::Connecting:
            {
                if (!g_wasConnecting)
                    g_connectingSince = std::chrono::steady_clock::now();
                g_wasConnecting = true;

                ImGui::TextColored(Accent(), "%s", Tr("Replay is ready. Join it in Minecraft:", "Replay ist bereit. Tritt ihm in Minecraft bei:"));
                ImGui::TextWrapped("%s", Tr("Play > Servers > click \"Kairo Replay\" (127.0.0.1, port below).",
                                            "Spielen > Server > \"Kairo Replay\" anklicken (127.0.0.1, Port unten)."));
                ImGui::TextWrapped("%s", Tr("Not in the list yet? Add server once: name Kairo Replay, address 127.0.0.1, port:",
                                            "Noch nicht in der Liste? Einmal Server hinzufügen: Name Kairo Replay, Adresse 127.0.0.1, Port:"));
                ImGui::Text("127.0.0.1 : %d", status.port);
                ImGui::TextDisabled("%s", Tr("Once you are in, you can switch replays here without leaving.",
                                             "Bist du drin, kannst du hier Replays wechseln, ohne es zu verlassen."));
                ImGui::TextWrapped("%s", Tr("If Minecraft asks whether you trust the server, confirm it (it is your own PC).",
                                            "Fragt Minecraft, ob du dem Server vertraust: bestätigen (es ist dein eigener PC)."));
                break;
            }

            case player::State::Playing:
                ImGui::Text("%s", status.name.c_str());
                if (status.pendingSeek >= 0)
                    ImGui::TextColored(Accent(), "%s %s ...", Tr("Jumping to", "Springe zu"), Clock(status.pendingSeek).c_str());
                else if (status.finished)
                    ImGui::TextColored(Accent(), "%s", Tr("Replay finished. You can keep looking around.",
                                                          "Replay zu Ende. Du kannst dich weiter umsehen."));
                DrawControls(status);
                ImGui::Spacing();
                if (ImGui::CollapsingHeader(Tr("Other recording", "Andere Aufnahme")))
                    DrawRecordingList();
                break;

            case player::State::Failed:
                ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(1.0f, 0.65f, 0.4f, 1.0f));
                ImGui::TextWrapped("%s %s", Tr("Replay not possible:", "Replay nicht möglich:"), status.message.c_str());
                ImGui::PopStyleColor();
                if (ImGui::Button("OK"))
                    player::Leave();
                return;
            }

            ImGui::Spacing();
            if (ImGui::Button(Tr("Leave replay", "Replay verlassen")))
                player::Leave();
        }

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
        DrawPlayer();
        ImGui::Spacing();
        ImGui::Separator();
        ImGui::Spacing();
        DrawDiagnostics();
    }
}
