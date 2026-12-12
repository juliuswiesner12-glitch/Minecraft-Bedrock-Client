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

        if (game::CreateHook(kFovSignature, "Echter Zoom (FOV)", reinterpret_cast<void*>(&GetFovDetour),
                             reinterpret_cast<void**>(&g_originalGetFov)))
        {
            g_fovUsable = true;
            return;
        }

        // Ersatz nur, wenn die automatische Erkennung schon einmal etwas gespeichert hat.
        if (game::HasSignature(kFovOptionSignature) &&
            game::CreateHook(kFovOptionSignature, "Echter Zoom (Sichtfeld-Einstellung)",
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
        m_hasImage = false;
    }

    void Zoom::OnFrameStart(const render::FrameContext& frame)
    {
        auto& state = State();
        const bool holding = !state.menuOpen && input::IsKeyDown(m_key);
        state.zoomActive = holding;

        if (holding)
            m_factor = std::clamp(m_factor + input::ConsumeWheelDelta() * 0.5f, 1.5f, 15.0f);
        else
            input::ConsumeWheelDelta();

        // Weiche Animation hin zur Zielstärke.
        const float target = holding ? m_factor : 1.0f;
        if (m_smooth)
            m_current += (target - m_current) * std::min(1.0f, ImGui::GetIO().DeltaTime * 14.0f);
        else
            m_current = target;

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
        ImGui::SliderFloat("Stärke", &m_factor, 1.5f, 15.0f, "%.1fx");
        ImGui::Checkbox("Weich zoomen", &m_smooth);
        ui::KeybindButton("zoomkey", &m_key);

        ImGui::Spacing();
        const char* modes[] = {"Automatisch (echter Zoom, wenn möglich)", "Immer Lupe"};
        ImGui::SetNextItemWidth(320.0f);
        ImGui::Combo("Art", &m_mode, modes, 2);

        if (UsesFov())
        {
            ImGui::TextColored(ui::Accent(), "Aktiv: echter Zoom über das Sichtfeld.");
            if (game::discovery::IsActive(game::discovery::Target::FieldOfView))
                ImGui::TextDisabled("%s", game::discovery::Message(game::discovery::Target::FieldOfView).c_str());
        }
        else if (m_mode == Automatic)
        {
            ImGui::TextDisabled("Aktiv: Lupe. Echter Zoom ist für diese Minecraft-Version noch nicht gefunden.");
            ui::DiscoveryPanel(game::discovery::Target::FieldOfView, "Sichtfeld");
        }
        else
            ImGui::TextDisabled("Aktiv: Lupe.");
    }

    void Zoom::Load(const Config& config)
    {
        Mod::Load(config);
        m_key = config.GetInt(Key("key"), 'C');
        m_factor = std::clamp(config.GetFloat(Key("factor"), 4.0f), 1.5f, 15.0f);
        m_smooth = config.GetBool(Key("smooth"), true);
        m_mode = std::clamp(config.GetInt(Key("mode"), Automatic), 0, 1);
    }

    void Zoom::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetInt(Key("key"), m_key);
        config.SetFloat(Key("factor"), m_factor);
        config.SetBool(Key("smooth"), m_smooth);
        config.SetInt(Key("mode"), m_mode);
    }
}
