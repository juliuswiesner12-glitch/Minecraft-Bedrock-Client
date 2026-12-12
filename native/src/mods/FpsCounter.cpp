#include "mods/FpsCounter.h"

namespace bc::mods
{
    void FpsCounter::DrawHud()
    {
        // ImGui misst die Bildrate ohnehin selbst (gemittelt über die letzten Bilder).
        ImGui::Text("%.0f FPS", ImGui::GetIO().Framerate);
    }
}
