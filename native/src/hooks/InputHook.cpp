#include "hooks/InputHook.h"

#include "core/Log.h"
#include "core/State.h"
#include "hooks/InputBlock.h"

#include <MinHook.h>
#include <imgui_impl_win32.h>

#include <atomic>
#include <chrono>
#include <deque>
#include <mutex>
#include <thread>
#include <vector>

// Von ImGui bereitgestellt, aber absichtlich nicht im Header deklariert.
extern IMGUI_IMPL_API LRESULT ImGui_ImplWin32_WndProcHandler(HWND, UINT, WPARAM, LPARAM);

namespace bc::input
{
    namespace
    {
        using Clock = std::chrono::steady_clock;

        struct PendingMessage
        {
            HWND window;
            UINT message;
            WPARAM wParam;
            LPARAM lParam;
        };

        HMODULE g_self = nullptr;
        std::atomic<HWND> g_window{nullptr};
        WNDPROC g_originalWndProc = nullptr;

        // Nachrichten fürs Menü. Siehe FlushToImGui().
        std::mutex g_queueMutex;
        std::vector<PendingMessage> g_queue;

        // Zeitpunkte der letzten Klicks (für CPS).
        std::mutex g_clickMutex;
        std::deque<Clock::time_point> g_leftClicks;
        std::deque<Clock::time_point> g_rightClicks;

        std::atomic<int> g_wheel{0};

        // Originale von ClipCursor / SetCursorPos (siehe unten).
        using ClipCursorFn = BOOL(WINAPI*)(const RECT*);
        using SetCursorPosFn = BOOL(WINAPI*)(int, int);
        ClipCursorFn g_originalClipCursor = nullptr;
        SetCursorPosFn g_originalSetCursorPos = nullptr;

        bool IsKeyboardMessage(UINT message)
        {
            return message == WM_KEYDOWN || message == WM_SYSKEYDOWN || message == WM_CHAR || message == WM_SYSCHAR;
        }

        bool IsMouseMessage(UINT message)
        {
            switch (message)
            {
            case WM_MOUSEMOVE:
            case WM_LBUTTONDOWN: case WM_LBUTTONDBLCLK:
            case WM_RBUTTONDOWN: case WM_RBUTTONDBLCLK:
            case WM_MBUTTONDOWN: case WM_MBUTTONDBLCLK:
            case WM_XBUTTONDOWN: case WM_XBUTTONDBLCLK:
            case WM_MOUSEWHEEL: case WM_MOUSEHWHEEL:
            // Zeiger-Nachrichten (falls Minecraft die Maus so liest). "Losgelassen" bleibt erlaubt.
            case WM_POINTERDOWN: case WM_POINTERUPDATE:
            case WM_POINTERWHEEL: case WM_POINTERHWHEEL:
                return true;
            default:
                return false;
            }
        }

        // Was Minecraft mit der Maus macht (für IsMouseCapturedByGame).
        std::atomic<long long> g_lastGameCenterCursor{0}; // Zeitpunkt des letzten SetCursorPos
        std::atomic<bool> g_gameClipsCursor{false};        // letzter ClipCursor mit Rechteck?

        long long NowMs()
        {
            return std::chrono::duration_cast<std::chrono::milliseconds>(Clock::now().time_since_epoch()).count();
        }

        bool InsideMenuButton(LPARAM lParam)
        {
            auto& state = State();
            if (!state.menuButtonVisible)
                return false;
            const int x = static_cast<short>(LOWORD(lParam));
            const int y = static_cast<short>(HIWORD(lParam));
            return x >= state.menuButtonLeft && x < state.menuButtonRight && y >= state.menuButtonTop &&
                   y < state.menuButtonBottom;
        }

        // true, solange der Klick auf den Mods-Button noch nicht losgelassen wurde.
        bool g_swallowNextLeftUp = false;

        // ------------------------------------------------------------------
        // Fenster-Nachrichten von Minecraft.
        //
        // Windows schickt jedem Fenster Nachrichten wie "Taste gedrückt" oder
        // "Maus bewegt". Wir setzen unsere Funktion VOR die von Minecraft:
        // Wir sehen jede Nachricht zuerst und entscheiden, ob Minecraft sie bekommt.
        // ------------------------------------------------------------------
        LRESULT CALLBACK HookedWndProc(HWND window, UINT message, WPARAM wParam, LPARAM lParam)
        {
            auto& state = State();
            const bool isRepeat = (lParam & (1 << 30)) != 0;

            if ((message == WM_KEYDOWN || message == WM_SYSKEYDOWN) && !isRepeat)
            {
                // "Drücke eine neue Taste für das Menü" – Escape bricht ab.
                if (state.waitingForKeybind)
                {
                    if (wParam != VK_ESCAPE)
                    {
                        state.menuKey = static_cast<int>(wParam);
                        state.saveRequested = true;
                    }
                    state.waitingForKeybind = false;
                    return 0;
                }

                if (static_cast<int>(wParam) == state.menuKey)
                {
                    SetMenuOpen(!state.menuOpen);
                    return 0;
                }

                if (state.menuOpen && wParam == VK_ESCAPE)
                {
                    SetMenuOpen(false);
                    return 0;
                }
            }

            // Klick auf den Button "Mods" im Start-/Pause-Menü.
            if (!state.menuOpen && message == WM_LBUTTONDOWN && InsideMenuButton(lParam))
            {
                g_swallowNextLeftUp = true;
                SetMenuOpen(true);
                return 0;
            }
            if (message == WM_LBUTTONUP && g_swallowNextLeftUp)
            {
                g_swallowNextLeftUp = false;
                return 0;
            }

            if (state.menuOpen)
            {
                // Für ImGui merken. Verarbeitet wird im Zeichen-Thread (FlushToImGui).
                {
                    std::scoped_lock lock(g_queueMutex);
                    g_queue.push_back({window, message, wParam, lParam});
                }

                // Eingaben gehören jetzt dem Menü, Minecraft bekommt sie nicht.
                // "Losgelassen"-Nachrichten lassen wir durch, sonst läuft die Figur
                // weiter, wenn man beim Öffnen gerade W gedrückt hielt.
                if (IsKeyboardMessage(message) || IsMouseMessage(message))
                    return 0;
                if (message == WM_INPUT)
                    return DefWindowProcW(window, message, wParam, lParam);
            }
            else if (state.zoomActive && (message == WM_POINTERWHEEL || message == WM_MOUSEHWHEEL ||
                                          message == WM_POINTERHWHEEL))
            {
                return 0; // beim Zoomen gehört das Mausrad dem Zoom
            }
            else if (state.zoomActive && message == WM_MOUSEWHEEL)
            {
                // Beim Zoomen stellt das Mausrad die Stärke ein statt die Hotbar zu wechseln.
                g_wheel += GET_WHEEL_DELTA_WPARAM(wParam);
                return 0;
            }

            return CallWindowProcW(g_originalWndProc, window, message, wParam, lParam);
        }

        // ------------------------------------------------------------------
        // Maus-Zähler für CPS.
        //
        // Ein "Low-Level-Maus-Hook" meldet uns jeden echten Klick, egal wie
        // Minecraft die Maus intern ausliest. Das macht den CPS-Zähler
        // unabhängig von Minecraft-Updates. Er braucht einen eigenen Thread
        // mit Nachrichtenschleife.
        // ------------------------------------------------------------------
        LRESULT CALLBACK LowLevelMouseProc(int code, WPARAM wParam, LPARAM lParam)
        {
            // Zoom: Solange die Zoom-Taste gehalten wird, gehört das Mausrad nur dem Zoom.
            // Hier (ganz am Anfang, vor Minecraft) verschlucken wir es, egal auf welchem
            // Weg Minecraft das Mausrad sonst liest. So wechselt die Hotbar nicht mit.
            if (code == HC_ACTION && (wParam == WM_MOUSEWHEEL || wParam == WM_MOUSEHWHEEL) &&
                State().zoomActive && !State().menuOpen && IsGameFocused())
            {
                const auto* info = reinterpret_cast<const MSLLHOOKSTRUCT*>(lParam);
                if (wParam == WM_MOUSEWHEEL)
                    g_wheel += static_cast<short>(HIWORD(info->mouseData));
                return 1;
            }

            if (code == HC_ACTION && (wParam == WM_LBUTTONDOWN || wParam == WM_RBUTTONDOWN))
            {
                const auto* info = reinterpret_cast<const MSLLHOOKSTRUCT*>(lParam);

                // Simulierte Klicks (z. B. von Autoclickern) zählen absichtlich nicht.
                const bool injected = (info->flags & LLMHF_INJECTED) != 0;

                if (!injected && IsGameFocused() && !State().menuOpen)
                {
                    std::scoped_lock lock(g_clickMutex);
                    (wParam == WM_LBUTTONDOWN ? g_leftClicks : g_rightClicks).push_back(Clock::now());
                }
            }
            return CallNextHookEx(nullptr, code, wParam, lParam);
        }

        void MouseHookThread()
        {
            HHOOK hook = SetWindowsHookExW(WH_MOUSE_LL, LowLevelMouseProc, g_self, 0);
            if (!hook)
            {
                log::Info("Maus-Hook konnte nicht gesetzt werden (Fehler {}). CPS bleibt bei 0.", GetLastError());
                return;
            }

            MSG message;
            while (GetMessageW(&message, nullptr, 0, 0) > 0)
            {
                TranslateMessage(&message);
                DispatchMessageW(&message);
            }
            UnhookWindowsHookEx(hook);
        }

        // ------------------------------------------------------------------
        // Mauszeiger freigeben.
        //
        // Im Spiel hält Minecraft den Mauszeiger in der Fenstermitte fest
        // (ClipCursor / SetCursorPos). Solange das Menü offen ist, ignorieren
        // wir diese Aufrufe, damit man die Maus bewegen kann.
        // ------------------------------------------------------------------
        BOOL WINAPI HookedClipCursor(const RECT* rect)
        {
            g_gameClipsCursor = rect != nullptr;
            return g_originalClipCursor(State().menuOpen ? nullptr : rect);
        }

        BOOL WINAPI HookedSetCursorPos(int x, int y)
        {
            g_lastGameCenterCursor = NowMs();
            NoteGameCursorPosition(x, y);
            if (State().menuOpen)
                return TRUE;
            return g_originalSetCursorPos(x, y);
        }

        int CountRecent(std::deque<Clock::time_point>& clicks)
        {
            const auto oneSecondAgo = Clock::now() - std::chrono::seconds(1);
            while (!clicks.empty() && clicks.front() < oneSecondAgo)
                clicks.pop_front();
            return static_cast<int>(clicks.size());
        }
    }

    bool Install(HMODULE self)
    {
        g_self = self;

        std::thread(MouseHookThread).detach();

        // Bei offenem Menü: Raw Input, Mauszeiger und Tastenabfragen fürs Spiel sperren.
        InstallInputBlock(self);

        // Adresse direkt aus user32.dll holen, damit wir die echte Funktion erwischen,
        // die auch Minecraft aufruft.
        const HMODULE user32 = GetModuleHandleW(L"user32.dll");
        auto* clipCursor = reinterpret_cast<LPVOID>(GetProcAddress(user32, "ClipCursor"));
        auto* setCursorPos = reinterpret_cast<LPVOID>(GetProcAddress(user32, "SetCursorPos"));

        const bool clipOk = clipCursor &&
            MH_CreateHook(clipCursor, reinterpret_cast<LPVOID>(&HookedClipCursor),
                          reinterpret_cast<LPVOID*>(&g_originalClipCursor)) == MH_OK;
        const bool posOk = setCursorPos &&
            MH_CreateHook(setCursorPos, reinterpret_cast<LPVOID>(&HookedSetCursorPos),
                          reinterpret_cast<LPVOID*>(&g_originalSetCursorPos)) == MH_OK;

        if (!clipOk || !posOk)
        {
            log::Info("Mauszeiger-Hooks fehlgeschlagen. Das Menü funktioniert, aber die Maus bleibt evtl. gefangen.");
            return false;
        }
        return true;
    }

    void AttachToWindow(HWND window)
    {
        if (g_window.load() == window || !window)
            return;

        g_originalWndProc = reinterpret_cast<WNDPROC>(
            SetWindowLongPtrW(window, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(&HookedWndProc)));
        g_window = window;
        log::Info("Mit Spielfenster verbunden. Menü-Taste: {}", static_cast<char>(State().menuKey.load()));
    }

    HWND GameWindow() { return g_window; }

    bool IsGameFocused()
    {
        const HWND window = g_window;
        return window && GetForegroundWindow() == window;
    }

    bool IsKeyDown(int virtualKey)
    {
        return IsGameFocused() && (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }

    void SetMenuOpen(bool open)
    {
        if (open)
            OnMenuOpened(IsMouseCapturedByGame());
        State().menuOpen = open;
        OnMenuToggled(open);
        if (!open)
            State().saveRequested = true; // Beim Schließen alles speichern.
    }

    bool IsMouseCapturedByGame()
    {
        return g_gameClipsCursor.load() || NowMs() - g_lastGameCenterCursor.load() < 300;
    }

    int ClicksPerSecond(MouseButton button)
    {
        std::scoped_lock lock(g_clickMutex);
        return CountRecent(button == MouseButton::Left ? g_leftClicks : g_rightClicks);
    }

    float ConsumeWheelDelta()
    {
        return static_cast<float>(g_wheel.exchange(0)) / WHEEL_DELTA;
    }

    void FlushToImGui()
    {
        // ImGui ist nicht thread-sicher: Alle ImGui-Aufrufe müssen im Zeichen-Thread
        // passieren. Deshalb sammelt HookedWndProc die Nachrichten nur, und wir
        // geben sie hier – im richtigen Thread – an ImGui weiter.
        std::vector<PendingMessage> pending;
        {
            std::scoped_lock lock(g_queueMutex);
            pending.swap(g_queue);
        }
        for (const auto& m : pending)
            ImGui_ImplWin32_WndProcHandler(m.window, m.message, m.wParam, m.lParam);
    }

    void OnMenuToggled(bool open)
    {
        if (open && g_originalClipCursor)
            g_originalClipCursor(nullptr); // Maus sofort freigeben.
    }
}
