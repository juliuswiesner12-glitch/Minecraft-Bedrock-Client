#pragma once
#include <imgui.h>

namespace bc::ui
{
    // Kleine Bausteine, die mehrere Mods in ihren Einstellungen benutzen.

    // Ein Schalter im Stil der App (statt eines Häkchens). true, wenn umgeschaltet wurde.
    bool ToggleSwitch(const char* id, bool* value);

    // Zeile "Beschriftung ......... [Schalter]". true, wenn umgeschaltet wurde.
    bool ToggleRow(const char* label, bool* value);

    // "Taste: C  [Ändern]". Nach Klick auf "Ändern" wird die nächste gedrückte Taste
    // übernommen (Esc bricht ab). true, wenn sich die Taste geändert hat.
    bool KeybindButton(const char* id, int* key);

    // Farbe als 0xRRGGBBAA bearbeiten (mit Farbwähler). true bei Änderung.
    bool ColorEdit(const char* label, unsigned* rgba);

    ImU32 ToImColor(unsigned rgba);
}
