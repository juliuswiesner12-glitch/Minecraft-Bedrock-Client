#include "core/AppSettings.h"

#include "core/Paths.h"

#include <algorithm>
#include <cctype>
#include <fstream>
#include <sstream>

namespace bc::app
{
    namespace
    {
        std::string ToLower(std::string text)
        {
            std::transform(text.begin(), text.end(), text.begin(),
                           [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
            return text;
        }
    }

    std::string ReadSetting(std::string_view name)
    {
        std::ifstream file(paths::AppSettingsFile());
        if (!file)
            return {};

        std::stringstream buffer;
        buffer << file.rdbuf();
        const std::string text = buffer.str();
        const std::string lower = ToLower(text);

        // Gesucht wird "name" inklusive Anführungszeichen, damit z. B. "language" nicht in einem anderen Wort passt.
        const std::string key = "\"" + ToLower(std::string(name)) + "\"";
        const auto keyPos = lower.find(key);
        if (keyPos == std::string::npos)
            return {};

        const auto colon = text.find(':', keyPos + key.size());
        if (colon == std::string::npos)
            return {};

        const auto open = text.find('"', colon + 1);
        // Steht zwischen Doppelpunkt und Anführungszeichen schon das Ende des Werts (",", "}"),
        // ist der Wert keine Zeichenkette (z. B. eine Zahl) -> leer zurückgeben.
        const auto end = text.find_first_of(",}", colon + 1);
        if (open == std::string::npos || (end != std::string::npos && end < open))
            return {};

        const auto close = text.find('"', open + 1);
        if (close == std::string::npos)
            return {};

        return text.substr(open + 1, close - open - 1);
    }
}
