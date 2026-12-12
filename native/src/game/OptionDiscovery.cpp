#include "game/OptionDiscovery.h"

#include "core/Log.h"
#include "core/Paths.h"
#include "game/GameHooks.h"
#include "game/Signatures.h"

#include <MinHook.h>
#include <windows.h>

#include <array>
#include <atomic>
#include <cstdint>
#include <cstring>
#include <fstream>
#include <mutex>
#include <thread>
#include <utility>
#include <vector>

namespace bc::game::discovery
{
    namespace
    {
        // -------------------------------------------------------------------
        // So sehen die Getter aus (Maschinencode am Funktionsanfang).
        // "41 B8 xx xx 00 00" = "mov r8d, <Nummer der Einstellung>".
        // -------------------------------------------------------------------
        struct Family
        {
            const char* pattern;
            size_t idOffset; // wo die Nummer der Einstellung steht
        };

        constexpr Family kFamilies[] = {
            // 1.26.70 (Clang): sub rsp,38; Stack-Cookie; mov rax,[rcx]; mov rax,[rax+8]; lea rdx,[rsp+28]; mov r8d,ID
            {"48 83 EC 38 48 8B 05 ? ? ? ? 48 31 E0 48 89 44 24 30 48 8B 01 48 8B 40 08 48 8D 54 24 28 41 B8 ? ? 00 00 FF 15",
             33},
            // 1.21.110 – 26.0 (und hoffentlich neuer): sub rsp,?; mov rax,[rcx]; lea rdx,[rsp+?]; mov r8d,ID
            {"48 83 EC ? 48 8B 01 48 8D 54 24 ? 41 B8 ? ? 00 00", 14},
            // ältere 1.21.x
            {"48 83 EC 28 80 B9 ? ? 00 00 00 48 8D 54 24 30 48 8B 01 48 8B 40 60 74 38 41 B8", 27},
        };

        constexpr size_t kMaxCandidates = 1024;

        // Vier Parameter werden durchgereicht (wie viele ein Getter auch hat), damit
        // auch Funktionen mit mehr als einem Parameter unverändert weiterlaufen.
        using GetterFn = float (*)(void*, void*, void*, void*);

        struct Candidate
        {
            uint8_t* address = nullptr;
            uint32_t optionId = 0;
            std::atomic<GetterFn> original{nullptr};
            std::atomic<float> minValue{0.0f};
            std::atomic<float> maxValue{0.0f};
            std::atomic<int> calls{0};
            std::atomic<int> role{-1}; // -1 = nur beobachten, sonst Target
            bool noisy = false;        // ändert sich von selbst (z. B. Animation) -> kein Regler
        };

        std::array<Candidate, kMaxCandidates> g_candidates;
        size_t g_candidateCount = 0;
        bool g_scanned = false;
        bool g_hooksInstalled = false;

        std::atomic<bool> g_listening{false};

        // Die ersten Sekunden nach dem Start: Wer sich jetzt schon ändert, obwohl
        // noch niemand einen Regler bewegt, ist kein Regler (Animationen usw.).
        constexpr double kBaselineSeconds = 2.0;
        bool g_inBaseline = false;
        ULONGLONG g_baselineStart = 0;
        std::atomic<Transform> g_transforms[2] = {nullptr, nullptr};

        struct TargetState
        {
            Status status = Status::Idle;
            std::string message;
            int found = -1; // Index in g_candidates
        };
        std::mutex g_mutex;
        TargetState g_targets[2];

        int Index(Target target) { return target == Target::Gamma ? 0 : 1; }

        void AtomicMin(std::atomic<float>& value, float candidate)
        {
            float current = value.load(std::memory_order_relaxed);
            while (candidate < current && !value.compare_exchange_weak(current, candidate)) {}
        }

        void AtomicMax(std::atomic<float>& value, float candidate)
        {
            float current = value.load(std::memory_order_relaxed);
            while (candidate > current && !value.compare_exchange_weak(current, candidate)) {}
        }

        // Ein eigener Hook pro Kandidat: MinHook braucht für jede Funktion eine
        // eigene Ersatzfunktion, damit wir wissen, welches Original aufzurufen ist.
        template <size_t I>
        float CandidateDetour(void* a1, void* a2, void* a3, void* a4)
        {
            Candidate& c = g_candidates[I];
            const float value = c.original.load(std::memory_order_relaxed)(a1, a2, a3, a4);

            const int role = c.role.load(std::memory_order_relaxed);
            if (role >= 0)
            {
                ReportHealthy();
                if (Transform transform = g_transforms[role].load(std::memory_order_relaxed))
                    return transform(value);
                return value;
            }

            if (g_listening.load(std::memory_order_relaxed) && value == value) // value == value: kein NaN
            {
                if (c.calls.fetch_add(1, std::memory_order_relaxed) == 0)
                {
                    c.minValue = value;
                    c.maxValue = value;
                }
                AtomicMin(c.minValue, value);
                AtomicMax(c.maxValue, value);
            }
            return value;
        }

        template <size_t... I>
        constexpr std::array<void*, sizeof...(I)> MakeDetours(std::index_sequence<I...>)
        {
            return {reinterpret_cast<void*>(&CandidateDetour<I>)...};
        }

        const std::array<void*, kMaxCandidates>& Detours()
        {
            static const auto detours = MakeDetours(std::make_index_sequence<kMaxCandidates>{});
            return detours;
        }

        // Liefert die Funktion eine Kommazahl? Getter für Kommazahlen enthalten kurz
        // nach dem Anfang "movss xmm0, [...]" (F3 0F 10). Nur solche nehmen wir:
        // Bei einer Funktion, die etwas anderes zurückgibt, würde unser Hook den
        // Rückgabewert kaputt machen.
        bool ReturnsFloat(const uint8_t* address)
        {
            constexpr size_t kWindow = 0x60;
            if (!IsCodeAddress(address, kWindow))
                return false;
            for (size_t i = 0; i + 3 <= kWindow; ++i)
                if (address[i] == 0xF3 && address[i + 1] == 0x0F && address[i + 2] == 0x10)
                    return true;
            return false;
        }

        bool InstallHooks(std::string& error)
        {
            if (g_hooksInstalled)
                return true;
            if (!HooksAllowed())
            {
                error = SkipReason().empty() ? "Spiel-Hooks sind aus." : SkipReason();
                return false;
            }
            if (g_candidateCount == 0)
            {
                error = "In dieser Minecraft-Version wurden keine Einstellungs-Funktionen gefunden.";
                return false;
            }

            ArmCrashGuard();
            size_t installed = 0;
            for (size_t i = 0; i < g_candidateCount; ++i)
            {
                Candidate& c = g_candidates[i];
                GetterFn original = nullptr;
                if (MH_CreateHook(c.address, Detours()[i], reinterpret_cast<void**>(&original)) != MH_OK)
                    continue;
                c.original = original;
                if (MH_QueueEnableHook(c.address) == MH_OK)
                    ++installed;
            }
            // Alle auf einmal aktivieren: Minecraft wird dafür nur einmal kurz angehalten.
            if (MH_ApplyQueued() != MH_OK)
                installed = 0;
            g_hooksInstalled = true;
            log::Info("Erkennung: {} von {} Beobachtungs-Hooks gesetzt.", installed, g_candidateCount);
            if (installed == 0)
            {
                error = "Beobachtungs-Hooks konnten nicht gesetzt werden.";
                return false;
            }
            return true;
        }

        // Kürzestes Muster ab der Funktion, das genau einmal vorkommt.
        std::string UniquePattern(const uint8_t* address)
        {
            for (size_t length : {18u, 24u, 32u, 40u, 48u})
            {
                if (!IsCodeAddress(address, length))
                    break;
                std::string pattern;
                for (size_t i = 0; i < length; ++i)
                    pattern += std::format("{}{:02X}", i ? " " : "", address[i]);
                if (CountMatches(pattern, 2, nullptr) == 1)
                    return pattern;
            }
            return {};
        }

        // signatures.cfg: alte Zeile für diesen Namen ersetzen.
        void SavePattern(const char* name, const std::string& pattern)
        {
            std::vector<std::string> lines;
            {
                std::ifstream input(paths::SignatureFile());
                std::string line;
                const std::string prefix = std::string(name) + "=";
                while (std::getline(input, line))
                    if (line.rfind(prefix, 0) != 0)
                        lines.push_back(line);
            }
            if (lines.empty())
                lines.push_back("# Von Bedrock Client automatisch erkannt. Name=Muster (? = beliebiges Byte).");
            lines.push_back(std::string(name) + "=" + pattern);

            std::ofstream output(paths::SignatureFile(), std::ios::trunc);
            for (const auto& line : lines)
                output << line << "\n";
        }

        bool AlreadyCandidate(const uint8_t* address)
        {
            for (size_t i = 0; i < g_candidateCount; ++i)
                if (g_candidates[i].address == address)
                    return true;
            return false;
        }

        // -------------------------------------------------------------------
        // Allgemeines Muster (falls Minecraft die Getter umgebaut hat, wie bei 1.26.70):
        // Kurze Funktionen, die mit "movss xmm0, [reg+x]; add rsp, x; ret" enden
        // (= liefern eine Kommazahl) und eine Nummer in r8d/edx laden (= Einstellung).
        // Den Funktionsanfang erkennen wir an den Füllbytes CC davor.
        // -------------------------------------------------------------------
        void AddBroadCandidates()
        {
            for (void* match : FindAll("F3 0F 10 ? ? 48 83 C4 ? C3", 200000))
            {
                if (g_candidateCount >= kMaxCandidates)
                    return;
                const auto* tail = static_cast<const uint8_t*>(match);
                const uint8_t modrm = tail[3];
                // movss xmm0, [reg+disp8]: mod = 01, Ziel = xmm0, kein SIB-Byte.
                if ((modrm & 0xF8) != 0x40 || modrm == 0x44)
                    continue;

                // Rückwärts bis zu den Füllbytes (höchstens 0x80 Bytes).
                const uint8_t* start = nullptr;
                for (size_t back = 4; back <= 0x80; ++back)
                {
                    const uint8_t* p = tail - back;
                    if (!IsCodeAddress(p - 2, 2))
                        break;
                    if (p[-1] == 0xCC && p[-2] == 0xCC)
                    {
                        start = p;
                        break;
                    }
                }
                if (!start)
                    continue;

                // Typischer Anfang: sub rsp,x | push rbx; sub rsp,x | mov [rsp+x],rbx
                const bool prologue = (start[0] == 0x48 && start[1] == 0x83 && start[2] == 0xEC) ||
                                      (start[0] == 0x40 && start[1] == 0x53 && start[2] == 0x48 && start[3] == 0x83) ||
                                      (start[0] == 0x48 && start[1] == 0x89 && start[2] == 0x5C && start[3] == 0x24);
                if (!prologue)
                    continue;

                // Lädt eine Nummer: mov r8d, imm32 (41 B8) oder mov edx, imm32 (BA), oberes Wort 0.
                uint32_t id = 0;
                bool hasId = false;
                for (const uint8_t* p = start; p + 6 <= tail && !hasId; ++p)
                {
                    if (p[0] == 0x41 && p[1] == 0xB8 && p[4] == 0 && p[5] == 0)
                    {
                        std::memcpy(&id, p + 2, sizeof(id));
                        hasId = true;
                    }
                    else if (p[0] == 0xBA && p[3] == 0 && p[4] == 0)
                    {
                        std::memcpy(&id, p + 1, sizeof(id));
                        hasId = true;
                    }
                }
                if (!hasId || AlreadyCandidate(start))
                    continue;

                Candidate& c = g_candidates[g_candidateCount++];
                c.address = const_cast<uint8_t*>(start);
                c.optionId = id;
            }
        }

        // -------------------------------------------------------------------
        // Diagnose für die Entwicklung: %AppData%\BedrockClient\diagnose.txt
        // Wo stehen die Namen der Einstellungen ("gfx_gamma", ...) und welcher Code
        // benutzt sie? Damit lassen sich neue Muster bauen, ohne die .exe zu haben.
        // -------------------------------------------------------------------
        std::string HexDump(const uint8_t* address, size_t length)
        {
            std::string text;
            for (size_t i = 0; i < length; ++i)
                text += std::format("{:02X} ", address[i]);
            return text;
        }

        void WriteDiagnosis()
        {
            std::ofstream out(paths::DataDirectory() / L"diagnose.txt", std::ios::trunc);
            out << "Bedrock Client Diagnose\n";
            out << "Kandidaten: " << g_candidateCount << "\n";
            out << DescribeModule() << "\n";

            const uintptr_t base = ModuleBase();
            for (const char* name : {"gfx_gamma", "gfx_field_of_view", "gamma", "brightness", "options.gamma", "options.fov"})
            {
                const auto strings = FindString(name, 4);
                out << "== " << name << ": " << strings.size() << " Fundstelle(n)\n";
                for (const void* text : strings)
                {
                    out << std::format("  Text bei +{:#x}\n", reinterpret_cast<uintptr_t>(text) - base);
                    for (const void* ref : FindRipReferences(text, 6))
                    {
                        const auto* p = static_cast<const uint8_t*>(ref);
                        out << std::format("    Code bei +{:#x}\n", reinterpret_cast<uintptr_t>(p) - base);
                        if (IsCodeAddress(p - 96, 96 + 64))
                            out << "      vorher:  " << HexDump(p - 96, 96) << "\n      ab hier: " << HexDump(p, 64)
                                << "\n";
                    }
                }
            }

            out << "\n== Erste Kandidaten (Anfang der Funktion)\n";
            for (size_t i = 0; i < g_candidateCount && i < 40; ++i)
                out << std::format("  +{:#x} Nr. {:#x}: ", reinterpret_cast<uintptr_t>(g_candidates[i].address) - base,
                                   g_candidates[i].optionId)
                    << HexDump(g_candidates[i].address, 40) << "\n";
            log::Info("Diagnose geschrieben: %AppData%\\BedrockClient\\diagnose.txt");
        }

        // Passen die Beobachtungen zu diesem Regler?
        bool Matches(Target target, float minValue, float maxValue)
        {
            if (target == Target::Gamma)
                return minValue >= -0.001f && maxValue <= 1.001f && minValue <= 0.1f && maxValue >= 0.9f;
            return minValue >= 20.0f && maxValue <= 130.0f && minValue <= 45.0f && maxValue >= 95.0f;
        }
    }

    const char* SignatureName(Target target)
    {
        return target == Target::Gamma ? "Options::getGamma" : "Options::getFieldOfView";
    }

    void Scan()
    {
        if (g_scanned)
            return;
        g_scanned = true;

        {
            const std::string module = DescribeModule();
            log::Info("Minecraft.exe: {}", module.substr(0, module.find('\n')));
        }

        std::string ids;
        for (const Family& family : kFamilies)
        {
            for (void* match : FindAll(family.pattern, 4096))
            {
                if (g_candidateCount >= kMaxCandidates)
                    break;
                auto* address = static_cast<uint8_t*>(match);
                if (!ReturnsFloat(address))
                    continue;
                Candidate& c = g_candidates[g_candidateCount++];
                c.address = address;
                std::memcpy(&c.optionId, address + family.idOffset, sizeof(c.optionId));
                if (ids.size() < 400)
                    ids += std::format(" {:#x}", c.optionId);
            }
        }
        const size_t exact = g_candidateCount;
        AddBroadCandidates();
        log::Info("Erkennung: {} Funktionen nach bekanntem Muster, {} nach allgemeinem Muster.", exact,
                  g_candidateCount - exact);
        // Im Hintergrund: Das Durchsuchen dauert ein bis zwei Sekunden und soll das Menü nicht aufhalten.
        std::thread(WriteDiagnosis).detach();
        log::Info("Erkennung: {} Einstellungs-Funktionen (Kommazahl) gefunden{}. Nummern:{}", g_candidateCount,
                  g_candidateCount >= kMaxCandidates ? " (Obergrenze erreicht)" : "", ids.empty() ? " keine" : ids);
    }

    void SetTransform(Target target, Transform transform) { g_transforms[Index(target)] = transform; }

    void Start(Target target)
    {
        std::string error;
        const bool ok = InstallHooks(error);

        std::scoped_lock lock(g_mutex);
        TargetState& state = g_targets[Index(target)];
        if (state.status == Status::Found)
            return;
        if (!ok)
        {
            state.status = Status::Failed;
            state.message = error;
            log::Info("Erkennung ({}) nicht möglich: {}", SignatureName(target), error);
            return;
        }

        // Beobachtungen zurücksetzen, erst Ruhephase, dann lauschen.
        for (size_t i = 0; i < g_candidateCount; ++i)
        {
            g_candidates[i].calls = 0;
            g_candidates[i].noisy = false;
        }
        g_inBaseline = true;
        g_baselineStart = GetTickCount64();
        state.status = Status::Listening;
        state.message.clear();
        g_listening = true;
        log::Info("Erkennung ({}) gestartet.", SignatureName(target));
    }

    void Cancel(Target target)
    {
        std::scoped_lock lock(g_mutex);
        TargetState& state = g_targets[Index(target)];
        if (state.status == Status::Listening)
            state.status = Status::Idle;
        g_listening = g_targets[0].status == Status::Listening || g_targets[1].status == Status::Listening;
    }

    Status GetStatus(Target target)
    {
        std::scoped_lock lock(g_mutex);
        return g_targets[Index(target)].status;
    }

    std::string Message(Target target)
    {
        std::scoped_lock lock(g_mutex);
        return g_targets[Index(target)].message;
    }

    bool IsActive(Target target)
    {
        std::scoped_lock lock(g_mutex);
        return g_targets[Index(target)].status == Status::Found;
    }

    void Tick()
    {
        if (!g_listening.load())
            return;

        std::scoped_lock lock(g_mutex);
        if (g_inBaseline)
        {
            if (GetTickCount64() - g_baselineStart < static_cast<ULONGLONG>(kBaselineSeconds * 1000))
                return;
            size_t noisy = 0;
            for (size_t i = 0; i < g_candidateCount; ++i)
            {
                Candidate& c = g_candidates[i];
                if (c.calls.load() > 0 && c.maxValue.load() - c.minValue.load() > 0.0001f)
                {
                    c.noisy = true;
                    ++noisy;
                }
                c.calls = 0;
            }
            g_inBaseline = false;
            log::Info("Erkennung: Ruhephase vorbei, {} Funktionen ändern sich von selbst und werden ignoriert.", noisy);
            return;
        }
        for (Target target : {Target::Gamma, Target::FieldOfView})
        {
            TargetState& state = g_targets[Index(target)];
            if (state.status != Status::Listening)
                continue;

            int match = -1;
            int matches = 0;
            std::string matchList;
            for (size_t i = 0; i < g_candidateCount; ++i)
            {
                const Candidate& c = g_candidates[i];
                if (c.role >= 0 || c.noisy || c.calls.load() < 2)
                    continue;
                if (Matches(target, c.minValue.load(), c.maxValue.load()))
                {
                    match = static_cast<int>(i);
                    ++matches;
                    if (matches <= 6)
                        matchList += std::format(" [+{:#x} Nr. {:#x}: {} bis {}]",
                                                 reinterpret_cast<uintptr_t>(c.address) - ModuleBase(), c.optionId,
                                                 c.minValue.load(), c.maxValue.load());
                }
            }
            if (matches == 0)
                continue;
            if (matches > 1)
            {
                // Zwei Getter haben sich gleich verhalten: lieber nichts raten.
                state.status = Status::Failed;
                state.message = "Mehrere Einstellungen passen, das Ergebnis wäre geraten. Bitte nur diesen einen Regler bewegen und erneut versuchen.";
                log::Info("Erkennung ({}): {} Kandidaten passen, abgebrochen:{}", SignatureName(target), matches, matchList);
                continue;
            }

            Candidate& c = g_candidates[match];
            c.role = Index(target);
            state.status = Status::Found;
            state.found = match;

            const std::string pattern = UniquePattern(c.address);
            if (pattern.empty())
            {
                state.message = "Erkannt und in dieser Sitzung aktiv. Speichern ging nicht (Muster nicht eindeutig) - nach einem Neustart erneut erkennen.";
            }
            else
            {
                SavePattern(SignatureName(target), pattern);
                state.message = "Erkannt, aktiv und gespeichert. Ab dem nächsten Start automatisch.";
            }
            log::Info("Erkennung ({}): gefunden, Einstellung {:#x}, Werte {} bis {}. Muster: {}", SignatureName(target),
                      c.optionId, c.minValue.load(), c.maxValue.load(), pattern.empty() ? "(keins)" : pattern);
        }
        g_listening = g_targets[0].status == Status::Listening || g_targets[1].status == Status::Listening;
    }
}
