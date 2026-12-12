#include "game/GameVersion.h"

#include <windows.h>

#include <format>
#include <vector>

namespace bc::game
{
    const std::string& MinecraftVersion()
    {
        static const std::string version = []() -> std::string
        {
            wchar_t path[MAX_PATH]{};
            if (!GetModuleFileNameW(nullptr, path, MAX_PATH))
                return {};

            DWORD ignored = 0;
            const DWORD size = GetFileVersionInfoSizeW(path, &ignored);
            if (!size)
                return {};

            std::vector<BYTE> data(size);
            if (!GetFileVersionInfoW(path, 0, size, data.data()))
                return {};

            VS_FIXEDFILEINFO* info = nullptr;
            UINT length = 0;
            if (!VerQueryValueW(data.data(), L"\\", reinterpret_cast<void**>(&info), &length) || !info)
                return {};

            return std::format("{}.{}.{}.{}", HIWORD(info->dwFileVersionMS), LOWORD(info->dwFileVersionMS),
                               HIWORD(info->dwFileVersionLS), LOWORD(info->dwFileVersionLS));
        }();
        return version;
    }
}
