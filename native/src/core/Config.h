#pragma once
#include <filesystem>
#include <map>
#include <mutex>
#include <string>

namespace bc
{
    // Ganz einfache Einstellungsdatei: eine Zeile pro Wert, z. B.
    //   cps.enabled=1
    //   zoom.factor=4.0
    // Bewusst kein JSON: so braucht die DLL keine weitere Bibliothek, und man kann
    // die Datei trotzdem mit jedem Texteditor lesen.
    class Config
    {
    public:
        explicit Config(std::filesystem::path file);

        void Load();
        void Save() const;

        bool GetBool(const std::string& key, bool fallback) const;
        int GetInt(const std::string& key, int fallback) const;
        float GetFloat(const std::string& key, float fallback) const;

        void SetBool(const std::string& key, bool value);
        void SetInt(const std::string& key, int value);
        void SetFloat(const std::string& key, float value);

    private:
        const std::string* Find(const std::string& key) const;

        std::filesystem::path m_file;
        std::map<std::string, std::string> m_values;
        mutable std::mutex m_mutex;
    };
}
