#include "mods/Zoom.h"

#include "core/State.h"
#include "game/GameHooks.h"
#include "game/OptionDiscovery.h"
#include "game/Signatures.h"
#include "ui/DiscoveryPanel.h"
#include "hooks/InputHook.h"
#include "ui/Style.h"
#include "ui/Widgets.h"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <format>

namespace bc::mods
{
    namespace
    {
        constexpr const char* kFovSignature = "LevelRendererPlayer::getFov";

        // ------------------------------------------------------------------
        // Hook auf LevelRendererPlayer::getFov
        //
        // Minecraft fragt mehrmals pro Bild "wie groß ist das Sichtfeld?".
        // Wir rufen das Original auf und teilen das Ergebnis durch die
        // Zoom-Stärke. Läuft im Zeichen-Thread von Minecraft, deshalb nur atomics.
        // ------------------------------------------------------------------
        using GetFovFn = float (*)(void*, float, void*, void*);
        GetFovFn g_originalGetFov = nullptr;

        std::atomic<bool> g_fovUsable{false}; // Hook gesetzt und bisher plausibel
        std::atomic<float> g_fovDivisor{1.0f};
        std::atomic<int> g_badValues{0};

        float GetFovDetour(void* self, float partialTicks, void* a3, void* a4)
        {
            const float fov = g_originalGetFov(self, partialTicks, a3, a4);
            if (!g_fovUsable.load(std::memory_order_relaxed))
                return fov;

            // Ein Sichtfeld liegt zwischen ein paar und 180 Grad. Alles andere heißt:
            // Wir haben die falsche Funktion erwischt. Dann nichts mehr verändern.
            if (!(fov > 1.0f && fov < 180.0f))
            {
                if (g_badValues.fetch_add(1) + 1 >= 5)
                {
                    g_fovUsable = false;
                    game::Disable(kFovSignature, std::format("unplausibles Sichtfeld ({}). Zoom nutzt jetzt die Lupe.", fov));
                }
                return fov;
            }
            g_badValues = 0;
            game::ReportHealthy();

            const float divisor = g_fovDivisor.load(std::memory_order_relaxed);
            return divisor > 1.001f ? fov / divisor : fov;
        }

        // ------------------------------------------------------------------
        // Ersatz: Hook auf den Getter der Einstellung "Sichtfeld" (Regler 30 – 110).
        // Wird benutzt, wenn getFov nicht gefunden wurde, aber die automatische
        // Erkennung (game/OptionDiscovery.h) den Getter gespeichert hat.
        // ------------------------------------------------------------------
        constexpr const char* kFovOptionSignature = "Options::getFieldOfView";
        using GetOptionFn = float (*)(void*);
        GetOptionFn g_originalFovOption = nullptr;
        std::atomic<bool> g_fovOptionUsable{false};

        float FovTransform(float fov)
        {
            const float divisor = g_fovDivisor.load(std::memory_order_relaxed);
            return divisor > 1.001f ? fov / divisor : fov;
        }

        float FovOptionDetour(void* options)
        {
            const float fov = g_originalFovOption(options);
            if (!g_fovOptionUsable.load(std::memory_order_relaxed))
                return fov;
            if (!(fov > 1.0f && fov < 180.0f))
            {
                if (g_badValues.fetch_add(1) + 1 >= 5)
                {
                    g_fovOptionUsable = false;
                    game::Disable(kFovOptionSignature, std::format("unplausibles Sichtfeld ({}). Zoom nutzt jetzt die Lupe.", fov));
                }
                return fov;
            }
            g_badValues = 0;
            game::ReportHealthy();
            return FovTransform(fov);
        }
    }

    void Zoom::InstallHooks()
    {
        game::discovery::SetTransform(game::discovery::Target::FieldOfView, &FovTransform);

        if (game::CreateHook(kFovSignature, ui::Tr("Real zoom (FOV)", "Echter Zoom (FOV)"), reinterpret_cast<void*>(&GetFovDetour),
                             reinterpret_cast<void**>(&g_originalGetFov)))
        {
            g_fovUsable = true;
            return;
        }

        // Ersatz nur, wenn die automatische Erkennung schon einmal etwas gespeichert hat.
        if (game::HasSignature(kFovOptionSignature) &&
            game::CreateHook(kFovOptionSignature, ui::Tr("Real zoom (field of view setting)", "Echter Zoom (Sichtfeld-Einstellung)"),
                             reinterpret_cast<void*>(&FovOptionDetour), reinterpret_cast<void**>(&g_originalFovOption)))
            g_fovOptionUsable = true;
    }

    bool Zoom::UsesFov() const
    {
        return m_mode == Automatic && (g_fovUsable.load() || g_fovOptionUsable.load() ||
                                       game::discovery::IsActive(game::discovery::Target::FieldOfView));
    }

    void Zoom::OnDisabledFrame()
    {
        g_fovDivisor = 1.0f;
        m_current = 1.0f;
        m_progress = 0.0f;
        m_hasImage = false;
        State().zoomCameraSmoothing = 0.0f;
        State().zoomCameraRamp = 0.0f;
        State().zoomSensitivity = 1.0f;
    }

    void Zoom::OnFrameStart(const render::FrameContext& frame)
    {
        auto& state = State();
        const bool holding = !state.menuOpen && input::IsKeyDown(m_key);
        state.zoomActive = holding;

        // Neu gedrückt: auf die Startstärke zurück (wenn eingestellt).
        if (holding && !m_wasHolding && m_resetOnPress)
        {
            m_factor = m_startFactor;
            if (m_progress < 0.01f)
                m_shown = m_factor; // war ganz rausgezoomt: direkt übernehmen
        }
        m_wasHolding = holding;

        if (holding)
            m_factor = std::clamp(m_factor + input::ConsumeWheelDelta() * 0.5f, 1.5f, 15.0f);
        else
            input::ConsumeWheelDelta();

        const float dt = std::clamp(ImGui::GetIO().DeltaTime, 0.0f, 0.1f);

        // Mausrad-Änderungen weich übernehmen.
        m_shown += (m_factor - m_shown) * std::min(1.0f, dt * 12.0f);

        // Übergang: gleichmäßig über die eingestellte Dauer, sanft am Anfang und Ende.
        const float duration = holding ? m_durationIn : (m_sameDuration ? m_durationIn : m_durationOut);
        if (duration < 0.01f)
            m_progress = holding ? 1.0f : 0.0f;
        else
        {
            const float step = dt / duration;
            m_progress = std::clamp(m_progress + (holding ? step : -step), 0.0f, 1.0f);
        }
        const float eased = m_progress * m_progress * (3.0f - 2.0f * m_progress);
        m_current = std::pow(m_shown, eased); // im Verhältnis gleichmäßig

        // Kamera beim Zoomen (wirkt nur, solange die Taste gehalten wird).
        // Glättung 1 = gleitet kurz nach (12/s), 10 = gleitet lange nach (1.5/s).
        // Anlauf 0 = sofort, 1 = fast sofort (30/s), 10 = sehr sanft (2/s).
        state.zoomCameraSmoothing =
            m_cinematic ? 12.0f * std::pow(1.5f / 12.0f, (m_cinematicSmoothness - 1) / 9.0f) : 0.0f;
        state.zoomCameraRamp =
            (m_cinematic && m_cinematicRamp > 0) ? 30.0f * std::pow(2.0f / 30.0f, (m_cinematicRamp - 1) / 9.0f)
                                                 : 0.0f;
        state.zoomSensitivity =
            m_relativeSensitivity ? std::pow(1.0f / std::max(1.0f, m_current), m_sensitivityStrength / 100.0f)
                                  : 1.0f;

        m_hasImage = false;

        if (UsesFov())
        {
            g_fovDivisor = m_current < 1.01f ? 1.0f : m_current;
            return;
        }
        g_fovDivisor = 1.0f;

        // --- Lupe ---
        if (m_current < 1.01f)
            return;

        // Ausschnitt in der Bildmitte, 1/Stärke so groß wie das Bild.
        const UINT regionWidth = std::max<UINT>(1, static_cast<UINT>(frame.width / m_current));
        const UINT regionHeight = std::max<UINT>(1, static_cast<UINT>(frame.height / m_current));
        D3D11_BOX box{};
        box.left = (frame.width - regionWidth) / 2;
        box.top = (frame.height - regionHeight) / 2;
        box.right = box.left + regionWidth;
        box.bottom = box.top + regionHeight;
        box.back = 1;

        if (!m_copy.Capture(frame, &box))
            return;
        m_uvX = static_cast<float>(regionWidth) / frame.width;
        m_uvY = static_cast<float>(regionHeight) / frame.height;
        m_hasImage = true;
    }

    void Zoom::OnRender()
    {
        if (m_hasImage)
            render::DrawGameImage(m_copy.Texture(), ImVec2(m_uvX, m_uvY));
    }

    void Zoom::OnSettings()
    {
        using ui::Tr;
        ui::ToggleRow(Tr("Always start with the same strength", "Jedes Mal mit gleicher Stärke starten"), &m_resetOnPress);
        if (m_resetOnPress)
        {
            ImGui::SliderFloat(Tr("Start strength", "Startstärke"), &m_startFactor, 1.5f, 15.0f, "%.1fx");
            ImGui::TextDisabled("%s", Tr("The mouse wheel only changes the strength until you let go.",
                                         "Mausrad ändert die Stärke nur bis zum Loslassen."));
        }
        else
        {
            ImGui::SliderFloat(Tr("Strength", "Stärke"), &m_factor, 1.5f, 15.0f, "%.1fx");
            ImGui::TextDisabled("%s", Tr("The strength set with the mouse wheel is kept for next time.",
                                         "Die mit dem Mausrad eingestellte Stärke bleibt fürs nächste Mal."));
        }
        ui::KeybindButton("zoomkey", &m_key);

        ImGui::Spacing();
        const char* instant = Tr("instant", "sofort");
        ImGui::SeparatorText(Tr("Transition", "Übergang"));
        ImGui::SliderFloat(Tr("Zoom-in duration", "Dauer Reinzoomen"), &m_durationIn, 0.0f, 2.0f,
                           m_durationIn < 0.01f ? instant : "%.2f s");
        ui::ToggleRow(Tr("Same duration when releasing", "Beim Loslassen gleiche Dauer"), &m_sameDuration);
        if (!m_sameDuration)
            ImGui::SliderFloat(Tr("Zoom-out duration", "Dauer Rauszoomen"), &m_durationOut, 0.0f, 2.0f,
                               m_durationOut < 0.01f ? instant : "%.2f s");

        ImGui::Spacing();
        ImGui::SeparatorText(Tr("Camera while zooming", "Kamera beim Zoomen"));
        ui::ToggleRow("Custom Cinematic Effect", &m_cinematic);
        if (m_cinematic)
        {
            ImGui::Indent();
            ImGui::SliderInt(Tr("Glide", "Nachgleiten"), &m_cinematicSmoothness, 1, 10);
            ImGui::SliderInt(Tr("Smooth start", "Sanfter Anlauf"), &m_cinematicRamp, 0, 10);
            ImGui::TextDisabled("%s", Tr("The camera starts smoothly and slowly glides out after a mouse movement.",
                                         "Kamera läuft sanft an und gleitet nach einer Mausbewegung langsam aus."));
            ImGui::Unindent();
        }
        ui::ToggleRow(Tr("Adjust mouse sensitivity to zoom", "Mausempfindlichkeit an Zoom anpassen"), &m_relativeSensitivity);
        if (m_relativeSensitivity)
        {
            ImGui::Indent();
            ImGui::SliderInt(Tr("Adjustment", "Anpassung"), &m_sensitivityStrength, 10, 100, "%d %%");
            ImGui::Unindent();
        }
        if (m_cinematic || m_relativeSensitivity)
            ImGui::TextDisabled("%s", Tr("Only works while the zoom key is held.", "Wirkt nur, solange die Zoom-Taste gehalten wird."));

        ImGui::Spacing();
        const char* modes[] = {Tr("Automatic (real zoom if possible)", "Automatisch (echter Zoom, wenn möglich)"),
                               Tr("Always magnifier", "Immer Lupe")};
        ImGui::SetNextItemWidth(320.0f);
        ImGui::Combo(Tr("Mode", "Art"), &m_mode, modes, 2);

        if (UsesFov())
        {
            ImGui::TextColored(ui::Accent(), "%s", Tr("Active: real zoom via the field of view.", "Aktiv: echter Zoom über das Sichtfeld."));
            if (game::discovery::IsActive(game::discovery::Target::FieldOfView))
                ImGui::TextDisabled("%s", game::discovery::Message(game::discovery::Target::FieldOfView).c_str());
        }
        else if (m_mode == Automatic)
        {
            ImGui::TextDisabled("%s", Tr("Active: magnifier. Real zoom hasn't been found for this Minecraft version yet.",
                                         "Aktiv: Lupe. Echter Zoom ist für diese Minecraft-Version noch nicht gefunden."));
            ui::DiscoveryPanel(game::discovery::Target::FieldOfView, Tr("Field of View", "Sichtfeld"));
        }
        else
            ImGui::TextDisabled("%s", Tr("Active: magnifier.", "Aktiv: Lupe."));
    }

    void Zoom::Load(const Config& config)
    {
        Mod::Load(config);
        m_key = config.GetInt(Key("key"), 'C');
        m_factor = std::clamp(config.GetFloat(Key("factor"), 4.0f), 1.5f, 15.0f);
        // Ältere Einstellung "smooth" (an/aus): aus = sofort.
        const float defaultDuration = config.GetBool(Key("smooth"), true) ? 0.25f : 0.0f;
        m_durationIn = std::clamp(config.GetFloat(Key("durationIn"), defaultDuration), 0.0f, 2.0f);
        m_sameDuration = config.GetBool(Key("sameDuration"), true);
        m_durationOut = std::clamp(config.GetFloat(Key("durationOut"), m_durationIn), 0.0f, 2.0f);
        m_cinematic = config.GetBool(Key("cinematic"), false);
        m_cinematicSmoothness = std::clamp(config.GetInt(Key("cinematicSmoothness"), 5), 1, 10);
        m_cinematicRamp = std::clamp(config.GetInt(Key("cinematicRamp"), 5), 0, 10);
        m_relativeSensitivity = config.GetBool(Key("relativeSensitivity"), false);
        m_sensitivityStrength = std::clamp(config.GetInt(Key("sensitivityStrength"), 100), 10, 100);
        m_resetOnPress = config.GetBool(Key("resetOnPress"), true);
        m_startFactor = std::clamp(config.GetFloat(Key("startFactor"), m_factor), 1.5f, 15.0f);
        m_shown = m_factor;
        m_mode = std::clamp(config.GetInt(Key("mode"), Automatic), 0, 1);
    }

    void Zoom::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetInt(Key("key"), m_key);
        config.SetFloat(Key("factor"), m_factor);
        config.SetBool(Key("resetOnPress"), m_resetOnPress);
        config.SetFloat(Key("startFactor"), m_startFactor);
        config.SetBool(Key("smooth"), m_durationIn >= 0.01f);
        config.SetFloat(Key("durationIn"), m_durationIn);
        config.SetBool(Key("sameDuration"), m_sameDuration);
        config.SetFloat(Key("durationOut"), m_durationOut);
        config.SetBool(Key("cinematic"), m_cinematic);
        config.SetInt(Key("cinematicSmoothness"), m_cinematicSmoothness);
        config.SetInt(Key("cinematicRamp"), m_cinematicRamp);
        config.SetBool(Key("relativeSensitivity"), m_relativeSensitivity);
        config.SetInt(Key("sensitivityStrength"), m_sensitivityStrength);
        config.SetInt(Key("mode"), m_mode);
    }
}
