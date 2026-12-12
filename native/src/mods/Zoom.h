#pragma once
#include "mods/Mod.h"
#include "render/GameImage.h"

namespace bc::mods
{
    // Zoom: Taste gedrückt halten, um heranzuzoomen. Mausrad ändert die Stärke.
    // Einstellbare Übergangsdauer und optional "Cinematic"-Kamera (ähnlich Zoomify).
    //
    // Zwei Wege:
    //   1. Echter Zoom (Sichtfeld/FOV), wie bei Onix/Flarial: Wir hängen uns in
    //      Minecrafts Funktion "LevelRendererPlayer::getFov" und verkleinern das
    //      Sichtfeld. Gestochen scharf. Braucht eine Signatur, die zur
    //      Minecraft-Version passt (siehe game/Signatures.cpp).
    //   2. Lupe (Ersatzweg): Wir kopieren die Bildmitte und zeichnen sie vergrößert.
    //      Funktioniert mit jeder Version, ist aber etwas unschärfer.
    // "Automatisch" nimmt Weg 1, wenn der Hook aktiv ist, sonst Weg 2.
    class Zoom final : public Mod
    {
    public:
        Zoom() : Mod("zoom", {"Zoom", "Zoom"},
                     {"Hold the key to zoom in. The mouse wheel changes the strength.",
                      "Taste halten zum Heranzoomen. Mausrad ändert die Stärke."}) {}

        Category GetCategory() const override { return Category::Visual; }

        void InstallHooks() override;
        void OnFrameStart(const render::FrameContext& frame) override;
        void OnDisabledFrame() override;
        void OnRender() override;
        void OnSettings() override;
        void Load(const Config& config) override;
        void Save(Config& config) const override;

    protected:
        bool DefaultEnabled() const override { return true; }

    private:
        enum Mode { Automatic = 0, MagnifierOnly = 1 };

        bool UsesFov() const;

        int m_key = 'C';
        float m_factor = 4.0f;   // eingestellte Stärke
        float m_shown = 4.0f;    // Stärke, weich hinter m_factor her (Mausrad)
        float m_current = 1.0f;  // aktuelle (animierte) Stärke
        float m_progress = 0.0f; // 0 = nicht gezoomt, 1 = ganz gezoomt
        int m_mode = Automatic;

        // Jedes Mal mit der gleichen Stärke starten (statt der vom letzten Zoomen).
        bool m_resetOnPress = true;
        float m_startFactor = 4.0f;
        bool m_wasHolding = false;

        // Übergang: Dauer in Sekunden (0 = sofort). Beim Loslassen gleich oder eigene Dauer.
        float m_durationIn = 0.25f;
        bool m_sameDuration = true;
        float m_durationOut = 0.25f;

        // "Custom Cinematic Effect" (ähnlich Zoomify): Die Kamera läuft nach einer
        // Mausbewegung sanft weiter und wird langsamer, und sie läuft auch sanft an.
        bool m_cinematic = false;
        int m_cinematicSmoothness = 5; // 1 .. 10: wie lange sie nachgleitet
        int m_cinematicRamp = 5;       // 0 .. 10: wie sanft sie anläuft

        // Mausempfindlichkeit an die Zoomstärke anpassen.
        bool m_relativeSensitivity = false;
        int m_sensitivityStrength = 100; // Prozent

        // Nur für die Lupe.
        render::FrameCopy m_copy;
        bool m_hasImage = false;
        float m_uvX = 1.0f;
        float m_uvY = 1.0f;
    };
}
