#pragma once

namespace bc::ui
{
    // Sprache des Mod-Menüs. Kommt aus den Einstellungen der App (Seite "Einstellungen" > "Sprache"),
    // damit App und Spiel immer dieselbe Sprache sprechen. Standard: Englisch.
    enum class Language
    {
        English,
        German,
    };

    // Aktuelle Sprache. Beim ersten Aufruf wird sie aus der settings.json der App gelesen.
    Language CurrentLanguage();

    // Liest die Sprache neu ein. Das Mod-Menü ruft das bei jedem Öffnen auf,
    // so wirkt ein Wechsel in der App, ohne Minecraft neu zu starten.
    void ReloadLanguage();

    // Übersetzung direkt an Ort und Stelle – Englisch und Deutsch stehen nebeneinander im Code:
    //   ImGui::Text("%s", Tr("Settings", "Einstellungen"));
    // So sieht man beim Lesen sofort beide Texte, und es gibt keine Schlüssel, die man suchen muss.
    // Achtung: Den Rückgabewert nicht dauerhaft speichern (er gehört zur Sprache beim Aufruf).
    inline const char* Tr(const char* english, const char* german)
    {
        return CurrentLanguage() == Language::German ? german : english;
    }
}
