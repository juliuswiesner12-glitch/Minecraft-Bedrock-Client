#pragma once

namespace bc::input
{
    // ---------------------------------------------------------------------------
    // Microsofts "GameInput" (Maus über GameInput)
    //
    // Neuere Minecraft-Versionen lesen das Mausrad nicht über Fenster-Nachrichten
    // oder Raw Input, sondern über GameInput (GameInput.dll / GameInputRedist.dll).
    // Deshalb hat das Mausrad beim Zoomen trotzdem die Hotbar gewechselt.
    //
    // Wir hängen uns in IGameInputReading::GetMouseState. GameInput liefert dort
    // Summen ("bisher insgesamt so weit gescrollt"). Während des Zooms (oder bei
    // offenem Mod-Menü) merken wir uns, was in dieser Zeit dazugekommen ist, und
    // ziehen es ab. Minecraft sieht dann einfach kein Scrollen.
    // Bei offenem Menü werden außerdem Mausbewegung und Maustasten ausgeblendet.
    //
    // Sicherheitsnetz: Die Funktion wird nur umgeleitet, wenn eine echte
    // Maus-Ablesung durch alle Plausibilitätsprüfungen geht. Sonst steht nur eine
    // Zeile in mods.log, und alles läuft wie vorher.
    //
    // Wird jedes Bild aus dem Zeichen-Thread aufgerufen; prüft höchstens
    // einmal pro Sekunde, ob GameInput inzwischen geladen ist.
    // ---------------------------------------------------------------------------
    void TickGameInputHook();
}
