#pragma once
#include "ui/Lang.h"

#include <windows.h>

#include <string>

namespace bc::ui
{
    // Lesbarer Name für einen Windows-Tastencode, z. B. 0x4B -> "K".
    inline std::string KeyName(int virtualKey)
    {
        const UINT scanCode = MapVirtualKeyW(static_cast<UINT>(virtualKey), MAPVK_VK_TO_VSC);
        char name[64]{};
        if (scanCode && GetKeyNameTextA(static_cast<LONG>(scanCode << 16), name, sizeof(name)) > 0)
            return name;
        return std::string(Tr("Key ", "Taste ")) + std::to_string(virtualKey);
    }
}
