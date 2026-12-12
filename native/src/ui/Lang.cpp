#include "ui/Lang.h"

#include "core/AppSettings.h"
#include "core/Log.h"

#include <atomic>

namespace bc::ui
{
    namespace
    {
        // -1 = noch nicht gelesen. Atomar, weil Overlay- und Eingabe-Thread gleichzeitig lesen können.
        std::atomic<int> g_language{-1};

        Language ReadFromAppSettings()
        {
            // Die App speichert den Namen des Enum-Werts ("English" / "German").
            const auto value = app::ReadSetting("language");
            return (value == "German" || value == "german") ? Language::German : Language::English;
        }
    }

    Language CurrentLanguage()
    {
        int value = g_language.load(std::memory_order_relaxed);
        if (value < 0)
        {
            value = static_cast<int>(ReadFromAppSettings());
            g_language.store(value, std::memory_order_relaxed);
        }
        return static_cast<Language>(value);
    }

    void ReloadLanguage()
    {
        const auto language = ReadFromAppSettings();
        const int previous = g_language.exchange(static_cast<int>(language), std::memory_order_relaxed);
        if (previous != static_cast<int>(language))
            log::Info("Sprache des Mod-Menüs: {}", language == Language::German ? "Deutsch" : "Englisch");
    }
}
