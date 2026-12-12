#include "mods/Fullbright.h"

#include "game/GameHooks.h"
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
    }

    void Fullbright::InstallHooks()
    {
        if (game::CreateHook(kGammaSignature, "Fullbright (Spiel-Helligkeit)", reinterpret_cast<void*>(&GetGammaDetour),
                             reinterpret_cast<void**>(&g_originalGetGamma)))
            g_gammaUsable = true;
    }

    bool Fullbright::UsesGameGamma() const { return m_mode == Automatic && g_gammaUsable.load(); }

    void Fullbright::OnDisabledFrame()
    {
        g_override = false;
        render::SetBrightnessBoost(0.0f);
        m_hasImage = false;
    }

    void Fullbright::OnFrameStart(const render::FrameContext& frame)
    {
        m_hasImage = false;

        if (UsesGameGamma())
        {
            // 1.0 = normaler Höchstwert im Spiel. Bis 25 wie bei anderen Clients.
            g_gamma = 1.0f + m_strength * 24.0f;
            g_override = true;
            render::SetBrightnessBoost(0.0f);
            return;
        }

        g_override = false;
        render::SetBrightnessBoost(m_strength);
        m_hasImage = m_copy.Capture(frame);
    }

    void Fullbright::OnRender()
    {
        if (m_hasImage)
            render::DrawGameImage(m_copy.Texture(), ImVec2(1.0f, 1.0f));
    }

    void Fullbright::OnSettings()
    {
        // Anzeige in Prozent, gespeichert als 0.1 – 1.0.
        int percent = static_cast<int>(m_strength * 100.0f + 0.5f);
        if (ImGui::SliderInt("Stärke", &percent, 10, 100, "%d %%"))
            m_strength = percent / 100.0f;

        ImGui::Spacing();
        const char* modes[] = {"Automatisch (Spiel-Helligkeit, wenn möglich)", "Immer Bildaufhellung"};
        ImGui::SetNextItemWidth(320.0f);
        ImGui::Combo("Art", &m_mode, modes, 2);

        if (UsesGameGamma())
            ImGui::TextColored(ui::Accent(), "Aktiv: Spiel-Helligkeit (wie Onix/Flarial).");
        else if (m_mode == Automatic)
            ImGui::TextDisabled("Aktiv: Bildaufhellung. Spiel-Helligkeit ist für diese Minecraft-Version\nnicht verfügbar (Details: Allgemein > Status).");
        else
            ImGui::TextDisabled("Aktiv: Bildaufhellung.");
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
