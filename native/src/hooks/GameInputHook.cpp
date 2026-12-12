#include "hooks/GameInputHook.h"

#include "core/Log.h"
#include "core/State.h"

#include <MinHook.h>
#include <windows.h>
#include <unknwn.h>

#include <algorithm>
#include <array>
#include <cmath>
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
        constexpr int kReadingGetDeviceV0 = 6;
        constexpr int kReadingGetDeviceV2 = 5;
        constexpr int kReadingGetMouseStateV0 = 16;
        constexpr int kReadingGetMouseStateV2 = 14;

        using GetCurrentReadingFn = HRESULT(STDMETHODCALLTYPE*)(void*, uint32_t, void*, void**);
        using GetInputKindFn = uint32_t(STDMETHODCALLTYPE*)(void*);
        using GetTimestampFn = uint64_t(STDMETHODCALLTYPE*)(void*);
        using GetDeviceFn = void(STDMETHODCALLTYPE*)(void*, void**);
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
        //
        // GameInput liefert Summen ("bisher insgesamt so weit gescrollt"). Wir
        // merken uns, wie viel in der Sperrzeit dazukam ("Versatz"), und ziehen es ab.
        //
        // Wichtig (Test 2: Hotbar sprang 2 Felder):
        //   - Pro Gerät getrennt rechnen. Jedes Mausgerät hat eigene Summen.
        //   - Fragt Minecraft eine ältere Ablesung noch einmal ab, bekommt sie
        //     den Versatz von damals (Verlauf nach Zeitstempel), nicht den
        //     aktuellen. Sonst sieht Minecraft dazwischen ein "Scrollen".
        // ------------------------------------------------------------------
        struct Offsets
        {
            int64_t wheelX = 0, wheelY = 0, posX = 0, posY = 0;
        };

        struct DeviceFilter
        {
            void* device = nullptr;
            bool hasLast = false;
            uint64_t lastTimestamp = 0;
            int64_t lastWheelX = 0, lastWheelY = 0, lastPosX = 0, lastPosY = 0;
            Offsets current;
            int64_t loggedRaw = 0, loggedOut = 0; // Diagnose
            int64_t reportedPosX = 0, reportedPosY = 0; // was Minecraft zuletzt als Position bekam

            // Kamera beim Zoomen (Cinematic / Empfindlichkeit), siehe ApplyCamera.
            bool cameraActive = false;
            LARGE_INTEGER cameraLastStep{};
            double rest1X = 0, rest1Y = 0; // Stufe 1: noch nicht angelaufen
            double rest2X = 0, rest2Y = 0; // Stufe 2: gleitet noch nach
            double fracX = 0, fracY = 0;   // Nachkommastellen

            void ResetCamera()
            {
                cameraActive = false;
                cameraLastStep = {};
                rest1X = rest1Y = rest2X = rest2Y = fracX = fracY = 0;
            }

            // Verlauf: ab welchem Zeitstempel welcher Versatz galt (Ringpuffer).
            static constexpr int kHistory = 128;
            std::array<uint64_t, kHistory> historyTs{};
            std::array<Offsets, kHistory> history{};
            int historyCount = 0;
            int historyNext = 0;

            void Push(uint64_t timestamp)
            {
                historyTs[historyNext] = timestamp;
                history[historyNext] = current;
                historyNext = (historyNext + 1) % kHistory;
                historyCount = std::min(historyCount + 1, kHistory);
            }

            // Versatz, der zum Zeitpunkt "timestamp" galt.
            Offsets At(uint64_t timestamp) const
            {
                const Offsets* best = nullptr;
                uint64_t bestTs = 0;
                const Offsets* oldest = nullptr;
                uint64_t oldestTs = UINT64_MAX;
                for (int i = 0; i < historyCount; ++i)
                {
                    const uint64_t ts = historyTs[i];
                    if (ts <= timestamp && (!best || ts >= bestTs))
                    {
                        best = &history[i];
                        bestTs = ts;
                    }
                    if (ts < oldestTs)
                    {
                        oldest = &history[i];
                        oldestTs = ts;
                    }
                }
                if (best)
                    return *best;
                return oldest ? *oldest : current;
            }
        };

        SRWLOCK g_filterLock = SRWLOCK_INIT;
        constexpr int kDevices = 8;
        std::array<DeviceFilter, kDevices> g_devices;
        int g_deviceCount = 0;
        int g_debugLines = 0; // Diagnose-Zeilen in mods.log (begrenzt)

        DeviceFilter& FilterFor(void* device)
        {
            for (int i = 0; i < g_deviceCount; ++i)
                if (g_devices[i].device == device)
                    return g_devices[i];
            if (g_deviceCount < kDevices)
            {
                g_devices[g_deviceCount].device = device;
                return g_devices[g_deviceCount++];
            }
            return g_devices[kDevices - 1]; // sehr unwahrscheinlich
        }

        // ------------------------------------------------------------------
        // Kamera beim Zoomen
        //
        // Minecraft dreht die Kamera mit der Differenz der GameInput-Position zum
        // letzten Aufruf (gefunden in Minecraft 1.26.70: GetCurrentReading, dann
        // GetMouseState, dann "Position minus letzte Position"). Wir geben die echte
        // Bewegung zeitlich verteilt weiter:
        //   Stufe 1 ("Sanfter Anlauf") und Stufe 2 ("Nachgleiten") sind zwei weiche
        //   Filter hintereinander. Insgesamt kommt genau die echte Bewegung an,
        //   nur sanft beginnend und langsam auslaufend (wie Zoomify / Java-Cinematic).
        //   Die Empfindlichkeit skaliert die Bewegung vorher.
        // ------------------------------------------------------------------
        void ApplyCamera(DeviceFilter& f, int64_t deltaX, int64_t deltaY, int64_t& outX, int64_t& outY)
        {
            const float smoothing = State().zoomCameraSmoothing.load(std::memory_order_relaxed);
            const float ramp = State().zoomCameraRamp.load(std::memory_order_relaxed);
            const float sensitivity = State().zoomSensitivity.load(std::memory_order_relaxed);

            f.rest1X += static_cast<double>(deltaX) * sensitivity;
            f.rest1Y += static_cast<double>(deltaY) * sensitivity;

            LARGE_INTEGER now{}, frequency{};
            QueryPerformanceCounter(&now);
            QueryPerformanceFrequency(&frequency);
            double dt = f.cameraActive && f.cameraLastStep.QuadPart
                            ? double(now.QuadPart - f.cameraLastStep.QuadPart) / double(frequency.QuadPart)
                            : 1.0 / 60.0;
            dt = std::clamp(dt, 0.0, 0.1);
            f.cameraLastStep = now;
            f.cameraActive = true;

            const double share1 = ramp > 0.0f ? 1.0 - std::exp(-dt * ramp) : 1.0;
            const double share2 = smoothing > 0.0f ? 1.0 - std::exp(-dt * smoothing) : 1.0;
            const double stage1X = f.rest1X * share1, stage1Y = f.rest1Y * share1;
            f.rest1X -= stage1X;
            f.rest1Y -= stage1Y;
            f.rest2X += stage1X;
            f.rest2Y += stage1Y;
            const double moveX = f.rest2X * share2, moveY = f.rest2Y * share2;
            f.rest2X -= moveX;
            f.rest2Y -= moveY;
            f.fracX += moveX;
            f.fracY += moveY;
            outX = static_cast<int64_t>(std::llround(f.fracX));
            outY = static_cast<int64_t>(std::llround(f.fracY));
            f.fracX -= static_cast<double>(outX);
            f.fracY -= static_cast<double>(outY);
        }

        void ApplyFilter(void* device, uint64_t timestamp, uint32_t& buttons, int64_t& posX, int64_t& posY,
                         int64_t& wheelX, int64_t& wheelY)
        {
            const bool menu = State().menuOpen.load(std::memory_order_relaxed);
            const bool zoom = State().zoomActive.load(std::memory_order_relaxed);
            const bool hideWheel = menu || zoom;
            const bool camera = zoom && !menu &&
                                (State().zoomCameraSmoothing.load(std::memory_order_relaxed) > 0.0f ||
                                 State().zoomSensitivity.load(std::memory_order_relaxed) < 0.999f);

            AcquireSRWLockExclusive(&g_filterLock);
            DeviceFilter& f = FilterFor(device);
            const int64_t rawWheel = wheelY;
            Offsets use;
            if (!f.hasLast || timestamp >= f.lastTimestamp)
            {
                // Aktuelle Ablesung (neu oder nochmal abgefragt).
                const bool fresh = !f.hasLast || timestamp > f.lastTimestamp;
                int64_t deltaX = 0, deltaY = 0;
                if (fresh)
                {
                    if (f.hasLast)
                    {
                        if (hideWheel)
                        {
                            f.current.wheelX += wheelX - f.lastWheelX;
                            f.current.wheelY += wheelY - f.lastWheelY;
                        }
                        deltaX = posX - f.lastPosX;
                        deltaY = posY - f.lastPosY;
                    }
                    else
                    {
                        f.reportedPosX = posX;
                        f.reportedPosY = posY;
                    }
                    f.hasLast = true;
                    f.lastTimestamp = timestamp;
                    f.lastWheelX = wheelX;
                    f.lastWheelY = wheelY;
                    f.lastPosX = posX;
                    f.lastPosY = posY;
                }

                if (menu)
                {
                    f.current.posX += deltaX;
                    f.current.posY += deltaY;
                    f.ResetCamera();
                }
                else if (camera)
                {
                    int64_t outX = 0, outY = 0;
                    ApplyCamera(f, deltaX, deltaY, outX, outY);
                    f.current.posX = posX - (f.reportedPosX + outX);
                    f.current.posY = posY - (f.reportedPosY + outY);
                }
                else if (f.cameraActive)
                    f.ResetCamera(); // Rest verwerfen, Versatz bleibt (kein Sprung)

                f.reportedPosX = posX - f.current.posX;
                f.reportedPosY = posY - f.current.posY;

                if (fresh)
                    f.Push(timestamp);
                else
                    f.history[(f.historyNext + DeviceFilter::kHistory - 1) % DeviceFilter::kHistory] = f.current;
                use = f.current;
            }
            else
                use = f.At(timestamp);

            wheelX -= use.wheelX;
            wheelY -= use.wheelY;
            posX -= use.posX;
            posY -= use.posY;

            // Diagnose: die ersten Mausrad-Ablesungen beim Zoomen ins Log.
            const bool log = zoom && g_debugLines < 12 && (rawWheel != f.loggedRaw || wheelY != f.loggedOut);
            if (log)
                ++g_debugLines;
            f.loggedRaw = rawWheel;
            f.loggedOut = wheelY;
            const int deviceIndex = static_cast<int>(&f - g_devices.data());
            ReleaseSRWLockExclusive(&g_filterLock);

            if (log)
                log::Info("GameInput-Diagnose: Gerät {} t={} Rad roh={} an Minecraft={}", deviceIndex, timestamp,
                          rawWheel, wheelY);
            if (menu)
                buttons = 0;
        }

        // Bis zu 4 umgeleitete Funktionen (GameInput.dll und GameInputRedist.dll, je v0/v2).
        struct Slot
        {
            void* target = nullptr;
            GetMouseStateFn original = nullptr;
            int version = 0;
        };
        constexpr int kSlots = 4;
        std::array<Slot, kSlots> g_slots;
        std::atomic<bool> g_usedByGame{false};

        // Zu welchem Gerät gehört die Ablesung? Nur der Zeiger zählt (als Schlüssel).
        void* DeviceOf(void* reading, int index)
        {
            IUnknown* device = nullptr;
            VirtualFunction<GetDeviceFn>(reading, index)(reading, reinterpret_cast<void**>(&device));
            if (device)
                device->Release(); // GetDevice zählt hoch; das Gerät lebt trotzdem weiter
            return device;
        }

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
                void* device = DeviceOf(reading, kReadingGetDeviceV2);
                ApplyFilter(device, ts, s->buttons, s->positionX, s->positionY, s->wheelX, s->wheelY);
            }
            else
            {
                auto* s = static_cast<MouseStateV0*>(state);
                const uint64_t ts = VirtualFunction<GetTimestampFn>(reading, kReadingGetTimestampV0)(reading);
                void* device = DeviceOf(reading, kReadingGetDeviceV0);
                ApplyFilter(device, ts, s->buttons, s->positionX, s->positionY, s->wheelX, s->wheelY);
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
