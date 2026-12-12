#include "hooks/GameInputHook.h"

#include "core/Log.h"
#include "core/State.h"

#include <MinHook.h>
#include <windows.h>
#include <unknwn.h>

#include <array>
#include <atomic>
#include <cstdint>

namespace bc::input
{
    namespace
    {
        // IIDs aus Microsofts GameInput.h (NuGet-Paket Microsoft.GameInput).
        // v2 fragt Minecraft 1.26 an, v0 ist die alte, in Windows eingebaute Version.
        constexpr GUID kIidGameInputV2 = {0xBBAA66D2, 0x837A, 0x40F7, {0xA3, 0x03, 0x91, 0x7D, 0x50, 0x09, 0x55, 0xF4}};
        constexpr GUID kIidGameInputV0 = {0x11BE2A7E, 0x4254, 0x445A, {0x9C, 0x09, 0xFF, 0xC4, 0x0F, 0x00, 0x69, 0x18}};
        constexpr uint32_t kKindMouse = 0x00000020;

        // Aufbau von GameInputMouseState in den beiden Versionen.
        struct MouseStateV0
        {
            uint32_t buttons;
            int64_t positionX, positionY;
            int64_t wheelX, wheelY;
        };
        struct MouseStateV2
        {
            uint32_t buttons;
            uint32_t positions;
            int64_t positionX, positionY;
            int64_t absolutePositionX, absolutePositionY;
            int64_t wheelX, wheelY;
        };

        // Plätze in der vtable (IUnknown belegt 0..2), siehe GameInput.h.
        constexpr int kGameInputGetCurrentReading = 4; // v0 und v2
        constexpr int kReadingGetInputKind = 3;        // v0 und v2
        constexpr int kReadingGetTimestampV0 = 5;      // v0 hat davor GetSequenceNumber
        constexpr int kReadingGetTimestampV2 = 4;
        constexpr int kReadingGetMouseStateV0 = 16;
        constexpr int kReadingGetMouseStateV2 = 14;

        using GetCurrentReadingFn = HRESULT(STDMETHODCALLTYPE*)(void*, uint32_t, void*, void**);
        using GetInputKindFn = uint32_t(STDMETHODCALLTYPE*)(void*);
        using GetTimestampFn = uint64_t(STDMETHODCALLTYPE*)(void*);
        using GetMouseStateFn = bool(STDMETHODCALLTYPE*)(void*, void*);
        using InitializeFn = HRESULT(WINAPI*)(REFIID, void**);
        using CreateFn = HRESULT(WINAPI*)(void**);

        template <typename T>
        T VirtualFunction(void* object, int index)
        {
            return reinterpret_cast<T>((*reinterpret_cast<void***>(object))[index]);
        }

        bool IsExecutable(const void* address)
        {
            MEMORY_BASIC_INFORMATION info{};
            if (!address || !VirtualQuery(address, &info, sizeof(info)) || info.State != MEM_COMMIT)
                return false;
            constexpr DWORD kExec = PAGE_EXECUTE | PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY;
            return (info.Protect & kExec) != 0;
        }

        // ------------------------------------------------------------------
        // Filter: rechnet Scrollen/Bewegung heraus, solange gesperrt wird.
        // GameInput liefert Summen; wir merken uns, wie viel in der Sperrzeit
        // dazukam ("Versatz"), und ziehen das ab.
        // ------------------------------------------------------------------
        struct Filter
        {
            SRWLOCK lock = SRWLOCK_INIT;
            bool hasLast = false;
            uint64_t lastTimestamp = 0;
            int64_t lastWheelX = 0, lastWheelY = 0, lastPosX = 0, lastPosY = 0;
            int64_t offWheelX = 0, offWheelY = 0, offPosX = 0, offPosY = 0;

            void Apply(uint64_t timestamp, uint32_t& buttons, int64_t& posX, int64_t& posY, int64_t& wheelX,
                       int64_t& wheelY)
            {
                const bool menu = State().menuOpen.load(std::memory_order_relaxed);
                const bool hideWheel = menu || State().zoomActive.load(std::memory_order_relaxed);

                AcquireSRWLockExclusive(&lock);
                const bool newer = !hasLast || timestamp > lastTimestamp;
                if (hasLast && newer)
                {
                    if (hideWheel)
                    {
                        offWheelX += wheelX - lastWheelX;
                        offWheelY += wheelY - lastWheelY;
                    }
                    if (menu)
                    {
                        offPosX += posX - lastPosX;
                        offPosY += posY - lastPosY;
                    }
                }
                if (newer)
                {
                    hasLast = true;
                    lastTimestamp = timestamp;
                    lastWheelX = wheelX;
                    lastWheelY = wheelY;
                    lastPosX = posX;
                    lastPosY = posY;
                }
                wheelX -= offWheelX;
                wheelY -= offWheelY;
                posX -= offPosX;
                posY -= offPosY;
                ReleaseSRWLockExclusive(&lock);

                if (menu)
                    buttons = 0;
            }
        };

        // Bis zu 4 umgeleitete Funktionen (GameInput.dll und GameInputRedist.dll, je v0/v2).
        struct Slot
        {
            void* target = nullptr;
            GetMouseStateFn original = nullptr;
            int version = 0;
            Filter filter;
        };
        constexpr int kSlots = 4;
        std::array<Slot, kSlots> g_slots;
        std::atomic<bool> g_usedByGame{false};

        template <int Index>
        bool STDMETHODCALLTYPE GetMouseStateDetour(void* reading, void* state)
        {
            Slot& slot = g_slots[Index];
            const bool ok = slot.original(reading, state);
            if (!ok || !state)
                return ok;

            if (!g_usedByGame.exchange(true))
                log::Info("Eingabe: Minecraft nutzt GameInput (Maus).");

            if (slot.version == 2)
            {
                auto* s = static_cast<MouseStateV2*>(state);
                const uint64_t ts = VirtualFunction<GetTimestampFn>(reading, kReadingGetTimestampV2)(reading);
                slot.filter.Apply(ts, s->buttons, s->positionX, s->positionY, s->wheelX, s->wheelY);
            }
            else
            {
                auto* s = static_cast<MouseStateV0*>(state);
                const uint64_t ts = VirtualFunction<GetTimestampFn>(reading, kReadingGetTimestampV0)(reading);
                slot.filter.Apply(ts, s->buttons, s->positionX, s->positionY, s->wheelX, s->wheelY);
            }
            return ok;
        }

        const std::array<void*, kSlots> kDetours = {
            reinterpret_cast<void*>(&GetMouseStateDetour<0>), reinterpret_cast<void*>(&GetMouseStateDetour<1>),
            reinterpret_cast<void*>(&GetMouseStateDetour<2>), reinterpret_cast<void*>(&GetMouseStateDetour<3>)};

        int g_usedSlots = 0;

        bool AlreadyHooked(void* target)
        {
            for (int i = 0; i < g_usedSlots; ++i)
                if (g_slots[i].target == target)
                    return true;
            return false;
        }

        // Eine GameInput-Instanz der gewünschten Version aus dem Modul holen.
        void* CreateGameInput(HMODULE module, int& version)
        {
            const auto initialize = reinterpret_cast<InitializeFn>(GetProcAddress(module, "GameInputInitialize"));
            const auto create = reinterpret_cast<CreateFn>(GetProcAddress(module, "GameInputCreate"));

            void* gameInput = nullptr;
            if (initialize && SUCCEEDED(initialize(kIidGameInputV2, &gameInput)) && gameInput)
            {
                version = 2;
                return gameInput;
            }
            if (!create)
                return nullptr;

            IUnknown* unknown = nullptr;
            if (FAILED(create(reinterpret_cast<void**>(&unknown))) || !unknown)
                return nullptr;
            if (SUCCEEDED(unknown->QueryInterface(kIidGameInputV2, &gameInput)) && gameInput)
                version = 2;
            else if (SUCCEEDED(unknown->QueryInterface(kIidGameInputV0, &gameInput)) && gameInput)
                version = 0;
            unknown->Release();
            return gameInput;
        }

        enum class Result { NotLoaded, Retry, Done };

        Result TryModule(const wchar_t* name, const char* label)
        {
            const HMODULE module = GetModuleHandleW(name);
            if (!module)
                return Result::NotLoaded;

            int version = -1;
            // Absichtlich nicht freigegeben: Die Instanz bleibt bis zum Spielende bestehen.
            void* gameInput = CreateGameInput(module, version);
            if (!gameInput || version < 0)
            {
                log::Info("GameInput: {} geladen, aber keine passende Schnittstelle gefunden.", label);
                return Result::Done;
            }

            void* reading = nullptr;
            const auto getReading = VirtualFunction<GetCurrentReadingFn>(gameInput, kGameInputGetCurrentReading);
            if (FAILED(getReading(gameInput, kKindMouse, nullptr, &reading)) || !reading)
                return Result::Retry; // noch keine Maus-Ablesung, später nochmal

            Result result = Result::Done;
            const uint32_t kind = VirtualFunction<GetInputKindFn>(reading, kReadingGetInputKind)(reading);
            void* target = VirtualFunction<void*>(
                reading, version == 2 ? kReadingGetMouseStateV2 : kReadingGetMouseStateV0);

            if (!(kind & kKindMouse) || !IsExecutable(target))
            {
                log::Info("GameInput: {} (v{}) sieht unerwartet aus, Mausrad-Sperre über GameInput aus.", label,
                          version);
            }
            else if (AlreadyHooked(target))
            {
                // Gleiche Funktion schon umgeleitet (z. B. beide DLLs teilen sich den Code).
            }
            else if (g_usedSlots >= kSlots)
            {
                log::Info("GameInput: keine freien Plätze mehr für {}.", label);
            }
            else
            {
                // Probe: Liefert die Funktion plausible Werte?
                const auto getMouse = reinterpret_cast<GetMouseStateFn>(target);
                std::array<uint8_t, sizeof(MouseStateV2) + 16> probe{};
                const bool probeOk = getMouse(reading, probe.data());

                Slot& slot = g_slots[g_usedSlots];
                slot.version = version;
                slot.target = target;
                if (!probeOk)
                    log::Info("GameInput: {} (v{}) liefert keine Mausdaten, nicht umgeleitet.", label, version);
                else if (MH_CreateHook(target, kDetours[g_usedSlots], reinterpret_cast<void**>(&slot.original)) !=
                             MH_OK ||
                         MH_EnableHook(target) != MH_OK)
                    log::Info("GameInput: {} (v{}) konnte nicht umgeleitet werden.", label, version);
                else
                {
                    ++g_usedSlots;
                    log::Info("GameInput: {} (v{}) umgeleitet. Mausrad wird beim Zoomen gesperrt.", label, version);
                }
            }

            reinterpret_cast<IUnknown*>(reading)->Release();
            return result;
        }

        struct ModuleTry
        {
            const wchar_t* name;
            const char* label;
            bool done = false;
            int attempts = 0;
        };
        std::array<ModuleTry, 2> g_modules = {
            ModuleTry{L"GameInputRedist.dll", "GameInputRedist.dll"},
            ModuleTry{L"GameInput.dll", "GameInput.dll"},
        };

        ULONGLONG g_nextCheck = 0;
        int g_secondsWithoutModule = 0;
        bool g_reportedMissing = false;
    }

    void TickGameInputHook()
    {
        const ULONGLONG now = GetTickCount64();
        if (now < g_nextCheck)
            return;
        g_nextCheck = now + 1000;

        bool anyLoaded = false;
        for (auto& module : g_modules)
        {
            if (module.done)
            {
                anyLoaded = true;
                continue;
            }
            const Result result = TryModule(module.name, module.label);
            if (result == Result::NotLoaded)
                continue;
            anyLoaded = true;
            if (result == Result::Done || ++module.attempts >= 120)
            {
                if (result == Result::Retry)
                    log::Info("GameInput: {} liefert keine Maus-Ablesung, aufgegeben.", module.label);
                module.done = true;
            }
        }

        if (!anyLoaded && !g_reportedMissing && ++g_secondsWithoutModule >= 60)
        {
            g_reportedMissing = true;
            log::Info("GameInput: nach 60 s nicht geladen. Minecraft nutzt es hier wohl nicht.");
        }
    }
}
