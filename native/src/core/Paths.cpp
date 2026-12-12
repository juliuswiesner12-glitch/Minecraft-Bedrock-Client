#include "core/Paths.h"

#include <windows.h>
#include <shlobj.h>

namespace bc::paths
{
    std::filesystem::path DataDirectory()
    {
        static const std::filesystem::path directory = []
        {
            std::filesystem::path result;
            PWSTR appData = nullptr;
            if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_RoamingAppData, 0, nullptr, &appData)))
            {
                result = std::filesystem::path(appData) / L"BedrockClient";
            }
            CoTaskMemFree(appData);

            std::error_code ignored;
            std::filesystem::create_directories(result, ignored);
            return result;
        }();
        return directory;
    }

    std::filesystem::path ModConfigFile() { return DataDirectory() / L"mods.cfg"; }

    std::filesystem::path LogFile() { return DataDirectory() / L"mods.log"; }

    std::filesystem::path SignatureFile() { return DataDirectory() / L"signatures.cfg"; }

    std::filesystem::path AppSettingsFile() { return DataDirectory() / L"settings.json"; }
}
