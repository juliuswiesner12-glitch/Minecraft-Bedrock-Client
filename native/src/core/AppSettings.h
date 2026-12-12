#pragma once
#include <string>
#include <string_view>

namespace bc::app
{
    // Liest einen Text-Wert aus der settings.json der WPF-App (%AppData%\BedrockClient\settings.json),
    // z. B. ReadSetting("language") -> "German" oder ReadSetting("accentColor") -> "#3DDC84".
    //
    // Absichtlich ganz simpel (kein JSON-Parser, damit die DLL keine weitere Bibliothek braucht):
    // Der Name wird ohne Rücksicht auf Groß-/Kleinschreibung gesucht, zurück kommt der Text zwischen
    // den nächsten Anführungszeichen. Klappt etwas nicht, ist das Ergebnis leer – dann gilt der Standard.
    std::string ReadSetting(std::string_view name);
}
