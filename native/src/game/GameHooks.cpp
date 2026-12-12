#include "game/GameHooks.h"

#include "core/Log.h"
#include "core/Paths.h"
#include "game/GameVersion.h"
#include "game/Signatures.h"

#include <MinHook.h>
#include <windows.h>

#include <atomic>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <mutex>

namespace bc::game
{
    namespace
    {
        std::mutex g_mutex;
        std::vector<HookInfo> g_hooks;
        std::string g_skipReason;
        bool g_allowed = false;

        // Absturzschutz: Diese Datei existiert, solange die Hooks noch nicht
        // bewiesen haben, dass sie laufen. Findet der nächste Start sie noch vor,
        // ist Minecraft vorher abgestürzt (oder wurde hart beendet).
        std::filesystem::path MarkerFile() { return paths::DataDirectory() / L"gamehooks.pending"; }

        std::atomic<bool> g_markerActive{false};
        std::atomic<long long> g_firstHealthyTick{0};

        // Wie lange die Hooks fehlerfrei laufen müssen, bis wir ihnen trauen.
        constexpr auto kTrustAfter = std::chrono::seconds(30);

        long long NowTicks() { return std::chrono::steady_clock::now().time_since_epoch().count(); }

        void RemoveMarker()
        {
            if (!g_markerActive.exchange(false))
                return;
            std::error_code ignored;
            std::filesystem::remove(MarkerFile(), ignored);
        }

        HookInfo* FindInfo(const char* name)
        {
            for (auto& info : g_hooks)
                if (info.name == name)
                    return &info;
            return nullptr;
        }
    }

    const char* StateText(HookState state)
    {
        switch (state)
        {
        case HookState::Active: return "aktiv";
        case HookState::NotFound: return "nicht gefunden";
        case HookState::Failed: return "Fehler beim Einhängen";
        case HookState::Disabled: return "abgeschaltet";
        case HookState::Skipped: return "übersprungen";
        }
        return "?";
    }

    bool BeginSession(bool enabledInSettings)
    {
        const std::string& version = MinecraftVersion();
        log::Info("Minecraft-Version: {}", version.empty() ? "unbekannt" : version);

        std::scoped_lock lock(g_mutex);
        if (!enabledInSettings)
        {
            g_skipReason = "Hauptschalter \"Spiel-Hooks verwenden\" ist aus";
            log::Info("Spiel-Hooks: aus ({}).", g_skipReason);
            return g_allowed = false;
        }

        std::error_code error;
        if (std::filesystem::exists(MarkerFile(), error))
        {
            std::filesystem::remove(MarkerFile(), error);
            g_skipReason = "Minecraft wurde beim letzten Mal kurz nach dem Start beendet oder ist abgestürzt. "
                           "Zur Sicherheit diesmal ohne Spiel-Hooks; beim nächsten Start wieder mit.";
            log::Info("Spiel-Hooks: Absturzschutz greift. {}", g_skipReason);
            return g_allowed = false;
        }

        std::ofstream(MarkerFile()) << "Kairo Client: Spiel-Hooks laufen noch nicht lange genug.\n";
        g_markerActive = true;
        return g_allowed = true;
    }

    bool CreateHook(const char* signatureName, const char* feature, void* detour, void** original)
    {
        HookInfo info{signatureName, feature, HookState::Skipped, {}};

        bool allowed;
        {
            std::scoped_lock lock(g_mutex);
            allowed = g_allowed;
        }

        if (!allowed)
        {
            info.detail = "Spiel-Hooks in dieser Sitzung aus";
        }
        else
        {
            const SignatureResult found = FindFunction(signatureName);
            if (!found.address)
            {
                info.state = HookState::NotFound;
                info.detail = found.detail;
            }
            else
            {
                const MH_STATUS status = MH_CreateHook(found.address, detour, original);
                if (status == MH_OK)
                {
                    info.state = HookState::Active;
                    info.detail = found.detail;
                }
                else
                {
                    info.state = HookState::Failed;
                    info.detail = std::string("MinHook: ") + MH_StatusToString(status);
                    *original = nullptr;
                }
            }
        }

        log::Info("Spiel-Hook {} ({}): {} – {}", info.name, info.feature, StateText(info.state), info.detail);

        std::scoped_lock lock(g_mutex);
        const bool active = info.state == HookState::Active;
        g_hooks.push_back(std::move(info));
        return active;
    }

    void Report(const char* name, const char* feature, HookState state, const std::string& detail)
    {
        log::Info("Spiel-Hook {} ({}): {} – {}", name, feature, StateText(state), detail);
        std::scoped_lock lock(g_mutex);
        if (HookInfo* info = FindInfo(name))
        {
            info->state = state;
            info->detail = detail;
            return;
        }
        g_hooks.push_back({name, feature, state, detail});
    }

    bool HooksAllowed()
    {
        std::scoped_lock lock(g_mutex);
        return g_allowed;
    }

    void ArmCrashGuard()
    {
        if (g_markerActive.exchange(true))
            return;
        std::ofstream(MarkerFile()) << "Kairo Client: Spiel-Hooks laufen noch nicht lange genug.\n";
        g_firstHealthyTick = 0;
    }

    void FinishInstall()
    {
        bool anyActive = false;
        {
            std::scoped_lock lock(g_mutex);
            for (const auto& info : g_hooks)
                anyActive |= info.state == HookState::Active;
        }
        if (!anyActive)
            RemoveMarker();
    }

    void Disable(const char* signatureName, const std::string& reason)
    {
        std::scoped_lock lock(g_mutex);
        HookInfo* info = FindInfo(signatureName);
        if (!info || info->state == HookState::Disabled)
            return;
        info->state = HookState::Disabled;
        info->detail = reason;
        log::Info("Spiel-Hook {} abgeschaltet: {}", signatureName, reason);
    }

    void ReportHealthy()
    {
        long long expected = 0;
        g_firstHealthyTick.compare_exchange_strong(expected, NowTicks());
    }

    void Tick()
    {
        if (!g_markerActive.load())
            return;
        const long long first = g_firstHealthyTick.load();
        if (first == 0)
            return;
        const auto elapsed = std::chrono::steady_clock::duration(NowTicks() - first);
        if (elapsed >= kTrustAfter)
        {
            RemoveMarker();
            log::Info("Spiel-Hooks laufen seit {} Sekunden fehlerfrei.", kTrustAfter.count());
        }
    }

    void EndSession() { RemoveMarker(); }

    std::vector<HookInfo> Snapshot()
    {
        std::scoped_lock lock(g_mutex);
        return g_hooks;
    }

    std::string SkipReason()
    {
        std::scoped_lock lock(g_mutex);
        return g_skipReason;
    }
}
