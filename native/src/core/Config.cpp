#include "core/Config.h"

#include <charconv>
#include <fstream>
#include <string_view>

namespace bc
{
    namespace
    {
        std::string_view Trim(std::string_view text)
        {
            const auto first = text.find_first_not_of(" \t\r");
            if (first == std::string_view::npos)
                return {};
            const auto last = text.find_last_not_of(" \t\r");
            return text.substr(first, last - first + 1);
        }
    }

    Config::Config(std::filesystem::path file) : m_file(std::move(file)) {}

    void Config::Load()
    {
        std::scoped_lock lock(m_mutex);
        m_values.clear();

        std::ifstream input(m_file);
        std::string line;
        while (std::getline(input, line))
        {
            const auto view = Trim(line);
            if (view.empty() || view.front() == '#')
                continue;

            const auto separator = view.find('=');
            if (separator == std::string_view::npos)
                continue;

            m_values[std::string(Trim(view.substr(0, separator)))] = std::string(Trim(view.substr(separator + 1)));
        }
    }

    void Config::Save() const
    {
        std::scoped_lock lock(m_mutex);

        // Erst in eine temporäre Datei schreiben, dann austauschen:
        // Stürzt das Spiel beim Speichern ab, bleibt die alte Datei heil.
        auto temp = m_file;
        temp += L".tmp";
        {
            std::ofstream output(temp, std::ios::trunc);
            output << "# Einstellungen der Bedrock-Client-Mods. Wird vom Mod-Menü geschrieben.\n";
            for (const auto& [key, value] : m_values)
                output << key << '=' << value << '\n';
        }

        std::error_code ignored;
        std::filesystem::rename(temp, m_file, ignored);
    }

    const std::string* Config::Find(const std::string& key) const
    {
        const auto it = m_values.find(key);
        return it == m_values.end() ? nullptr : &it->second;
    }

    bool Config::GetBool(const std::string& key, bool fallback) const
    {
        std::scoped_lock lock(m_mutex);
        const auto* value = Find(key);
        return value ? (*value == "1" || *value == "true") : fallback;
    }

    int Config::GetInt(const std::string& key, int fallback) const
    {
        std::scoped_lock lock(m_mutex);
        const auto* value = Find(key);
        if (!value)
            return fallback;
        int result = fallback;
        std::from_chars(value->data(), value->data() + value->size(), result);
        return result;
    }

    float Config::GetFloat(const std::string& key, float fallback) const
    {
        std::scoped_lock lock(m_mutex);
        const auto* value = Find(key);
        if (!value)
            return fallback;
        try
        {
            return std::stof(*value);
        }
        catch (...)
        {
            return fallback;
        }
    }

    void Config::SetBool(const std::string& key, bool value)
    {
        std::scoped_lock lock(m_mutex);
        m_values[key] = value ? "1" : "0";
    }

    void Config::SetInt(const std::string& key, int value)
    {
        std::scoped_lock lock(m_mutex);
        m_values[key] = std::to_string(value);
    }

    void Config::SetFloat(const std::string& key, float value)
    {
        std::scoped_lock lock(m_mutex);
        m_values[key] = std::to_string(value);
    }
}
