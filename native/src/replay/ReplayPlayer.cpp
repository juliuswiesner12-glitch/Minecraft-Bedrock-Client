// Die Shell-Schnittstellen (exdisp.h, shldisp.h) brauchen OLE aus windows.h, das WIN32_LEAN_AND_MEAN weglässt.
#ifdef WIN32_LEAN_AND_MEAN
#undef WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>

#include "replay/ReplayPlayer.h"

#include "core/Log.h"
#include "core/Paths.h"

#include <windows.h>

#include <exdisp.h>
#include <shellapi.h>
#include <shldisp.h>
#include <shlobj.h>

#include <algorithm>
#include <chrono>
#include <condition_variable>
#include <cstdlib>
#include <deque>
#include <format>
#include <mutex>
#include <thread>

namespace bc::replay::player
{
    namespace
    {
        // Wie oft der Stand beim Programm abgefragt wird.
        constexpr auto kPollInterval = std::chrono::milliseconds(250);

        // So lange darf Minecraft weg sein, bevor das Replay als beendet gilt (z. B. über "Spiel verlassen").
        // Beim Zurückspulen verbindet sich Minecraft neu; das dauert normalerweise unter einer Sekunde.
        constexpr auto kGoneTimeout = std::chrono::seconds(8);

        std::mutex g_mutex;
        std::condition_variable g_wake;
        Status g_status;
        std::deque<std::string> g_commands;
        uint64_t g_generation = 0; // jede Wiedergabe bekommt eine neue Nummer; alte Threads beenden sich dann
        bool g_leaveRequested = false;
        HANDLE g_job = nullptr;

        std::string ToUtf8(const std::wstring& text)
        {
            if (text.empty())
                return {};
            const int size = WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0,
                                                 nullptr, nullptr);
            std::string result(static_cast<size_t>(size), '\0');
            WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), result.data(), size, nullptr,
                                nullptr);
            return result;
        }

        // KairoReplayHost.exe liegt neben KairoClient.exe; die DLL selbst liegt im Unterordner "mods".
        std::filesystem::path HostExecutable()
        {
            HMODULE self = nullptr;
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                               reinterpret_cast<LPCWSTR>(&HostExecutable), &self);
            wchar_t buffer[MAX_PATH * 2] = {};
            GetModuleFileNameW(self, buffer, static_cast<DWORD>(std::size(buffer)));
            return std::filesystem::path(buffer).parent_path().parent_path() / L"KairoReplayHost.exe";
        }

        // Job-Objekt: Alles darin wird von Windows beendet, wenn Minecraft endet (auch bei einem Absturz).
        HANDLE Job()
        {
            if (g_job)
                return g_job;
            g_job = CreateJobObjectW(nullptr, nullptr);
            if (g_job)
            {
                JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits = {};
                limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                SetInformationJobObject(g_job, JobObjectExtendedLimitInformation, &limits, sizeof(limits));
            }
            return g_job;
        }

        // ------------------------------------------------------------------ Pipe

        bool WriteLine(HANDLE pipe, const std::string& line)
        {
            const std::string data = line + "\n";
            DWORD written = 0;
            return WriteFile(pipe, data.data(), static_cast<DWORD>(data.size()), &written, nullptr) &&
                   written == data.size();
        }

        bool ReadLine(HANDLE pipe, std::string& line)
        {
            line.clear();
            char c = 0;
            DWORD read = 0;
            while (ReadFile(pipe, &c, 1, &read, nullptr) && read == 1)
            {
                if (c == '\n')
                    return true;
                if (c != '\r')
                    line.push_back(c);
                if (line.size() > 4096)
                    return false;
            }
            return false;
        }

        // Antwort auf "status" (Felder durch Tabulator getrennt, siehe ReplayControl.FormatStatus).
        struct HostStatus
        {
            std::string state, phase, message;
            bool connected = false, paused = false;
            double position = 0, duration = 0, speed = 1, pending = -1;
            int port = 0;
        };

        HostStatus ParseStatus(const std::string& line)
        {
            HostStatus result;
            size_t start = 0;
            while (start <= line.size())
            {
                size_t end = line.find('\t', start);
                if (end == std::string::npos)
                    end = line.size();
                const std::string field = line.substr(start, end - start);
                const size_t equals = field.find('=');
                if (equals != std::string::npos)
                {
                    const std::string key = field.substr(0, equals);
                    const std::string value = field.substr(equals + 1);
                    const double number = std::strtod(value.c_str(), nullptr); // Zahlen kommen immer mit Punkt
                    if (key == "state") result.state = value;
                    else if (key == "phase") result.phase = value;
                    else if (key == "message") result.message = value;
                    else if (key == "connected") result.connected = value == "1";
                    else if (key == "paused") result.paused = value == "1";
                    else if (key == "pos") result.position = number;
                    else if (key == "dur") result.duration = number;
                    else if (key == "speed") result.speed = number;
                    else if (key == "pending") result.pending = number;
                    else if (key == "port") result.port = static_cast<int>(number);
                }
                start = end + 1;
            }
            return result;
        }

        // ------------------------------------------------------------------ Minecraft verbinden

        // Kleiner Helfer: gibt ein COM-Objekt am Ende des Blocks frei.
        template <typename T>
        struct ComPtr
        {
            T* p = nullptr;
            ~ComPtr() { if (p) p->Release(); }
            T** operator&() { return &p; }
            T* operator->() const { return p; }
            explicit operator bool() const { return p != nullptr; }
        };

        // Öffnet einen Link so, als hätte man ihn im Windows-Explorer angeklickt: Die Anfrage läuft IM Prozess der
        // Windows-Oberfläche (explorer.exe), über deren Skript-Schnittstelle "Shell.Application".
        // Warum: Aus Minecraft heraus geöffnet (auch über ein gestartetes Programm) kam der minecraft://-Link beim
        // laufenden Spiel nicht an; "explorer.exe <Link>" öffnete stattdessen den Ordner Dokumente.
        // Vorgehen nach Raymond Chen ("The Old New Thing"): Desktop-Fenster suchen → dessen Ansicht → Shell.Application
        // → ShellExecute.
        bool OpenThroughDesktop(const std::wstring& link)
        {
            ComPtr<IShellWindows> windows;
            if (FAILED(CoCreateInstance(CLSID_ShellWindows, nullptr, CLSCTX_LOCAL_SERVER, IID_PPV_ARGS(&windows))))
                return false;

            VARIANT empty = {};
            VariantInit(&empty);
            long desktopWindow = 0;
            ComPtr<IDispatch> desktop;
            if (windows->FindWindowSW(&empty, &empty, SWC_DESKTOP, &desktopWindow, SWFO_NEEDDISPATCH, &desktop) != S_OK ||
                !desktop)
                return false;

            ComPtr<IServiceProvider> services;
            ComPtr<IShellBrowser> browser;
            ComPtr<IShellView> view;
            ComPtr<IDispatch> background;
            ComPtr<IShellFolderViewDual> folderView;
            ComPtr<IDispatch> application;
            ComPtr<IShellDispatch2> shell;
            if (FAILED(desktop->QueryInterface(IID_PPV_ARGS(&services))) ||
                FAILED(services->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&browser))) ||
                FAILED(browser->QueryActiveShellView(&view)) ||
                FAILED(view->GetItemObject(SVGIO_BACKGROUND, IID_PPV_ARGS(&background))) ||
                FAILED(background->QueryInterface(IID_PPV_ARGS(&folderView))) ||
                FAILED(folderView->get_Application(&application)) ||
                FAILED(application->QueryInterface(IID_PPV_ARGS(&shell))))
                return false;

            BSTR file = SysAllocString(link.c_str());
            VARIANT show = {};
            VariantInit(&show);
            show.vt = VT_I4;
            show.lVal = SW_SHOWNORMAL;
            const HRESULT result = shell->ShellExecute(file, empty, empty, empty, show);
            SysFreeString(file);
            return SUCCEEDED(result);
        }

        void OpenLink(int port)
        {
            const std::wstring link = std::format(L"minecraft://connect/?serverUrl=127.0.0.1&serverPort={}", port);
            if (OpenThroughDesktop(link))
            {
                log::Info("Replay: Verbindungs-Link über die Windows-Oberfläche geöffnet (Port {}).", port);
                return;
            }
            // Notlösung: direkt öffnen.
            const auto result = reinterpret_cast<INT_PTR>(ShellExecuteW(nullptr, L"open", link.c_str(), nullptr, nullptr, SW_SHOWNORMAL));
            log::Info("Replay: Windows-Oberfläche nicht erreichbar, Link direkt geöffnet (Ergebnis {}).", result);
        }

        // ------------------------------------------------------------------ Ablauf einer Wiedergabe

        bool IsCurrent(uint64_t generation)
        {
            std::lock_guard lock(g_mutex);
            return generation == g_generation;
        }

        void SetState(uint64_t generation, State state, const std::string& message = {})
        {
            std::lock_guard lock(g_mutex);
            if (generation != g_generation)
                return;
            g_status.state = state;
            g_status.message = message;
        }

        // Startet KairoReplayHost.exe. Gibt den Namen der Pipe zurück (leer bei Fehler).
        std::wstring StartHost(uint64_t generation, const std::filesystem::path& capture)
        {
            const auto host = HostExecutable();
            if (!std::filesystem::exists(host))
            {
                log::Info("Replay: {} fehlt.", ToUtf8(host.wstring()));
                SetState(generation, State::Failed,
                         "KairoReplayHost.exe fehlt neben KairoClient.exe. Bitte den Kairo Client neu herunterladen.");
                return {};
            }

            const DWORD pid = GetCurrentProcessId();
            const std::wstring pipe = std::format(L"kairo-replay-{}-{}", pid, generation);
            std::wstring command = std::format(L"\"{}\" --capture \"{}\" --pipe {} --parent-pid {} --no-open", host.wstring(),
                                               capture.wstring(), pipe, pid);

            STARTUPINFOW startup = {};
            startup.cb = sizeof(startup);
            PROCESS_INFORMATION process = {};
            if (!CreateProcessW(host.c_str(), command.data(), nullptr, nullptr, FALSE,
                                CREATE_NO_WINDOW | CREATE_SUSPENDED, nullptr, host.parent_path().c_str(), &startup,
                                &process))
            {
                log::Info("Replay: KairoReplayHost ließ sich nicht starten (Fehler {}).", GetLastError());
                SetState(generation, State::Failed, std::format("Das Replay-Programm ließ sich nicht starten (Fehler {}).",
                                                                GetLastError()));
                return {};
            }
            if (HANDLE job = Job(); !job || !AssignProcessToJobObject(job, process.hProcess))
                log::Info("Replay: Job-Objekt nicht möglich ({}); Programm beendet sich über --parent-pid.", GetLastError());
            ResumeThread(process.hThread);
            CloseHandle(process.hThread);
            CloseHandle(process.hProcess);
            log::Info("Replay: KairoReplayHost gestartet ({}).", ToUtf8(capture.filename().wstring()));
            return pipe;
        }

        HANDLE ConnectPipe(uint64_t generation, const std::wstring& name)
        {
            const std::wstring path = L"\\\\.\\pipe\\" + name;
            const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(15);
            while (std::chrono::steady_clock::now() < deadline && IsCurrent(generation))
            {
                HANDLE pipe = CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
                if (pipe != INVALID_HANDLE_VALUE)
                    return pipe;
                if (GetLastError() == ERROR_PIPE_BUSY)
                    WaitNamedPipeW(path.c_str(), 1000);
                else
                    std::this_thread::sleep_for(std::chrono::milliseconds(100));
            }
            return nullptr;
        }

        void Run(uint64_t generation, std::filesystem::path capture)
        {
            // Für OpenThroughDesktop (COM). Dieser Thread gehört nur uns.
            const HRESULT com = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
            struct ComScope
            {
                bool active;
                ~ComScope() { if (active) CoUninitialize(); }
            } comScope{SUCCEEDED(com)};

            const std::wstring pipeName = StartHost(generation, capture);
            if (pipeName.empty())
                return;
            HANDLE pipe = ConnectPipe(generation, pipeName);
            if (!pipe)
            {
                SetState(generation, State::Failed, "Das Replay-Programm antwortet nicht. Details: replay-test\\replay-host.log");
                return;
            }

            bool wasConnected = false;
            bool linkOpened = false;
            auto goneSince = std::chrono::steady_clock::time_point{};
            std::string answer;
            for (;;)
            {
                // Befehl holen (oder nach kPollInterval nur den Stand abfragen).
                std::string command;
                bool leave = false;
                bool reconnect = false;
                {
                    std::unique_lock lock(g_mutex);
                    g_wake.wait_for(lock, kPollInterval, [&] {
                        return !g_commands.empty() || generation != g_generation || g_leaveRequested;
                    });
                    if (generation != g_generation || g_leaveRequested)
                    {
                        leave = true;
                        if (generation == g_generation)
                            g_leaveRequested = false;
                    }
                    else if (!g_commands.empty())
                    {
                        command = std::move(g_commands.front());
                        g_commands.pop_front();
                        if (command == "connect")
                        {
                            reconnect = true; // erledigt die Mod selbst, nicht das Programm
                            command.clear();
                        }
                    }
                }

                if (leave)
                {
                    WriteLine(pipe, "leave");
                    ReadLine(pipe, answer);
                    break;
                }
                if (!command.empty())
                {
                    if (!WriteLine(pipe, command) || !ReadLine(pipe, answer))
                        break;
                    if (answer.rfind("error", 0) == 0)
                        log::Info("Replay: '{}' abgelehnt: {}", command, answer);
                }

                if (!WriteLine(pipe, "status") || !ReadLine(pipe, answer))
                    break;
                const HostStatus host = ParseStatus(answer);

                // Sobald der Server bereit ist (und auf Wunsch erneut): Minecraft verbinden.
                if (host.state == "ready" && host.port > 0 && (!linkOpened || reconnect))
                {
                    OpenLink(host.port);
                    linkOpened = true;
                }

                // Hat der Nutzer die Welt selbst verlassen (Pausenmenü), ist das Replay vorbei.
                const bool reconnecting = host.pending >= 0;
                if (host.connected)
                    wasConnected = true;
                if (wasConnected && !host.connected && !reconnecting)
                {
                    const auto now = std::chrono::steady_clock::now();
                    if (goneSince == std::chrono::steady_clock::time_point{})
                        goneSince = now;
                    else if (now - goneSince > kGoneTimeout)
                    {
                        log::Info("Replay: Minecraft hat das Replay verlassen.");
                        WriteLine(pipe, "leave");
                        ReadLine(pipe, answer);
                        break;
                    }
                }
                else
                {
                    goneSince = {};
                }

                std::lock_guard lock(g_mutex);
                if (generation != g_generation)
                    continue;
                g_status.position = host.position;
                g_status.duration = host.duration;
                g_status.speed = host.speed;
                g_status.paused = host.paused;
                g_status.pendingSeek = host.pending;
                g_status.finished = host.phase == "finished";
                g_status.port = host.port;
                if (host.state == "error")
                {
                    g_status.state = State::Failed;
                    g_status.message = host.message;
                }
                else if (host.state == "loading")
                    g_status.state = State::Starting;
                else if (host.connected || reconnecting)
                    g_status.state = State::Playing;
                else
                    g_status.state = State::Connecting;
            }

            CloseHandle(pipe);
            std::lock_guard lock(g_mutex);
            if (generation == g_generation && g_status.state != State::Failed)
            {
                g_status = Status{};
            }
        }

        void Enqueue(std::string command)
        {
            {
                std::lock_guard lock(g_mutex);
                if (g_status.state == State::Idle || g_status.state == State::Failed)
                    return;
                g_commands.push_back(std::move(command));
            }
            g_wake.notify_all();
        }

        std::string Number(double value) { return std::format("{:.3f}", value); }
    }

    std::vector<Recording> ListRecordings()
    {
        std::vector<Recording> result;
        for (const auto& folder : {paths::DataDirectory() / L"replays", paths::DataDirectory() / L"replay-test"})
        {
            std::error_code error;
            for (const auto& entry : std::filesystem::directory_iterator(folder, error))
            {
                if (!entry.is_regular_file(error) || entry.path().extension() != L".bin")
                    continue;
                WIN32_FILE_ATTRIBUTE_DATA info = {};
                if (!GetFileAttributesExW(entry.path().c_str(), GetFileExInfoStandard, &info))
                    continue;
                FILETIME local = {};
                SYSTEMTIME time = {};
                FileTimeToLocalFileTime(&info.ftLastWriteTime, &local);
                FileTimeToSystemTime(&local, &time);

                Recording recording;
                recording.path = entry.path();
                recording.name = ToUtf8(entry.path().stem().wstring());
                recording.date = std::format("{:02}.{:02}.{} {:02}:{:02}", time.wDay, time.wMonth, time.wYear, time.wHour,
                                             time.wMinute);
                recording.bytes = (static_cast<uint64_t>(info.nFileSizeHigh) << 32) | info.nFileSizeLow;
                recording.sortKey = static_cast<int64_t>((static_cast<uint64_t>(info.ftLastWriteTime.dwHighDateTime) << 32) |
                                                         info.ftLastWriteTime.dwLowDateTime);
                result.push_back(std::move(recording));
            }
        }
        std::sort(result.begin(), result.end(), [](const Recording& a, const Recording& b) { return a.sortKey > b.sortKey; });
        return result;
    }

    void Play(const Recording& recording)
    {
        uint64_t generation = 0;
        {
            std::lock_guard lock(g_mutex);
            // Ist man schon im Replay, wechselt das laufende Programm nur die Aufnahme: Minecraft verbindet sich
            // von selbst neu (Transfer), man muss den Server nicht noch einmal anklicken.
            if (g_status.state == State::Playing && !g_leaveRequested)
            {
                g_commands.push_back("load " + ToUtf8(recording.path.wstring()));
                g_status.name = recording.name;
                g_status.position = 0.0;
                g_status.paused = false;
                g_wake.notify_all();
                return;
            }
            generation = ++g_generation; // ein laufendes Replay beendet sich dadurch selbst
            g_commands.clear();
            g_leaveRequested = false;
            g_status = Status{};
            g_status.state = State::Starting;
            g_status.name = recording.name;
        }
        g_wake.notify_all();
        std::thread(Run, generation, recording.path).detach();
    }

    void SetPaused(bool paused) { Enqueue(paused ? "pause" : "resume"); }
    void SetSpeed(double speed) { Enqueue("speed " + Number(speed)); }
    void Seek(double seconds) { Enqueue("seek " + Number(seconds)); }
    void SeekBy(double seconds) { Enqueue("seekby " + Number(seconds)); }
    void Reconnect() { Enqueue("connect"); }

    void Leave()
    {
        {
            std::lock_guard lock(g_mutex);
            if (g_status.state == State::Failed)
                g_status = Status{}; // Fehlermeldung schließen
            g_leaveRequested = true;
        }
        g_wake.notify_all();
    }

    Status GetStatus()
    {
        std::lock_guard lock(g_mutex);
        return g_status;
    }

    std::string RecordingsFolder() { return ToUtf8((paths::DataDirectory() / L"replays").wstring()); }
}
