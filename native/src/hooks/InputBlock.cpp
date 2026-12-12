#include "hooks/InputBlock.h"

#include "core/Log.h"
#include "core/State.h"
#include "hooks/InputHook.h"

#include <MinHook.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>

#if defined(_MSC_VER)
#include <intrin.h>
#define BC_RETURN_ADDRESS() _ReturnAddress()
#else
#define BC_RETURN_ADDRESS() __builtin_return_address(0)
#endif

namespace bc::input
{
    namespace
    {
        uintptr_t g_selfBegin = 0;
        uintptr_t g_selfEnd = 0;

        std::atomic<int> g_cursorX{0};
        std::atomic<int> g_cursorY{0};
        std::atomic<bool> g_hasCursor{false};
        std::atomic<bool> g_centerWhileOpen{false};

        // Kommt der Aufruf aus unserer eigenen DLL (Menü, ImGui, Keystrokes)?
        bool FromUs(void* returnAddress)
        {
            const auto address = reinterpret_cast<uintptr_t>(returnAddress);
            return address >= g_selfBegin && address < g_selfEnd;
        }

        bool Blocking() { return State().menuOpen.load(std::memory_order_relaxed); }

        // Einmal ins Log: "Minecraft nutzt Funktion X".
        void NoteUse(std::atomic<bool>& flag, const char* what)
        {
            if (!flag.exchange(true))
                log::Info("Eingabe: Minecraft nutzt {}.", what);
        }

        // Ein Raw-Input-Ereignis "stummschalten" (siehe InputBlock.h).
        void Neutralize(RAWINPUT* input)
        {
            if (input->header.dwType == RIM_TYPEMOUSE)
            {
                RAWMOUSE& mouse = input->data.mouse;
                if (!(mouse.usFlags & MOUSE_MOVE_ABSOLUTE))
                {
                    mouse.lLastX = 0;
                    mouse.lLastY = 0;
                }
                // Nur "losgelassen" behalten.
                constexpr USHORT kReleases = RI_MOUSE_LEFT_BUTTON_UP | RI_MOUSE_RIGHT_BUTTON_UP |
                                             RI_MOUSE_MIDDLE_BUTTON_UP | RI_MOUSE_BUTTON_4_UP | RI_MOUSE_BUTTON_5_UP;
                mouse.usButtonFlags &= kReleases;
                mouse.usButtonData = 0;
            }
            else if (input->header.dwType == RIM_TYPEKEYBOARD)
            {
                RAWKEYBOARD& keyboard = input->data.keyboard;
                if (!(keyboard.Flags & RI_KEY_BREAK)) // "gedrückt" -> unbekannte Taste
                {
                    keyboard.VKey = 0xFF;
                    keyboard.MakeCode = 0;
                }
            }
        }

        // Während Zoom (Taste C gehalten): Mausrad gehört dem Zoom, nicht der Hotbar.
        void RemoveWheel(RAWINPUT* input)
        {
            if (input->header.dwType != RIM_TYPEMOUSE)
                return;
            RAWMOUSE& mouse = input->data.mouse;
            if (mouse.usButtonFlags & (RI_MOUSE_WHEEL | RI_MOUSE_HWHEEL))
            {
                mouse.usButtonFlags &= ~(RI_MOUSE_WHEEL | RI_MOUSE_HWHEEL);
                mouse.usButtonData = 0;
            }
        }

        bool Zooming() { return State().zoomActive.load(std::memory_order_relaxed); }

        // ------------------------------------------------------------------
        // Kamera beim Zoomen (Cinematic-Glättung und angepasste Empfindlichkeit)
        //
        // Minecraft dreht die Kamera so: Zeiger mit GetCursorPos lesen, Abstand
        // zur Bildmitte nehmen, Zeiger mit SetCursorPos zurück in die Mitte.
        // Wir geben Minecraft nur einen Teil der echten Bewegung (Rest wird
        // gesammelt und in den nächsten Bildern nachgeliefert): weiche Kamera.
        // ------------------------------------------------------------------
        std::atomic<unsigned> g_centerCycle{0}; // zählt SetCursorPos-Aufrufe

        struct CameraSmoothing
        {
            bool active = false;
            unsigned cycle = 0;
            LARGE_INTEGER lastStep{};
            double restX = 0, restY = 0;   // Stufe 1: noch nicht angelaufene Bewegung
            double rest2X = 0, rest2Y = 0; // Stufe 2: angelaufen, gleitet noch nach
            double fracX = 0, fracY = 0; // Nachkommastellen
            LONG lastDx = 0, lastDy = 0; // echte Abweichung beim letzten Aufruf
            LONG outX = 0, outY = 0;     // was Minecraft in diesem Schritt sieht
        };
        CameraSmoothing g_camera;
        SRWLOCK g_cameraLock = SRWLOCK_INIT;

        double SecondsSince(LARGE_INTEGER& last, bool update)
        {
            LARGE_INTEGER now{}, frequency{};
            QueryPerformanceCounter(&now);
            QueryPerformanceFrequency(&frequency);
            const double seconds = last.QuadPart ? double(now.QuadPart - last.QuadPart) / double(frequency.QuadPart)
                                                 : 1.0 / 60.0;
            if (update)
                last = now;
            return seconds;
        }

        void ResetCamera()
        {
            AcquireSRWLockExclusive(&g_cameraLock);
            if (g_camera.active)
                g_camera = CameraSmoothing{};
            ReleaseSRWLockExclusive(&g_cameraLock);
        }

        // Passt den von GetCursorPos gelieferten Punkt an. false = nichts zu tun.
        bool AdjustCameraCursor(POINT* point, int centerX, int centerY)
        {
            const float smoothing = State().zoomCameraSmoothing.load(std::memory_order_relaxed);
            const float sensitivity = State().zoomSensitivity.load(std::memory_order_relaxed);
            const bool wanted = Zooming() && (smoothing > 0.0f || sensitivity < 0.999f);

            AcquireSRWLockExclusive(&g_cameraLock);
            if (!wanted)
            {
                ReleaseSRWLockExclusive(&g_cameraLock);
                ResetCamera();
                return false;
            }

            const LONG dx = point->x - centerX;
            const LONG dy = point->y - centerY;
            const unsigned cycle = g_centerCycle.load();
            const bool first = !g_camera.active;
            // Neuer Schritt: Minecraft hat den Zeiger zurückgesetzt oder es ist Zeit vergangen
            // (mehrere Aufrufe im selben Bild zählen nur einmal).
            const bool newStep = first || cycle != g_camera.cycle || SecondsSince(g_camera.lastStep, false) > 0.003;

            const bool recentered = first || cycle != g_camera.cycle;
            const LONG addX = recentered ? dx : dx - g_camera.lastDx;
            const LONG addY = recentered ? dy : dy - g_camera.lastDy;
            g_camera.restX += addX * sensitivity;
            g_camera.restY += addY * sensitivity;
            g_camera.lastDx = dx;
            g_camera.lastDy = dy;
            g_camera.active = true;

            if (newStep)
            {
                const double dt = std::clamp(SecondsSince(g_camera.lastStep, true), 0.0, 0.1);
                g_camera.cycle = cycle;
                // Zwei Stufen hintereinander, damit die Kamera sanft anläuft (Stufe 1, "ramp")
                // und danach weich ausgleitet (Stufe 2, "smoothing"). Beide geben insgesamt
                // genau die echte Bewegung weiter, nur zeitlich verteilt. 0 = Stufe aus.
                const float ramp = State().zoomCameraRamp.load(std::memory_order_relaxed);
                const double share1 = ramp > 0.0f ? 1.0 - std::exp(-dt * ramp) : 1.0;
                const double share2 = smoothing > 0.0f ? 1.0 - std::exp(-dt * smoothing) : 1.0;
                const double stage1X = g_camera.restX * share1;
                const double stage1Y = g_camera.restY * share1;
                g_camera.restX -= stage1X;
                g_camera.restY -= stage1Y;
                g_camera.rest2X += stage1X;
                g_camera.rest2Y += stage1Y;
                const double moveX = g_camera.rest2X * share2;
                const double moveY = g_camera.rest2Y * share2;
                g_camera.rest2X -= moveX;
                g_camera.rest2Y -= moveY;
                g_camera.fracX += moveX;
                g_camera.fracY += moveY;
                g_camera.outX = static_cast<LONG>(std::lround(g_camera.fracX));
                g_camera.outY = static_cast<LONG>(std::lround(g_camera.fracY));
                g_camera.fracX -= g_camera.outX;
                g_camera.fracY -= g_camera.outY;
            }
            else
            {
                // Gleicher Schritt: Minecraft fragt nochmal, gleiche Antwort.
            }

            point->x = centerX + g_camera.outX;
            point->y = centerY + g_camera.outY;
            ReleaseSRWLockExclusive(&g_cameraLock);
            return true;
        }

        // --- Originale -------------------------------------------------------
        using GetRawInputDataFn = UINT(WINAPI*)(HRAWINPUT, UINT, LPVOID, PUINT, UINT);
        using GetRawInputBufferFn = UINT(WINAPI*)(PRAWINPUT, PUINT, UINT);
        using GetCursorPosFn = BOOL(WINAPI*)(LPPOINT);
        using GetKeyStateFn = SHORT(WINAPI*)(int);

        GetRawInputDataFn g_getRawInputData = nullptr;
        GetRawInputBufferFn g_getRawInputBuffer = nullptr;
        GetCursorPosFn g_getCursorPos = nullptr;
        GetKeyStateFn g_getAsyncKeyState = nullptr;
        GetKeyStateFn g_getKeyState = nullptr;

        std::atomic<bool> g_usedRawData{false}, g_usedRawBuffer{false}, g_usedCursor{false}, g_usedAsync{false},
            g_usedKeyState{false};

        // --- Ersatzfunktionen ------------------------------------------------
        UINT WINAPI HookedGetRawInputData(HRAWINPUT handle, UINT command, LPVOID data, PUINT size, UINT headerSize)
        {
            const UINT result = g_getRawInputData(handle, command, data, size, headerSize);
            if (command == RID_INPUT && data && !FromUs(BC_RETURN_ADDRESS()))
            {
                NoteUse(g_usedRawData, "Raw Input (GetRawInputData)");
                if (result != static_cast<UINT>(-1) && result >= sizeof(RAWINPUTHEADER))
                {
                    if (Blocking())
                        Neutralize(static_cast<RAWINPUT*>(data));
                    else if (Zooming())
                        RemoveWheel(static_cast<RAWINPUT*>(data));
                }
            }
            return result;
        }

        UINT WINAPI HookedGetRawInputBuffer(PRAWINPUT data, PUINT size, UINT headerSize)
        {
            const UINT count = g_getRawInputBuffer(data, size, headerSize);
            if (data && count != static_cast<UINT>(-1) && !FromUs(BC_RETURN_ADDRESS()))
            {
                NoteUse(g_usedRawBuffer, "Raw Input (GetRawInputBuffer)");
                if (Blocking() || Zooming())
                {
                    const bool block = Blocking();
                    RAWINPUT* input = data;
                    for (UINT i = 0; i < count; ++i)
                    {
                        if (block)
                            Neutralize(input);
                        else
                            RemoveWheel(input);
                        // Wie NEXTRAWINPUTBLOCK: nächstes Ereignis, auf 8 Byte ausgerichtet.
                        input = reinterpret_cast<RAWINPUT*>(
                            (reinterpret_cast<uintptr_t>(input) + input->header.dwSize + 7) & ~uintptr_t(7));
                    }
                }
            }
            return count;
        }

        BOOL WINAPI HookedGetCursorPos(LPPOINT point)
        {
            if (!FromUs(BC_RETURN_ADDRESS()))
            {
                NoteUse(g_usedCursor, "GetCursorPos");
                if (Blocking() && point)
                {
                    if (g_centerWhileOpen.load() && g_hasCursor.load())
                    {
                        point->x = g_cursorX.load();
                        point->y = g_cursorY.load();
                    }
                    else
                    {
                        // Weit weg vom Fenster: Minecraft markiert nichts unter dem Mod-Menü.
                        point->x = -32000;
                        point->y = -32000;
                    }
                    return TRUE;
                }

                // Beim Zoomen mit gefangener Maus: Kamera glätten / Empfindlichkeit anpassen.
                const BOOL ok = g_getCursorPos(point);
                if (ok && point && Zooming() && g_hasCursor.load() && IsMouseCapturedByGame())
                    AdjustCameraCursor(point, g_cursorX.load(), g_cursorY.load());
                else
                    ResetCamera();
                return ok;
            }
            return g_getCursorPos(point);
        }

        SHORT WINAPI HookedGetAsyncKeyState(int key)
        {
            if (!FromUs(BC_RETURN_ADDRESS()))
            {
                NoteUse(g_usedAsync, "GetAsyncKeyState");
                if (Blocking())
                    return 0;
            }
            return g_getAsyncKeyState(key);
        }

        SHORT WINAPI HookedGetKeyState(int key)
        {
            if (!FromUs(BC_RETURN_ADDRESS()))
            {
                NoteUse(g_usedKeyState, "GetKeyState");
                if (Blocking())
                    return 0;
            }
            return g_getKeyState(key);
        }

        template <typename T>
        void Hook(HMODULE module, const char* name, void* detour, T& original)
        {
            void* target = module ? reinterpret_cast<void*>(GetProcAddress(module, name)) : nullptr;
            if (!target || MH_CreateHook(target, detour, reinterpret_cast<void**>(&original)) != MH_OK)
                log::Info("Eingabe-Sperre: {} konnte nicht umgeleitet werden.", name);
        }
    }

    void OnMenuOpened(bool gameHadMouse) { g_centerWhileOpen = gameHadMouse; }

    void NoteGameCursorPosition(int x, int y)
    {
        g_cursorX = x;
        g_cursorY = y;
        g_hasCursor = true;
        g_centerCycle.fetch_add(1);
    }

    void InstallInputBlock(HMODULE self)
    {
        // Adressbereich unserer DLL (für FromUs).
        const auto base = reinterpret_cast<uintptr_t>(self);
        const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
        const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
        g_selfBegin = base;
        g_selfEnd = base + nt->OptionalHeader.SizeOfImage;

        const HMODULE user32 = GetModuleHandleW(L"user32.dll");
        Hook(user32, "GetRawInputData", reinterpret_cast<void*>(&HookedGetRawInputData), g_getRawInputData);
        Hook(user32, "GetRawInputBuffer", reinterpret_cast<void*>(&HookedGetRawInputBuffer), g_getRawInputBuffer);
        Hook(user32, "GetCursorPos", reinterpret_cast<void*>(&HookedGetCursorPos), g_getCursorPos);
        Hook(user32, "GetAsyncKeyState", reinterpret_cast<void*>(&HookedGetAsyncKeyState), g_getAsyncKeyState);
        Hook(user32, "GetKeyState", reinterpret_cast<void*>(&HookedGetKeyState), g_getKeyState);

        // GameInput (Mausrad bei neueren Versionen) wird später eingerichtet, siehe GameInputHook.h.
        log::Info("Eingabe-Sperre eingerichtet.");
    }
}
