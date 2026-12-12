#pragma once
#include <format>
#include <string>

namespace bc::log
{
    // Schreibt eine Zeile mit Uhrzeit in %AppData%\BedrockClient\mods.log.
    void Write(const std::string& message);

    // Bequeme Variante mit Platzhaltern, z. B. log::Info("Fenster {}x{}", w, h);
    template <typename... Args>
    void Info(std::format_string<Args...> format, Args&&... args)
    {
        Write(std::format(format, std::forward<Args>(args)...));
    }

    // Beim Start der DLL aufrufen: leert das Log vom letzten Mal.
    void Start();
}
