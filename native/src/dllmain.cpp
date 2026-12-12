// ===========================================================================
// Einstiegspunkt der Mod-DLL.
//
// Die WPF-App lädt diese DLL in den laufenden Minecraft-Prozess. Windows ruft
// dann DllMain auf. Dort darf man fast nichts tun (Windows hält dabei eine
// interne Sperre), deshalb starten wir nur einen eigenen Thread, der alles
// Weitere in Ruhe einrichtet.
//
// Was diese DLL tut:      Overlays und ein Menü über das Spielbild zeichnen.
// Was sie NICHT tut:      Spielwerte, Netzwerkpakete oder Spielmechanik ändern.
//                         (Für die Replay Mod werden empfangene Pakete nur mitgelesen.)
// ===========================================================================
#include "core/Log.h"
#include "core/State.h"
#include "game/GameHooks.h"
#include "hooks/InputHook.h"
#include "hooks/RenderHook.h"
#include "mods/ModManager.h"

#include <windows.h>

#include <MinHook.h>

namespace bc
{
    ClientState& State()
    {
        static ClientState state;
        return state;
    }
}

namespace
{
    DWORD WINAPI InitializeThread(LPVOID module)
    {
        using namespace bc;

        log::Start();
        log::Info("DLL geladen (Prozess {}).", GetCurrentProcessId());

        mods::Manager().Initialize();

        if (MH_Initialize() != MH_OK)
        {
            log::Info("MinHook konnte nicht gestartet werden. Abbruch.");
            return 1;
        }

        input::Install(static_cast<HMODULE>(module));

        // Hooks in Minecraft selbst (Fullbright, FOV-Zoom). Jeder ist optional:
        // Fehlt eine Signatur, läuft alles andere normal weiter (siehe game/GameHooks.h).
        mods::Manager().InstallGameHooks();

        if (!render::Install())
        {
            log::Info("Overlay konnte nicht eingerichtet werden.");
            return 1;
        }

        if (MH_EnableHook(MH_ALL_HOOKS) != MH_OK)
        {
            log::Info("Hooks konnten nicht aktiviert werden.");
            return 1;
        }

        log::Info("Bereit. Im Spiel '{}' drücken, um das Menü zu öffnen.", static_cast<char>(State().menuKey.load()));
        return 0;
    }

    // Schutz gegen doppeltes Laden (z. B. zweimal auf "Spielen" geklickt).
    bool AlreadyLoaded()
    {
        CreateMutexW(nullptr, FALSE, (L"BedrockClientMods_" + std::to_wstring(GetCurrentProcessId())).c_str());
        return GetLastError() == ERROR_ALREADY_EXISTS;
    }
}

namespace
{
    bool g_attached = false;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(module);
        if (AlreadyLoaded())
            return FALSE;
        g_attached = true;

        // Bewusst kein Entladen: Die DLL bleibt bis zum Beenden von Minecraft aktiv.
        // Das vermeidet Abstürze, falls gerade ein Bild gezeichnet wird.
        if (HANDLE thread = CreateThread(nullptr, 0, InitializeThread, module, 0, nullptr))
            CloseHandle(thread);
    }
    else if (reason == DLL_PROCESS_DETACH && g_attached)
    {
        // Minecraft wird normal beendet: kein Absturz, Absturzschutz zurücksetzen.
        bc::game::EndSession();
    }
    return TRUE;
}
