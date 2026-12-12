#include "hooks/InputBlock.h"

#include "core/Log.h"
#include "core/State.h"

#include <MinHook.h>

#include <atomic>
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

        // Nur zur Info: Nutzt Minecraft Microsofts "GameInput"? Das sperren wir (noch) nicht.
        const bool gameInput = GetModuleHandleW(L"GameInput.dll") != nullptr;
        log::Info("Eingabe-Sperre eingerichtet. GameInput.dll geladen: {}.", gameInput ? "ja" : "nein");
    }
}
