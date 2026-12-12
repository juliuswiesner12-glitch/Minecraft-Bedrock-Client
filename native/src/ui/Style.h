#pragma once
#include <imgui.h>

namespace bc::ui
{
    // Dunkles Design passend zur App. Die Akzentfarbe wird aus den App-Einstellungen gelesen.
    void ApplyStyle();

    ImVec4 Accent();
}
