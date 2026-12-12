#include "mods/ModManager.h"

#include "core/Log.h"
#include "core/Paths.h"
#include "core/State.h"
#include "game/GameHooks.h"
#include "game/OptionDiscovery.h"
#include "render/GameImage.h"
#include "ui/Widgets.h"

#include <algorithm>
#include "mods/ClockHud.h"
#include "mods/ColorFilter.h"
#include "mods/CpsCounter.h"
#include "mods/Crosshair.h"
#include "mods/FpsCounter.h"
#include "mods/Fullbright.h"
#include "mods/Keystrokes.h"
#include "mods/MenuButton.h"
#include "mods/SessionTimer.h"
#include "mods/Zoom.h"

namespace bc::mods
{
    namespace
    {
        // Hier stehen alle Mods. Reihenfolge = Reihenfolge im Menü.
        std::vector<std::unique_ptr<Mod>> CreateMods()
        {
            std::vector<std::unique_ptr<Mod>> list;
            list.push_back(std::make_unique<Keystrokes>());
            list.push_back(std::make_unique<CpsCounter>());
            list.push_back(std::make_unique<FpsCounter>());
            list.push_back(std::make_unique<ClockHud>());
            list.push_back(std::make_unique<SessionTimer>());
            list.push_back(std::make_unique<Fullbright>());
            list.push_back(std::make_unique<Zoom>());
            list.push_back(std::make_unique<Crosshair>());
            list.push_back(std::make_unique<ColorFilter>());
            list.push_back(std::make_unique<MenuButton>());
            return list;
        }
    }

    ModManager& Manager()
    {
        static ModManager manager;
        return manager;
    }

    void ModManager::Initialize()
    {
        m_mods = CreateMods();
        m_config = std::make_unique<Config>(paths::ModConfigFile());
        m_config->Load();

        State().menuKey = m_config->GetInt("menu.key", 'K');
        gameHooksEnabled = m_config->GetBool("gamehooks.enabled", true);
        for (auto& mod : m_mods)
            mod->Load(*m_config);

        log::Info("{} Mods geladen.", m_mods.size());
    }

    void ModManager::InstallGameHooks()
    {
        if (game::BeginSession(gameHooksEnabled))
            game::discovery::Scan(); // nur suchen, noch keine Hooks (siehe game/OptionDiscovery.h)
        for (auto& mod : m_mods)
            mod->InstallHooks();
        game::FinishInstall();
    }

    void ModManager::OnFrameStart(const render::FrameContext& frame)
    {
        // Bildeffekte (Fullbright-Ersatzweg, Farbfilter) setzen die Mods jedes Bild neu.
        render::ResetScreenEffects();
        for (auto& mod : m_mods)
        {
            if (mod->enabled)
                mod->OnFrameStart(frame);
            else
                mod->OnDisabledFrame();
        }
        render::PrepareScreenEffects(frame);
    }

    void ModManager::OnRender()
    {
        render::DrawScreenEffects(); // ganz unten, unter allen Overlays
        for (auto& mod : m_mods)
            if (mod->enabled)
                mod->OnRender();
    }

    void ModManager::Save()
    {
        if (!m_config)
            return;
        m_config->SetInt("menu.key", State().menuKey);
        m_config->SetBool("gamehooks.enabled", gameHooksEnabled);
        for (const auto& mod : m_mods)
            mod->Save(*m_config);
        m_config->Save();
    }

    // ------------------------------------------------------------------
    // HudMod
    // ------------------------------------------------------------------
    void HudMod::Load(const Config& config)
    {
        Mod::Load(config);
        m_position.x = config.GetFloat(Key("x"), m_position.x);
        m_position.y = config.GetFloat(Key("y"), m_position.y);
        m_positionChanged = true;
        m_scale = std::clamp(config.GetFloat(Key("scale"), 1.0f), 0.5f, 2.5f);
        m_textColor = static_cast<unsigned>(config.GetInt(Key("textColor"), static_cast<int>(0xFFFFFFFF)));
        m_background = config.GetBool(Key("background"), false);
        m_backgroundAlpha = std::clamp(config.GetFloat(Key("backgroundAlpha"), 0.35f), 0.0f, 1.0f);
    }

    void HudMod::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetFloat(Key("x"), m_position.x);
        config.SetFloat(Key("y"), m_position.y);
        config.SetFloat(Key("scale"), m_scale);
        config.SetInt(Key("textColor"), static_cast<int>(m_textColor));
        config.SetBool(Key("background"), m_background);
        config.SetFloat(Key("backgroundAlpha"), m_backgroundAlpha);
    }

    void HudMod::DrawStyleSettings()
    {
        ImGui::SliderFloat(ui::Tr("Size", "Größe"), &m_scale, 0.5f, 2.5f, "%.1fx");
        ui::ColorEdit(ui::Tr("Text color", "Textfarbe"), &m_textColor);
        ui::ToggleRow(ui::Tr("Background", "Hintergrund"), &m_background);
        if (m_background)
            ImGui::SliderFloat(ui::Tr("Opacity", "Deckkraft"), &m_backgroundAlpha, 0.05f, 1.0f, "%.2f");
    }

    void HudMod::OnRender()
    {
        const bool menuOpen = State().menuOpen;

        if (m_positionChanged)
        {
            ImGui::SetNextWindowPos(m_position, ImGuiCond_Always);
            m_positionChanged = false;
        }

        ImGuiWindowFlags flags = ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_AlwaysAutoResize |
                                 ImGuiWindowFlags_NoSavedSettings | ImGuiWindowFlags_NoFocusOnAppearing |
                                 ImGuiWindowFlags_NoNav;
        if (!menuOpen)
            flags |= ImGuiWindowFlags_NoInputs; // im Spiel: nicht anklickbar

        const float background = m_background ? m_backgroundAlpha : 0.0f;
        ImGui::SetNextWindowBgAlpha(menuOpen ? std::max(0.6f, background) : background);
        ImGui::PushStyleColor(ImGuiCol_Text, ui::ToImColor(m_textColor));
        if (!menuOpen)
            ImGui::PushStyleVar(ImGuiStyleVar_WindowBorderSize, 0.0f);
        if (ImGui::Begin(("##hud_" + Id()).c_str(), nullptr, flags))
        {
            ImGui::PushFont(nullptr, ImGui::GetStyle().FontSizeBase * m_scale);
            DrawHud();
            ImGui::PopFont();
            m_position = ImGui::GetWindowPos();
        }
        ImGui::End();
        if (!menuOpen)
            ImGui::PopStyleVar();
        ImGui::PopStyleColor();
    }
}
