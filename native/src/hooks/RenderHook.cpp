// ===========================================================================
// RenderHook – wie unser Menü ins Spielbild kommt
//
// Jedes Spiel ruft pro Bild einmal IDXGISwapChain::Present auf ("zeige das
// fertige Bild an"). Wir leiten diese Funktion mit MinHook auf unsere eigene
// um. Darin zeichnen wir mit Dear ImGui das Menü und die Overlays oben auf das
// fertige Bild und rufen danach das echte Present auf.
//
// Minecraft benutzt meistens DirectX 12, auf älteren PCs DirectX 11. Damit wir
// nicht zwei komplette Zeichenwege pflegen müssen, zeichnen wir immer mit
// DirectX 11. Bei DirectX 12 nutzen wir "D3D11On12": eine offizielle Brücke von
// Microsoft, mit der man DirectX-11-Befehle auf einem DirectX-12-Gerät ausführt.
//
// Diese Technik hängt NUR an DirectX/Windows, nicht an Minecraft-Interna.
// Deshalb übersteht sie Minecraft-Updates in der Regel.
// ===========================================================================
#include "hooks/RenderHook.h"
#include "hooks/GameInputHook.h"

#include "core/Log.h"
#include "core/State.h"
#include "game/GameHooks.h"
#include "game/OptionDiscovery.h"
#include "hooks/InputHook.h"
#include "mods/ModManager.h"
#include "ui/ModMenu.h"
#include "ui/Style.h"

#include <MinHook.h>
#include <d3d11on12.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <imgui.h>
#include <imgui_impl_dx11.h>
#include <imgui_impl_win32.h>

#include <atomic>
#include <vector>

namespace bc::render
{
    namespace
    {
        // --- Typen der Original-Funktionen ---------------------------------
        using PresentFn = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*, UINT, UINT);
        using Present1Fn = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
        using ResizeBuffersFn = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT);
        using ResizeBuffers1Fn = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain3*, UINT, UINT, UINT, DXGI_FORMAT, UINT,
                                                             const UINT*, IUnknown* const*);
        using ExecuteCommandListsFn = void(STDMETHODCALLTYPE*)(ID3D12CommandQueue*, UINT, ID3D12CommandList* const*);

        PresentFn g_originalPresent = nullptr;
        Present1Fn g_originalPresent1 = nullptr;
        ResizeBuffersFn g_originalResizeBuffers = nullptr;
        ResizeBuffers1Fn g_originalResizeBuffers1 = nullptr;
        ExecuteCommandListsFn g_originalExecuteCommandLists = nullptr;

        // Die Befehlswarteschlange von Minecraft (nur DirectX 12). D3D11On12 braucht sie.
        std::atomic<ID3D12CommandQueue*> g_commandQueue{nullptr};

        // Ein Bildpuffer der Swapchain mit unserem "Zeichenziel" darauf.
        struct BackBuffer
        {
            ID3D11Resource* resource = nullptr; // bei DX12: die "eingepackte" DX12-Ressource
            ID3D11RenderTargetView* renderTarget = nullptr;
        };

        struct Graphics
        {
            IDXGISwapChain* swapChain = nullptr; // nicht AddRef'd, nur zum Vergleichen
            bool isD3D12 = false;
            ID3D11Device* device = nullptr;
            ID3D11DeviceContext* context = nullptr;
            ID3D11On12Device* device11On12 = nullptr;
            std::vector<BackBuffer> backBuffers;
            UINT width = 0;
            UINT height = 0;
            DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;
            bool imguiReady = false;
            bool failed = false; // nach einem Fehler nicht jedes Bild neu versuchen
        };

        Graphics g;
        thread_local bool t_insidePresent = false;

        template <typename T>
        void SafeRelease(T*& pointer)
        {
            if (pointer)
            {
                pointer->Release();
                pointer = nullptr;
            }
        }

        // ------------------------------------------------------------------
        // Bildpuffer anlegen / freigeben
        // ------------------------------------------------------------------
        void ReleaseBackBuffers()
        {
            for (auto& buffer : g.backBuffers)
            {
                SafeRelease(buffer.renderTarget);
                SafeRelease(buffer.resource);
            }
            g.backBuffers.clear();

            if (g.context)
            {
                g.context->OMSetRenderTargets(0, nullptr, nullptr);
                g.context->ClearState();
                g.context->Flush(); // D3D11On12: gibt die DX12-Puffer wirklich frei
            }
        }

        bool CreateBackBuffers(IDXGISwapChain* swapChain)
        {
            DXGI_SWAP_CHAIN_DESC desc{};
            swapChain->GetDesc(&desc);
            g.width = desc.BufferDesc.Width;
            g.height = desc.BufferDesc.Height;
            g.format = desc.BufferDesc.Format;

            const UINT count = g.isD3D12 ? desc.BufferCount : 1;
            g.backBuffers.resize(count);

            for (UINT i = 0; i < count; ++i)
            {
                auto& buffer = g.backBuffers[i];

                if (g.isD3D12)
                {
                    ID3D12Resource* resource12 = nullptr;
                    if (FAILED(swapChain->GetBuffer(i, IID_PPV_ARGS(&resource12))))
                        return false;

                    // DX12-Puffer für DX11 "einpacken".
                    D3D11_RESOURCE_FLAGS flags{};
                    flags.BindFlags = D3D11_BIND_RENDER_TARGET;
                    const HRESULT hr = g.device11On12->CreateWrappedResource(
                        resource12, &flags, D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_PRESENT,
                        IID_PPV_ARGS(&buffer.resource));
                    resource12->Release();
                    if (FAILED(hr))
                        return false;
                }
                else if (FAILED(swapChain->GetBuffer(0, IID_PPV_ARGS(&buffer.resource))))
                {
                    return false;
                }

                if (FAILED(g.device->CreateRenderTargetView(buffer.resource, nullptr, &buffer.renderTarget)))
                    return false;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // Einmalige Einrichtung beim ersten Bild
        // ------------------------------------------------------------------
        void ShutdownGraphics()
        {
            ReleaseBackBuffers();
            if (g.imguiReady)
                ImGui_ImplDX11_Shutdown();
            g.imguiReady = false;
            SafeRelease(g.device11On12);
            SafeRelease(g.context);
            SafeRelease(g.device);
            g.swapChain = nullptr;
        }

        HWND FindGameWindow(IDXGISwapChain* swapChain)
        {
            DXGI_SWAP_CHAIN_DESC desc{};
            swapChain->GetDesc(&desc);
            if (desc.OutputWindow)
                return desc.OutputWindow;

            // Ersatzweg: das größte sichtbare Fenster unseres Prozesses.
            struct Search { DWORD pid; HWND best; LONG area; } search{GetCurrentProcessId(), nullptr, 0};
            EnumWindows(
                [](HWND window, LPARAM param) -> BOOL
                {
                    auto* s = reinterpret_cast<Search*>(param);
                    DWORD pid = 0;
                    GetWindowThreadProcessId(window, &pid);
                    RECT rect{};
                    if (pid == s->pid && IsWindowVisible(window) && GetClientRect(window, &rect))
                    {
                        const LONG area = rect.right * rect.bottom;
                        if (area > s->area)
                        {
                            s->area = area;
                            s->best = window;
                        }
                    }
                    return TRUE;
                },
                reinterpret_cast<LPARAM>(&search));
            return search.best;
        }

        bool InitGraphics(IDXGISwapChain* swapChain)
        {
            ID3D12Device* device12 = nullptr;
            if (SUCCEEDED(swapChain->GetDevice(IID_PPV_ARGS(&device12))))
            {
                // DirectX 12: Wir brauchen erst Minecrafts Befehlswarteschlange.
                ID3D12CommandQueue* queue = g_commandQueue.load();
                if (!queue)
                {
                    device12->Release();
                    return false; // nächstes Bild nochmal versuchen
                }

                // Gehört die Warteschlange zum selben Gerät wie die Swapchain?
                ID3D12Device* queueDevice = nullptr;
                queue->GetDevice(IID_PPV_ARGS(&queueDevice));
                const bool sameDevice = queueDevice == device12;
                SafeRelease(queueDevice);
                if (!sameDevice)
                {
                    g_commandQueue = nullptr; // falsche erwischt, neu suchen
                    device12->Release();
                    return false;
                }

                IUnknown* queues[] = {queue};
                const HRESULT hr = D3D11On12CreateDevice(device12, D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0,
                                                         queues, 1, 0, &g.device, &g.context, nullptr);
                device12->Release();
                if (FAILED(hr) || FAILED(g.device->QueryInterface(IID_PPV_ARGS(&g.device11On12))))
                {
                    log::Info("D3D11On12 konnte nicht erstellt werden (0x{:08X}).", static_cast<unsigned>(hr));
                    g.failed = true;
                    return false;
                }
                g.isD3D12 = true;
                log::Info("Grafik: DirectX 12 (über D3D11On12).");
            }
            else
            {
                if (FAILED(swapChain->GetDevice(IID_PPV_ARGS(&g.device))))
                {
                    log::Info("Unbekannte Grafik-Schnittstelle, Menü wird nicht angezeigt.");
                    g.failed = true;
                    return false;
                }
                g.device->GetImmediateContext(&g.context);
                g.isD3D12 = false;
                log::Info("Grafik: DirectX 11.");
            }

            g.swapChain = swapChain;
            if (!CreateBackBuffers(swapChain))
            {
                log::Info("Bildpuffer konnten nicht erstellt werden.");
                ShutdownGraphics();
                g.failed = true;
                return false;
            }

            const HWND window = FindGameWindow(swapChain);
            input::AttachToWindow(window);

            if (!ImGui::GetCurrentContext())
            {
                ImGui::CreateContext();
                ImGuiIO& io = ImGui::GetIO();
                io.IniFilename = nullptr; // keine imgui.ini im Spielordner
                io.LogFilename = nullptr;
                ui::ApplyStyle();
                ImGui_ImplWin32_Init(window);
            }
            ImGui_ImplDX11_Init(g.device, g.context);
            g.imguiReady = true;
            log::Info("Overlay bereit ({}x{}).", g.width, g.height);
            return true;
        }

        // ------------------------------------------------------------------
        // Pro Bild
        // ------------------------------------------------------------------
        void RenderFrame(IDXGISwapChain* swapChain)
        {
            if (g.failed)
                return;

            if (g.swapChain != swapChain)
            {
                // Erstes Bild – oder Minecraft hat eine neue Swapchain erstellt.
                if (g.swapChain)
                    ShutdownGraphics();
                if (!InitGraphics(swapChain))
                    return;
            }

            if (g.backBuffers.empty() && !CreateBackBuffers(swapChain))
                return;

            UINT index = 0;
            if (g.isD3D12)
            {
                IDXGISwapChain3* swapChain3 = nullptr;
                if (SUCCEEDED(swapChain->QueryInterface(IID_PPV_ARGS(&swapChain3))))
                {
                    index = swapChain3->GetCurrentBackBufferIndex();
                    swapChain3->Release();
                }
                if (index >= g.backBuffers.size())
                    return;
            }
            auto& buffer = g.backBuffers[index];

            if (g.isD3D12)
                g.device11On12->AcquireWrappedResources(&buffer.resource, 1);

            FrameContext frame{g.device, g.context, buffer.resource, g.width, g.height, g.format};

            // 1) Mods, die direkt mit der Grafik arbeiten (z. B. Zoom kopiert das Bild).
            mods::Manager().OnFrameStart(frame);

            // 2) ImGui-Frame aufbauen: Overlays + Menü.
            input::FlushToImGui();
            ImGui::GetIO().MouseDrawCursor = State().menuOpen.load();
            ImGui_ImplDX11_NewFrame();
            ImGui_ImplWin32_NewFrame();
            ImGui::NewFrame();

            mods::Manager().OnRender();
            ui::DrawModMenu();

            ImGui::Render();

            // 3) Auf das Spielbild zeichnen.
            g.context->OMSetRenderTargets(1, &buffer.renderTarget, nullptr);
            ImGui_ImplDX11_RenderDrawData(ImGui::GetDrawData());

            if (g.isD3D12)
            {
                g.device11On12->ReleaseWrappedResources(&buffer.resource, 1);
                g.context->Flush(); // Befehle an DX12 übergeben, bevor Minecraft präsentiert
            }

            if (State().saveRequested.exchange(false))
                mods::Manager().Save();

            game::Tick();
            game::discovery::Tick();
            input::TickGameInputHook();
        }

        void SafeRenderFrame(IDXGISwapChain* swapChain)
        {
            // Bei verschachtelten Aufrufen (Present1 ruft intern Present) nur einmal zeichnen.
            if (t_insidePresent)
                return;
            t_insidePresent = true;
            RenderFrame(swapChain);
            t_insidePresent = false;
        }

        // ------------------------------------------------------------------
        // Unsere Ersatz-Funktionen
        // ------------------------------------------------------------------
        HRESULT STDMETHODCALLTYPE HookedPresent(IDXGISwapChain* swapChain, UINT syncInterval, UINT flags)
        {
            if (!(flags & DXGI_PRESENT_TEST))
                SafeRenderFrame(swapChain);
            const bool outer = !t_insidePresent;
            t_insidePresent = true;
            const HRESULT hr = g_originalPresent(swapChain, syncInterval, flags);
            if (outer)
                t_insidePresent = false;
            return hr;
        }

        HRESULT STDMETHODCALLTYPE HookedPresent1(IDXGISwapChain1* swapChain, UINT syncInterval, UINT flags,
                                                 const DXGI_PRESENT_PARAMETERS* parameters)
        {
            if (!(flags & DXGI_PRESENT_TEST))
                SafeRenderFrame(swapChain);
            const bool outer = !t_insidePresent;
            t_insidePresent = true;
            const HRESULT hr = g_originalPresent1(swapChain, syncInterval, flags, parameters);
            if (outer)
                t_insidePresent = false;
            return hr;
        }

        HRESULT STDMETHODCALLTYPE HookedResizeBuffers(IDXGISwapChain* swapChain, UINT count, UINT width, UINT height,
                                                      DXGI_FORMAT format, UINT flags)
        {
            // Vor dem Ändern der Fenstergröße müssen wir unsere Verweise auf die
            // alten Puffer loslassen, sonst schlägt ResizeBuffers fehl.
            if (swapChain == g.swapChain)
                ReleaseBackBuffers();
            return g_originalResizeBuffers(swapChain, count, width, height, format, flags);
        }

        HRESULT STDMETHODCALLTYPE HookedResizeBuffers1(IDXGISwapChain3* swapChain, UINT count, UINT width, UINT height,
                                                       DXGI_FORMAT format, UINT flags, const UINT* nodeMasks,
                                                       IUnknown* const* queues)
        {
            if (static_cast<IDXGISwapChain*>(swapChain) == g.swapChain)
                ReleaseBackBuffers();
            return g_originalResizeBuffers1(swapChain, count, width, height, format, flags, nodeMasks, queues);
        }

        void STDMETHODCALLTYPE HookedExecuteCommandLists(ID3D12CommandQueue* queue, UINT count,
                                                         ID3D12CommandList* const* lists)
        {
            // Wir merken uns die erste "Direct"-Warteschlange: Mit der zeichnet Minecraft.
            if (!g_commandQueue.load() && queue->GetDesc().Type == D3D12_COMMAND_LIST_TYPE_DIRECT)
                g_commandQueue = queue;
            g_originalExecuteCommandLists(queue, count, lists);
        }

        // ------------------------------------------------------------------
        // Adressen der DirectX-Funktionen finden
        //
        // Die Funktionen sind für alle Swapchains gleich. Wir erzeugen kurz eine
        // eigene, unsichtbare Swapchain, lesen die Adressen aus ihrer
        // Funktionstabelle ("vtable") und räumen sofort wieder auf.
        // ------------------------------------------------------------------
        struct Addresses
        {
            void* present = nullptr;
            void* present1 = nullptr;
            void* resizeBuffers = nullptr;
            void* resizeBuffers1 = nullptr;
            void* executeCommandLists = nullptr;
        };

        void* VTableEntry(void* object, size_t index)
        {
            return (*reinterpret_cast<void***>(object))[index];
        }

        bool FindAddresses(Addresses& out)
        {
            WNDCLASSEXW windowClass{};
            windowClass.cbSize = sizeof(WNDCLASSEXW);
            windowClass.lpfnWndProc = DefWindowProcW;
            windowClass.hInstance = GetModuleHandleW(nullptr);
            windowClass.lpszClassName = L"BedrockClientDummy";
            RegisterClassExW(&windowClass);
            HWND window = CreateWindowExW(0, windowClass.lpszClassName, L"", WS_OVERLAPPEDWINDOW, 0, 0, 100, 100,
                                          nullptr, nullptr, windowClass.hInstance, nullptr);

            DXGI_SWAP_CHAIN_DESC desc{};
            desc.BufferCount = 2;
            desc.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
            desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
            desc.OutputWindow = window;
            desc.SampleDesc.Count = 1;
            desc.Windowed = TRUE;
            desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;

            IDXGISwapChain* swapChain = nullptr;
            ID3D11Device* device = nullptr;
            ID3D11DeviceContext* context = nullptr;
            const HRESULT hr = D3D11CreateDeviceAndSwapChain(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr,
                                                             0, D3D11_SDK_VERSION, &desc, &swapChain, &device,
                                                             nullptr, &context);
            if (SUCCEEDED(hr))
            {
                out.present = VTableEntry(swapChain, 8);
                out.resizeBuffers = VTableEntry(swapChain, 13);

                IDXGISwapChain1* swapChain1 = nullptr;
                if (SUCCEEDED(swapChain->QueryInterface(IID_PPV_ARGS(&swapChain1))))
                {
                    out.present1 = VTableEntry(swapChain1, 22);
                    swapChain1->Release();
                }
                IDXGISwapChain3* swapChain3 = nullptr;
                if (SUCCEEDED(swapChain->QueryInterface(IID_PPV_ARGS(&swapChain3))))
                {
                    out.resizeBuffers1 = VTableEntry(swapChain3, 39);
                    swapChain3->Release();
                }
            }
            SafeRelease(swapChain);
            SafeRelease(context);
            SafeRelease(device);

            // DirectX 12: Adresse von ExecuteCommandLists über eine eigene Warteschlange.
            if (HMODULE d3d12 = LoadLibraryW(L"d3d12.dll"))
            {
                using CreateDeviceFn = HRESULT(WINAPI*)(IUnknown*, D3D_FEATURE_LEVEL, REFIID, void**);
                auto createDevice = reinterpret_cast<CreateDeviceFn>(GetProcAddress(d3d12, "D3D12CreateDevice"));

                ID3D12Device* device12 = nullptr;
                if (createDevice && SUCCEEDED(createDevice(nullptr, D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device12))))
                {
                    D3D12_COMMAND_QUEUE_DESC queueDesc{};
                    queueDesc.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
                    ID3D12CommandQueue* queue = nullptr;
                    if (SUCCEEDED(device12->CreateCommandQueue(&queueDesc, IID_PPV_ARGS(&queue))))
                    {
                        out.executeCommandLists = VTableEntry(queue, 10);
                        queue->Release();
                    }
                    device12->Release();
                }
            }

            DestroyWindow(window);
            UnregisterClassW(windowClass.lpszClassName, windowClass.hInstance);
            return out.present != nullptr;
        }

        template <typename T>
        bool Hook(void* target, void* detour, T& original, const char* name)
        {
            if (!target)
                return false;
            const MH_STATUS status = MH_CreateHook(target, detour, reinterpret_cast<LPVOID*>(&original));
            if (status != MH_OK)
            {
                log::Info("Hook {} fehlgeschlagen: {}", name, MH_StatusToString(status));
                return false;
            }
            return true;
        }
    }

    bool Install()
    {
        Addresses addresses;
        if (!FindAddresses(addresses))
        {
            log::Info("DirectX-Funktionen nicht gefunden. Kein Overlay möglich.");
            return false;
        }

        bool ok = Hook(addresses.present, reinterpret_cast<void*>(&HookedPresent), g_originalPresent, "Present");
        ok &= Hook(addresses.resizeBuffers, reinterpret_cast<void*>(&HookedResizeBuffers), g_originalResizeBuffers,
                   "ResizeBuffers");
        Hook(addresses.present1, reinterpret_cast<void*>(&HookedPresent1), g_originalPresent1, "Present1");
        Hook(addresses.resizeBuffers1, reinterpret_cast<void*>(&HookedResizeBuffers1), g_originalResizeBuffers1,
             "ResizeBuffers1");
        if (!Hook(addresses.executeCommandLists, reinterpret_cast<void*>(&HookedExecuteCommandLists),
                  g_originalExecuteCommandLists, "ExecuteCommandLists"))
        {
            log::Info("Ohne ExecuteCommandLists-Hook funktioniert das Overlay nur unter DirectX 11.");
        }
        return ok;
    }
}
