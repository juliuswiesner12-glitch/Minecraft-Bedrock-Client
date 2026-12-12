#include "mods/Fullbright.h"

#include "game/GameHooks.h"
#include "game/OptionDiscovery.h"
#include "ui/DiscoveryPanel.h"
#include "ui/Style.h"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <format>

namespace bc::mods
{
    namespace
    {
        constexpr const char* kGammaSignature = "Options::getGamma";

        // ------------------------------------------------------------------
        // Hook auf Options::getGamma
        //
        // Minecraft fragt regelmäßig "wie hell soll es sein?" (Regler in den
        // Einstellungen, 0.0 – 1.0). Solange Fullbright an ist, antworten wir
        // mit einem viel höheren Wert. Nur atomics: läuft in Minecrafts Threads.
        // ------------------------------------------------------------------
        using GetGammaFn = float (*)(void*);
        GetGammaFn g_originalGetGamma = nullptr;

        std::atomic<bool> g_gammaUsable{false}; // Hook gesetzt und bisher plausibel
        std::atomic<bool> g_override{false};    // jetzt überschreiben?
        std::atomic<float> g_gamma{1.0f};
        std::atomic<int> g_badValues{0};

        float GetGammaDetour(void* options)
        {
            const float gamma = g_originalGetGamma(options);
            if (!g_gammaUsable.load(std::memory_order_relaxed))
                return gamma;

            // Der Regler in Minecraft geht von 0 bis 1. Kommt etwas ganz anderes,
            // ist es nicht die Helligkeit: Finger weg, ab jetzt nur noch durchreichen.
            if (!(gamma >= 0.0f && gamma <= 5.0f))
            {
                if (g_badValues.fetch_add(1) + 1 >= 5)
                {
                    g_gammaUsable = false;
                    game::Disable(kGammaSignature,
                                  std::format("unplausible Helligkeit ({}). Fullbright nutzt jetzt die Bildaufhellung.", gamma));
                }
                return gamma;
            }
            g_badValues = 0;
            game::ReportHealthy();

            return g_override.load(std::memory_order_relaxed) ? g_gamma.load(std::memory_order_relaxed) : gamma;
        }

        // Für einen per Erkennung gefundenen Getter (siehe game/OptionDiscovery.h).
        float GammaTransform(float original)
        {
            return g_override.load(std::memory_order_relaxed) ? g_gamma.load(std::memory_order_relaxed) : original;
        }
    }

    void Fullbright::InstallHooks()
    {
        game::discovery::SetTransform(game::discovery::Target::Gamma, &GammaTransform);
        if (game::CreateHook(kGammaSignature, ui::Tr("Fullbright (game brightness)", "Fullbright (Spiel-Helligkeit)"),
                             reinterpret_cast<void*>(&GetGammaDetour),
                             reinterpret_cast<void**>(&g_originalGetGamma)))
            g_gammaUsable = true;
    }

    bool Fullbright::UsesGameGamma() const
    {
        return m_mode == Automatic &&
               (g_gammaUsable.load() || game::discovery::IsActive(game::discovery::Target::Gamma));
    }

    void Fullbright::OnDisabledFrame()
    {
        g_override = false;
    }

    void Fullbright::OnFrameStart(const render::FrameContext&)
    {
        if (UsesGameGamma())
        {
            // 1.0 = normaler Höchstwert im Spiel. Bis 25 wie bei anderen Clients.
            g_gamma = 1.0f + m_strength * 24.0f;
            g_override = true;
            return;
        }

        // Ersatzweg: Das Spielbild wird zentral aufgehellt (render/GameImage).
        g_override = false;
        render::Effects().brightness = m_strength;
    }

    void Fullbright::OnSettings()
    {
        // Anzeige in Prozent, gespeichert als 0.1 – 1.0.
        int percent = static_cast<int>(m_strength * 100.0f + 0.5f);
        if (ImGui::SliderInt(ui::Tr("Strength", "Stärke"), &percent, 10, 100, "%d %%"))
            m_strength = percent / 100.0f;

        ImGui::Spacing();
        const char* modes[] = {ui::Tr("Automatic (game brightness if possible)", "Automatisch (Spiel-Helligkeit, wenn möglich)"),
                               ui::Tr("Always brighten image", "Immer Bildaufhellung")};
        ImGui::SetNextItemWidth(320.0f);
        ImGui::Combo(ui::Tr("Mode", "Art"), &m_mode, modes, 2);

        if (UsesGameGamma())
        {
            ImGui::TextColored(ui::Accent(), "%s", ui::Tr("Active: game brightness (like Onix/Flarial).", "Aktiv: Spiel-Helligkeit (wie Onix/Flarial)."));
            if (game::discovery::IsActive(game::discovery::Target::Gamma))
                ImGui::TextDisabled("%s", game::discovery::Message(game::discovery::Target::Gamma).c_str());
        }
        else if (m_mode == Automatic)
        {
            ImGui::TextDisabled("%s", ui::Tr("Active: image brightening. Game brightness hasn't been found\nfor this Minecraft version yet.",
                                             "Aktiv: Bildaufhellung. Spiel-Helligkeit ist für diese Minecraft-Version\nnoch nicht gefunden."));
            ui::DiscoveryPanel(game::discovery::Target::Gamma, ui::Tr("Brightness", "Helligkeit"));
        }
        else
            ImGui::TextDisabled("%s", ui::Tr("Active: image brightening.", "Aktiv: Bildaufhellung."));
    }

    void Fullbright::Load(const Config& config)
    {
        Mod::Load(config);
        m_strength = std::clamp(config.GetFloat(Key("strength"), 0.8f), 0.1f, 1.0f);
        m_mode = std::clamp(config.GetInt(Key("mode"), Automatic), 0, 1);
    }

    void Fullbright::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetFloat(Key("strength"), m_strength);
        config.SetInt(Key("mode"), m_mode);
    }
}
