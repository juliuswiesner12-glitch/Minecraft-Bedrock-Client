#pragma once
#include "game/OptionDiscovery.h"

namespace bc::ui
{
    // Abschnitt "Automatisch erkennen" in den Einstellungen von Fullbright und Zoom.
    // sliderName: wie der Regler in Minecraft heißt, z. B. "Helligkeit".
    void DiscoveryPanel(game::discovery::Target target, const char* sliderName);
}
