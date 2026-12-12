#pragma once
#include "mods/Mod.h"

#include <memory>
#include <vector>

namespace bc::mods
{
    // Kennt alle Mods, lädt/speichert ihre Einstellungen und ruft sie pro Bild auf.
    class ModManager
    {
    public:
        void Initialize();

        // Legt die Hooks in Minecraft-Interna an (siehe game/GameHooks.h).
        void InstallGameHooks();

        void OnFrameStart(const render::FrameContext& frame);
        void OnRender();

        void Save();

        const std::vector<std::unique_ptr<Mod>>& All() const { return m_mods; }

        // Hauptschalter für Hooks in Minecraft-Interna. Wirkt ab dem nächsten Start.
        bool gameHooksEnabled = true;

    private:
        std::vector<std::unique_ptr<Mod>> m_mods;
        std::unique_ptr<Config> m_config;
    };

    ModManager& Manager();
}
