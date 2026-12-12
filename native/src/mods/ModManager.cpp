#include "mods/ModManager.h"

#include "core/Log.h"
#include "core/Paths.h"
#include "core/State.h"
#include "game/GameHooks.h"
#include "mods/CpsCounter.h"
#include "mods/FpsCounter.h"
#include "mods/Fullbright.h"
#include "mods/Keystrokes.h"
#include "mods/MenuButton.h"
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
            list.push_back(std::make_unique<Fullbright>());
            list.push_back(std::make_unique<Zoom>());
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
        game::BeginSession(gameHooksEnabled);
        for (auto& mod : m_mods)
            mod->InstallHooks();
        game::FinishInstall();
    }

    void ModManager::OnFrameStart(const render::FrameContext& frame)
    {
        for (auto& mod : m_mods)
        {
            if (mod->enabled)
                mod->OnFrameStart(frame);
            else
                mod->OnDisabledFrame();
        }
    }

    void ModManager::OnRender()
    {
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
    }

    void HudMod::Save(Config& config) const
    {
        Mod::Save(config);
        config.SetFloat(Key("x"), m_position.x);
        config.SetFloat(Key("y"), m_position.y);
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

        ImGui::SetNextWindowBgAlpha(menuOpen ? 0.6f : 0.0f);
        if (ImGui::Begin(("##hud_" + Id()).c_str(), nullptr, flags))
        {
            DrawHud();
            m_position = ImGui::GetWindowPos();
        }
        ImGui::End();
    }
}
