#pragma once
#include <filesystem>

namespace bc::paths
{
    // %AppData%\BedrockClient – derselbe Ordner, den auch die WPF-App benutzt.
    // Die DLL schreibt NUR hierhin (Log + Mod-Einstellungen), nie in Minecraft-Ordner.
    std::filesystem::path DataDirectory();

    // Einstellungen der Mods (Text-Datei, eine Zeile pro Wert).
    std::filesystem::path ModConfigFile();

    // Protokoll der DLL. Erste Anlaufstelle, wenn etwas nicht funktioniert.
    std::filesystem::path LogFile();

    // Optionale Datei mit eigenen Signaturen (überschreibt die eingebauten, siehe game/Signatures.h).
    std::filesystem::path SignatureFile();

    // Einstellungen der WPF-App (wir lesen daraus nur Akzentfarbe und Sprache, siehe core/AppSettings.h).
    std::filesystem::path AppSettingsFile();
}
