#pragma once
#include <string>

namespace bc::game
{
    // Version von Minecraft, gelesen aus den Datei-Infos der laufenden .exe,
    // z. B. "1.21.13101.0". Leer, wenn sie nicht lesbar ist.
    //
    // Wofür? Signaturen (siehe Signatures.h) passen oft nur zu bestimmten
    // Versionen. Steht die Version im Log, sieht man sofort, warum ein Hook
    // nach einem Update nicht mehr gefunden wird.
    const std::string& MinecraftVersion();
}
