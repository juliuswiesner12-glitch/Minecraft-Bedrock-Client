#pragma once
#include "core/Config.h"
#include "hooks/RenderHook.h"
#include "ui/Lang.h"

#include <imgui.h>

#include <string>

namespace bc::mods
{
    // Gruppe in der Seitenleiste des Mod-Menüs.
    enum class Category
    {
        Hud,     // kleine Anzeigen auf dem Bildschirm (FPS, CPS, ...)
        Visual,  // verändert, wie das Spiel aussieht (Zoom, Fullbright, ...)
        Utility, // Komfort (Menü-Button, ...)
    };

    // Ein Text in beiden Sprachen, z. B. {"Clock", "Uhrzeit"}. Get() liefert ihn in der aktuellen Sprache.
    struct Text
    {
        const char* english;
        const char* german;

        const char* Get() const { return ui::Tr(english, german); }
    };

    // Grundgerüst für jeden Mod.
    //
    // Einen neuen Mod hinzufügen:
    //   1. Klasse von Mod ableiten (Vorlage: FpsCounter.h/.cpp). Name und Beschreibung auf Englisch
    //      und Deutsch angeben, Texte im Menü mit ui::Tr("English", "Deutsch") schreiben.
    //   2. OnRender() (Overlay zeichnen) und optional OnSettings() überschreiben.
    //   3. In ModManager.cpp eine Zeile in CreateMods() ergänzen.
    //   4. Die .cpp-Datei in native/CMakeLists.txt eintragen.
    // Das Menü zeigt den Mod danach automatisch an.
    class Mod
    {
    public:
        Mod(std::string id, Text name, Text description)
            : m_id(std::move(id)), m_name(name), m_description(description)
        {
        }
        virtual ~Mod() = default;

        const std::string& Id() const { return m_id; }
        // Name und Beschreibung in der aktuellen Sprache des Menüs.
        const char* Name() const { return m_name.Get(); }
        const char* Description() const { return m_description.Get(); }

        bool enabled = false;

        // In welcher Gruppe der Mod in der Seitenleiste steht.
        virtual Category GetCategory() const { return Category::Hud; }

        // Einmal beim Start, vor dem Aktivieren aller Hooks: Hooks in Minecraft-Interna
        // anlegen (über game::CreateHook). Wird immer aufgerufen, auch bei inaktivem Mod,
        // damit man den Mod später im Menü einschalten kann.
        virtual void InstallHooks() {}

        // Vor dem ImGui-Frame, mit Zugriff auf die Grafik. Nur bei aktivem Mod.
        virtual void OnFrameStart(const render::FrameContext&) {}

        // Wie OnFrameStart, aber nur bei AUSgeschaltetem Mod. Zum Zurücksetzen von
        // Werten, die sonst nach dem Ausschalten "hängen bleiben" würden.
        virtual void OnDisabledFrame() {}

        // Overlay zeichnen (ImGui). Nur bei aktivem Mod.
        virtual void OnRender() {}

        // Zusätzliche Einstellungen im Mod-Menü (ImGui).
        virtual void OnSettings() {}

        // Laden/Speichern. Eigene Werte mit Key("name") ablegen, z. B. "zoom.factor".
        virtual void Load(const Config& config) { enabled = config.GetBool(Key("enabled"), DefaultEnabled()); }
        virtual void Save(Config& config) const { config.SetBool(Key("enabled"), enabled); }

    protected:
        virtual bool DefaultEnabled() const { return false; }

        std::string Key(const char* name) const { return m_id + "." + name; }

    private:
        std::string m_id;
        Text m_name;
        Text m_description;
    };

    // Basis für Mods, die ein kleines Fenster auf dem Bildschirm zeigen (CPS, FPS, Keystrokes).
    // Bei offenem Menü kann man das Fenster mit der Maus verschieben; die Position wird gespeichert.
    class HudMod : public Mod
    {
    public:
        HudMod(std::string id, Text name, Text description, ImVec2 defaultPosition)
            : Mod(std::move(id), name, description), m_position(defaultPosition)
        {
        }

        void Load(const Config& config) override;
        void Save(Config& config) const override;
        void OnRender() final;

        // Abschnitt "Aussehen" im Mod-Menü (Größe, Textfarbe, Hintergrund) – für alle HUD-Mods gleich.
        void DrawStyleSettings();

    protected:
        // Inhalt des Fensters zeichnen.
        virtual void DrawHud() = 0;

        // Größe (1.0 = normal). Mods, die selbst zeichnen (z. B. Keystrokes), multiplizieren damit.
        float Scale() const { return m_scale; }

    private:
        ImVec2 m_position;
        bool m_positionChanged = true;

        float m_scale = 1.0f;
        unsigned m_textColor = 0xFFFFFFFF;  // 0xRRGGBBAA
        bool m_background = false;          // dunkler Kasten hinter der Anzeige
        float m_backgroundAlpha = 0.35f;
    };
}
