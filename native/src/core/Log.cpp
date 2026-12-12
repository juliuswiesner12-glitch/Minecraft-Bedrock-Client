#include "core/Log.h"

#include "core/Paths.h"

#include <windows.h>

#include <fstream>
#include <mutex>

namespace bc::log
{
    namespace
    {
        std::mutex g_mutex;
    }

    void Start()
    {
        std::scoped_lock lock(g_mutex);
        std::ofstream(paths::LogFile(), std::ios::trunc) << "--- Bedrock Client Mods ---\n";
    }

    void Write(const std::string& message)
    {
        SYSTEMTIME time{};
        GetLocalTime(&time);

        std::scoped_lock lock(g_mutex);
        std::ofstream file(paths::LogFile(), std::ios::app);
        file << std::format("[{:02}:{:02}:{:02}] {}\n", time.wHour, time.wMinute, time.wSecond, message);
    }
}
