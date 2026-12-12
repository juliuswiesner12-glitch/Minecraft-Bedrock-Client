<p align="center"><img src="assets/brand/kairo-logo.svg" width="96" alt="Kairo-Logo"></p>

# Kairo Client

Eine Desktop-Anwendung für die Minecraft Bedrock Edition, gebaut mit **C#, .NET 10 und WPF**.
Die App gibt es auf **Englisch** (Standard) und **Deutsch**, umschaltbar unter *Einstellungen → Sprache*.
Langfristig soll daraus ein Companion-Client für die Bedrock-PvP-Community werden.
Dieser Stand ist das **Grundgerüst**: Fenster, Navigation, Theme-System, Einstellungen, ein Modulsystem,
auf dem alle späteren Funktionen aufbauen, und die **Grundlage für Benutzerkonten und Premium-Pakete**.

> **Abgrenzung:** Die App selbst schreibt nur ihre eigenen Dateien unter `%AppData%\BedrockClient\`.
> Über die Seite **Spielen** kann sie Minecraft starten und ein **Mod-Menü** in das laufende Spiel laden
> (wie Onix oder Flarial). Die Mods zeichnen ausschließlich über das Spielbild: keine Spielwerte, keine
> Netzwerkpakete, keine Minecraft-Dateien, keine Vorteile im Kampf oder bei der Bewegung.
> Details in [Abschnitt 12](#12-spielen-und-mod-menü).

---

## Schnellstart

Voraussetzungen: Windows 10/11 und das [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
Als Editor eignen sich Visual Studio 2026 oder JetBrains Rider.

```powershell
git clone https://github.com/juliuswiesner12-glitch/Minecraft-Bedrock-Client.git
cd Minecraft-Bedrock-Client

dotnet build                                   # alles bauen
dotnet test                                    # Unit-Tests ausführen
dotnet run --project src/BedrockClient.App     # App starten
```

Für das Mod-Menü zusätzlich einmal die C++-DLL bauen (siehe [Mod-Menü bauen](#mod-menü-bauen)), **bevor** du die App baust.
Wer nichts bauen möchte: Jeder Pull Request erzeugt unter *Actions → Lauf → Artifacts* eine fertige App
inklusive Mod-DLL zum Herunterladen (Artefakt **KairoClient**, darin `KairoClient.exe` starten).

In Visual Studio: `BedrockClient.sln` öffnen, `BedrockClient.App` als Startprojekt wählen, F5 drücken.

---

## Projektstruktur

```
BedrockClient.sln
├── Directory.Build.props          Gemeinsame Einstellungen aller Projekte (Nullable, Warnungen = Fehler, Version)
├── Directory.Packages.props       Zentrale Liste aller NuGet-Versionen
├── global.json                    Legt das .NET-SDK fest (10.0)
├── .github/workflows/build.yml    Automatischer Build + Tests bei jedem Push/PR
│
├── src/
│   ├── BedrockClient.App/                 Startprojekt (Composition Root)
│   │   ├── App.xaml(.cs)                  Startablauf, globale Ressourcen, Fehlerbehandlung
│   │   ├── Hosting/AppHost.cs             DI-Container: welche Schnittstelle → welche Klasse
│   │   ├── Hosting/ModuleCatalog.cs       Liste aller Module (hier neue Module eintragen)
│   │   ├── Hosting/AppearanceSync.cs      Überträgt Sprache und Theme-Einstellungen auf die Oberfläche
│   │   ├── Assets/KairoClient.ico         App-Icon (aus assets/brand erzeugt)
│   │   ├── Security/DpapiSecretProtector  Verschlüsselt das Anmelde-Token mit Windows-DPAPI
│   │   ├── ViewModels/                    MainWindowViewModel, NavigationItemViewModel
│   │   └── Views/MainWindow.xaml          Fenster mit eigener Titelleiste, Sidebar, Inhaltsbereich
│   │
│   ├── BedrockClient.Core/                Logik ohne WPF – komplett testbar
│   │   ├── Modules/                       IModule, PageRegistration, AddModule/AddPage
│   │   ├── Navigation/                    INavigationService, NavigationService, INavigationAware
│   │   ├── Settings/                      AppSettings, ISettingsService, JsonSettingsService
│   │   ├── Theming/                       ThemeKind, IThemeService, HexColor
│   │   ├── Localization/                  Loc (Übersetzungen), AppLanguage, Strings/en.json + de.json
│   │   ├── Accounts/                      Konten: IAuthService, AuthService, IAuthBackend, Token-Speicher, Eingabeprüfung
│   │   ├── Accounts/Development/          DevAuthBackend (simulierter Server), DevPurchaseService (Demo-Kauf)
│   │   ├── Premium/                       Abo-Stufen, Entitlements, FeatureKeys, PlanCatalog, IFeatureAccess, IPurchaseService
│   │   └── Hosting/                       IAppPaths (wo die App schreiben darf)
│   │
│   ├── BedrockClient.UI/                  Gemeinsames Aussehen
│   │   ├── Themes/Palettes/               Dark.xaml, Midnight.xaml, Emerald.xaml (Farbpaletten)
│   │   ├── Themes/Styles/                 Accent, Typography, Controls (Buttons, Schalter, Karten …), Brand (Logo)
│   │   ├── Localization/TrExtension.cs    {loc:Tr Schlüssel} – übersetzter Text in XAML
│   │   ├── Themes/Theme.xaml              Bündelt alle Styles
│   │   ├── Theming/ThemeService.cs        Wechselt Palette und Akzentfarbe zur Laufzeit
│   │   ├── Navigation/                    PageTemplateRegistrar (ViewModel → View)
│   │   └── Converters/                    Kleine Helfer für Bindings
│   │
│   ├── BedrockClient.Modules.Dashboard/   Modul: Startseite
│   ├── BedrockClient.Modules.Statistics/  Modul: Beispiel für ein Premium-Modul (Platzhalter)
│   ├── BedrockClient.Modules.Account/     Modul: Anmelden, Registrieren, Profil, Pakete, Hinweis "gesperrt"
│   ├── BedrockClient.Modules.Launcher/    Modul "Spielen": Minecraft starten, Mod-DLL laden (Windows-Teil)
│   ├── BedrockClient.Modules.Replay/      Modul "Replays": Replay-Test 2 starten (Oberfläche)
│   ├── BedrockClient.Replay/              Replay-Server ohne WPF: RakNet, Minecraft-Batches, Abspielen – testbar
│   └── BedrockClient.Modules.Settings/    Modul: Einstellungen
│
├── native/                            Mod-DLL in C++ (läuft IM Minecraft-Prozess)
│   ├── CMakeLists.txt                 Bauanleitung; lädt Dear ImGui + MinHook automatisch
│   └── src/
│       ├── dllmain.cpp                Einstiegspunkt: startet die Einrichtung in einem eigenen Thread
│       ├── core/                      Log, Einstellungsdatei (mods.cfg), Pfade, gemeinsamer Zustand
│       ├── hooks/RenderHook.cpp       Hängt sich in DirectX "Bild anzeigen" (Present) und zeichnet das Overlay
│       ├── game/                      Hooks in Minecraft-Interna: Signatursuche, Version, Absturzschutz
│       ├── hooks/InputHook.cpp        Taste K, Maus fürs Menü, Klick-Zähler für CPS
│       ├── mods/                      Mod-Basisklasse, ModManager und die einzelnen Mods
│       ├── render/                    Spielbild kopieren und mit Effekten zeichnen (Lupe, Aufhellung, Farbfilter)
│       ├── replay/                    Replay Mod (im Aufbau): zurzeit Replay-Test 1, die Paket-Diagnose
│       └── ui/                        Mod-Menü mit Seitenleiste, Bedienelemente, Design, Sprache (Lang.h)
│
├── tools/nethernet-bridge/            Kleines Go-Programm: übersetzt NetherNet (Minecraft ab 1.26.60) ↔ RakNet
│
├── assets/brand/                      Kairo-Logo als SVG/PNG und Skript, das daraus das App-Icon erzeugt
├── website/                           Entwurf der Website (statisch, siehe website/README.md)
│
└── tests/
    └── BedrockClient.Core.Tests/          xUnit-Tests für Navigation, Einstellungen, Farben, Module, Konten, Premium
```

### Abhängigkeiten zwischen den Projekten

```
                       BedrockClient.App
         /         |          |          |          \
 Modules.Dashboard  .Launcher  .Statistics  .Account  .Settings
         \         |          |          |          /
          BedrockClient.UI
                  |
          BedrockClient.Core      ← kennt kein WPF
```

Die Pfeile zeigen nur nach unten. **Core** kennt niemanden, **Module** kennen sich gegenseitig nicht,
und nur die **App** kennt alle. Dadurch kann man ein Modul ändern oder entfernen, ohne andere anzufassen.

---

## Wichtige Entscheidungen und warum

### 1. .NET 10 (LTS) und WPF
.NET 10 ist eine Long-Term-Support-Version mit Updates bis November 2028. Für ein langfristiges Projekt ist das
stabiler als die kurzlebigen Zwischenversionen. WPF ist ausgereift, gut dokumentiert und erlaubt komplett eigene Designs.

### 2. Aufteilung in mehrere Projekte
Ein einziges großes Projekt wäre am Anfang einfacher, wird aber schnell unübersichtlich. Die Trennung erzwingt saubere
Grenzen: Der Compiler verhindert zum Beispiel, dass Core-Code aus Versehen WPF benutzt.
Das macht die Logik testbar, und die Tests laufen sogar ohne Windows.

### 3. MVVM mit CommunityToolkit.Mvvm
**MVVM** (Model–View–ViewModel) trennt das Aussehen (XAML-View) vom Verhalten (ViewModel).
Die Views enthalten praktisch keinen Code; sie zeigen nur an, was das ViewModel bereitstellt.
Das [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/) von Microsoft erzeugt den
wiederkehrenden Code automatisch:

```csharp
[ObservableProperty]
public partial bool CompactSidebar { get; set; }   // erzeugt Property + Änderungsbenachrichtigung

[RelayCommand]
private void ResetToDefaults() => ...              // erzeugt ResetToDefaultsCommand für Buttons
```

### 4. Dependency Injection mit Microsoft.Extensions.Hosting
Klassen erstellen ihre Abhängigkeiten nicht selbst, sondern bekommen sie im Konstruktor übergeben.
Welche Implementierung genutzt wird, steht an genau einer Stelle: `AppHost.cs`.
Das ist derselbe Standard wie in ASP.NET Core, bringt Logging gleich mit und erleichtert Tests (dort übergibt man einfach Testobjekte).

### 5. Modulsystem (`IModule`)
Jede Funktion ist ein Modul. Ein Modul sagt, wie es in der Sidebar heißt, welches Icon es hat, wo es steht,
und registriert seine eigenen Seiten. **Die Sidebar wird aus den Modulen erzeugt** und steht nicht fest im XAML.

Bewusst **kein** Nachladen von DLLs zur Laufzeit (Plugins): Das bringt am Anfang viel Komplexität
(Versionen, Sicherheit, Fehlersuche) bei wenig Nutzen. Die Schnittstelle ist so gebaut, dass man das später ergänzen kann.

### 6. Navigation über ViewModels
Der `INavigationService` kennt nur ViewModels. Welche View dazu gehört, meldet jedes Modul mit
`services.AddPage<MeinViewModel, MeineView>()`. Beim Start erzeugt `PageTemplateRegistrar` daraus WPF-DataTemplates.
Im Hauptfenster genügt deshalb ein einziges `ContentControl`, das an die aktuelle Seite gebunden ist.

Seiten-ViewModels können `INavigationAware` implementieren, um beim Betreten/Verlassen benachrichtigt zu werden
(die Einstellungsseite nutzt das, um Ereignis-Abos sauber wieder abzumelden).

### 7. Theme-System
- **Paletten** (`Themes/Palettes/*.xaml`) definieren alle Grundfarben unter festen Namen wie `BackgroundBrush`,
  `SurfaceBrush`, `TextPrimaryBrush`. Jede Palette hat exakt dieselben Schlüssel.
- **Styles** benutzen ausschließlich `{DynamicResource …}`. Dadurch aktualisiert sich die Oberfläche sofort,
  wenn der `ThemeService` die Palette austauscht – ohne Neustart.
- **Akzentfarbe** ist frei wählbar. Der `ThemeService` berechnet daraus automatisch eine Hover-Variante, einen
  transparenten Hintergrundton und eine lesbare Textfarbe (Schwarz oder Weiß, je nach Helligkeit).

Eine neue Palette hinzufügen: `Dark.xaml` kopieren, Farben anpassen, einen Wert in `ThemeKind` ergänzen
und in `SettingsViewModel.ThemeOptions` eintragen.

### 8. Einstellungen
`JsonSettingsService` speichert `AppSettings` als lesbare JSON-Datei unter `%AppData%\BedrockClient\settings.json`.

- Jede Änderung wird **sofort gespeichert**; es gibt keinen „Speichern“-Button, den man vergessen kann.
- Geschrieben wird zuerst in eine temporäre Datei, die dann die alte ersetzt. Ein Absturz beim Schreiben
  zerstört so nie die vorhandenen Einstellungen.
- Eine beschädigte Datei wird als `settings.json.broken` gesichert, die App startet mit Standardwerten.
- Ungültige Werte (z. B. eine kaputte Farbe) werden beim Laden korrigiert.
- Neue Einstellungen bekommen in älteren Dateien automatisch ihren Standardwert.

Das Einstellungs-ViewModel ändert nur die Einstellungen. Wie sich das auf das Aussehen auswirkt, entscheidet
zentral der `AppearanceSync` in der App. So gibt es genau einen Weg von „Einstellung geändert“ zu „Oberfläche aktualisiert“.

**Verfügbare Einstellungen:** Sprache (Englisch/Deutsch), Farbschema, Akzentfarbe (Vorgaben oder eigener Hex-Wert),
kompakte Sidebar, Startseite, minimiert starten, Zurücksetzen auf Standard (die Sprache bleibt dabei erhalten).

### 8a. Sprachen (Englisch und Deutsch)
Englisch ist der Standard, weil es international verstanden wird; Deutsch ist umschaltbar.
Die Sprache gilt für die App **und** das Mod-Menü im Spiel.

- **Texte der App** stehen in `src/BedrockClient.Core/Localization/Strings/en.json` und `de.json`
  (Schlüssel → Text). Sie werden in die DLL eingebettet.
- **In XAML:** `Text="{loc:Tr Settings.Title}"` (mit `xmlns:loc="clr-namespace:BedrockClient.UI.Localization;assembly=BedrockClient.UI"`).
  Diese Texte wechseln die Sprache **sofort**, ohne Neustart.
- **In C#:** `Loc.Get("Settings.Title")` oder mit Platzhalter `Loc.Format("Game.ModsFailed", fehler)`.
- Fehlt ein Text in einer Sprache, wird der englische angezeigt, fehlt er ganz, der Schlüssel selbst. Die App stürzt nie ab.
- **Tests** prüfen, dass `en.json` und `de.json` dieselben Schlüssel und Platzhalter haben und dass jeder im Code
  benutzte Schlüssel existiert. Ein Tippfehler fällt so schon beim Bauen auf.
- **Mod-Menü (C++):** Die DLL liest die Sprache aus derselben `settings.json` (bei jedem Öffnen des Menüs neu).
  Texte stehen direkt im Code nebeneinander: `ui::Tr("Settings", "Einstellungen")`.
- Protokolle (`mods.log`) und Diagnosemeldungen bleiben deutsch; sie sind für Entwickler gedacht.

Eine neue Sprache hinzufügen: siehe Kommentar in `Localization/AppLanguage.cs`.

### 8b. Name und Logo
Der sichtbare Name ist **Kairo Client** (Fenstertitel, Sidebar, Mod-Menü, `KairoClient.exe`, Website).
Das Logo ist ein „geteiltes K“ (Balken + Pfeilspitze) und liegt als Vektorgrafik an zwei Stellen:
`assets/brand/kairo-logo.svg` (Website, README, Icon) und `BedrockClient.UI/Themes/Styles/Brand.xaml` (App).
In der App nimmt das Logo die gewählte Akzentfarbe an.

Bewusst **nicht** umbenannt: Projekt- und Namespace-Namen (`BedrockClient.*`), der Datenordner
`%AppData%\BedrockClient` und die Mod-DLL `BedrockClient.Mods.dll`. Das sieht man als Benutzer kaum, und so
bleiben vorhandene Einstellungen, Anmeldung und Mod-Einstellungen erhalten. Ein Umbenennen wäre später ein
eigener, rein technischer Schritt.

### 9. Eigene Titelleiste mit `WindowChrome`
Die Standard-Titelleiste von Windows ist hell bzw. passt nicht zum Design. Mit `WindowChrome` zeichnen wir sie selbst,
behalten aber Verschieben, Größenänderung, Doppelklick-Maximieren und Aero-Snap. Bewusst ohne zusätzliche
UI-Bibliothek: weniger Abhängigkeiten, und man sieht genau, wie die Styles funktionieren.

### 10. Codequalität
- `Nullable` ist aktiv: Der Compiler warnt vor möglichen `null`-Fehlern.
- `TreatWarningsAsErrors`: Warnungen müssen behoben werden, statt sich anzusammeln.
- Paketversionen stehen zentral in `Directory.Packages.props`.
- Eine GitHub-Action baut und testet jeden Pull Request auf Windows.

### 11. Konten und Premium: erst die Grundlage, dann der Server

Ziel: Benutzer können ein Konto anlegen und später Premium mit mehr Funktionen kaufen.
Dafür braucht es am Ende einen **eigenen Server** (Konten, Abos) und einen **Zahlungsanbieter**.
Beides ist eine größere Entscheidung – deshalb steht jetzt erst die Seite in der App, so gebaut,
dass der Server später einfach "eingesteckt" wird.

**Wie die Teile zusammenspielen:**

```
 Konto-Seite (Modul)  ──►  IAuthService  ──►  IAuthBackend  ──►  heute: DevAuthBackend (lokal simuliert)
                               │                                später: echter Server über HTTPS
                               ├─► ITokenStore ──► session.dat (mit DPAPI verschlüsselt)
                               ▼
 Navigation / Sidebar ◄── IFeatureAccess  ("Darf der Benutzer Funktion X?")
```

- **Keine Passwörter auf dem PC.** Das Passwort geht nur einmal an den Server. Gespeichert wird bei
  "Angemeldet bleiben" ausschließlich ein **Refresh-Token**, verschlüsselt mit Windows-DPAPI
  (nur dein Windows-Benutzer auf diesem PC kann es lesen).
- **Zwei Tokens.** Ein kurzlebiges *Access-Token* (15 Min.) für Anfragen und ein langlebiges *Refresh-Token*
  (30 Tage), mit dem die App sich still neue Access-Tokens holt. Bei jeder Erneuerung wird das Refresh-Token
  ausgetauscht – ein gestohlenes altes Token ist dann wertlos.
- **Features statt "ist Premium?".** Module fragen nach einzelnen Funktionen (`FeatureKeys`). Welche Funktionen
  zu welchem Paket gehören, entscheidet der Server. So kann man Pakete später umbauen, ohne Module zu ändern.
- **Sperre in der App = Komfort, kein Schutz.** Echte Premium-Inhalte (z. B. Daten vom Server) muss später der
  Server nur an berechtigte Konten ausliefern. Die App kann man immer manipulieren, den Server nicht.
- **Der Test-Server** (`DevAuthBackend`) verhält sich wie ein echter: Passwörter nur als PBKDF2-Hash, Tokens nur als
  Hash, kleine künstliche Verzögerung. So kannst du alles heute schon durchklicken. Seine "Datenbank" liegt unter
  `%AppData%\BedrockClient\dev-server\accounts.json`.
- **Bezahlen** läuft später nie in der App: Die App öffnet die Bezahlseite des Anbieters im Browser, der Anbieter
  meldet dem Server "bezahlt", der Server schaltet frei. Bis dahin schaltet der Demo-Kauf Premium sofort und
  kostenlos frei.

**Ausprobieren:** App starten → *Konto* → registrieren → *Statistiken* in der Sidebar ist mit Schloss gesperrt →
*Konto* → "Premium holen (Demo)" → *Statistiken* ist offen.

**Später auf einen echten Server umstellen:** In `AppHost.cs` die drei Zeilen unter "Solange es keinen echten
Server gibt" durch die echten Umsetzungen ersetzen (z. B. `HttpAuthBackend`, `StripePurchaseService`).
Sonst ändert sich nichts.

### 12. Spielen und Mod-Menü

**Ziel:** Minecraft aus der App starten und im Spiel ein kleines Mod-Menü haben (Taste **K**),
mit Mods wie Keystrokes, CPS-Anzeige, FPS-Anzeige und Zoom.

#### Die zwei Teile

```
 ┌────────────── Kairo Client (WPF, C#) ──────────────┐          ┌──────── Minecraft.Windows.exe ────────┐
 │ Seite "Spielen"                                    │          │                                       │
 │   └► GameLauncher (Core, getestet)                 │  lädt    │  BedrockClient.Mods.dll (C++)         │
 │        ├► WindowsGameProcessHost: "minecraft:" ────┼── DLL ──►│   ├ RenderHook: zeichnet Overlay+Menü │
 │        └► WindowsModInjector: LoadLibrary im Spiel │          │   ├ InputHook: Taste K, Maus, CPS     │
 └────────────────────────────────────────────────────┘          │   └ Mods: Keystrokes, CPS, FPS, Zoom  │
                                                                 └───────────────────────────────────────┘
```

1. **Die App** startet Minecraft über den Link `minecraft:` (genau wie das Startmenü), wartet auf das Spielfenster
   und lädt dann die DLL in den Prozess. Das nennt man *DLL-Injection*: Wir lassen Minecraft per
   `CreateRemoteThread` + `LoadLibraryW` unsere DLL laden. Läuft Minecraft schon, wird nur die DLL geladen.
2. **Die DLL** läuft dann *innerhalb* von Minecraft. Sie leitet die DirectX-Funktion `Present`
   ("zeige das fertige Bild an") auf eigenen Code um, zeichnet dort mit Dear ImGui das Menü und die Overlays
   und ruft danach das Original auf.

#### Warum diese Technik?

| Entscheidung | Warum |
|---|---|
| **C++ für die DLL** | Code, der *im* Spiel läuft, muss nativ sein. C# würde eine komplette .NET-Laufzeit in Minecraft laden – groß, langsam, fehleranfällig. |
| **Dear ImGui** fürs Menü | Verbreiteter Standard für Menüs in Spiel-Mods. Wenige Dateien, schnell, frei (MIT-Lizenz). |
| **MinHook** zum Umleiten | Kleine, bewährte Bibliothek (BSD-Lizenz), die eine Funktion sicher auf eigenen Code umleitet. |
| **Nur DirectX-Hooks, keine Minecraft-Interna** | DirectX ändert sich nicht mit Minecraft-Updates. Deshalb funktionieren Menü, Keystrokes, CPS, FPS und Zoom voraussichtlich auch nach Updates weiter. |
| **DirectX 12 über D3D11On12** | Minecraft nutzt meist DirectX 12. Statt zwei Zeichenwege zu pflegen, zeichnen wir immer mit DirectX 11 und nutzen bei DX12 die offizielle Brücke von Microsoft. |
| **Startablauf in Core** | `GameLauncher` kennt nur Schnittstellen (`IGameProcessHost`, `IModInjector`). So ist er mit Unit-Tests prüfbar – ohne Windows und ohne Minecraft. |
| **Einstellungen in `mods.cfg`** | Einfache Textdatei unter `%AppData%\BedrockClient\`. Die DLL braucht dafür keine JSON-Bibliothek. |

#### Das Mod-Menü

Taste **K** (änderbar) oder der Button **„Mods“** im Start-/Pause-Menü öffnet das Menü. Links eine
Seitenleiste mit allen Mods, nach Gruppen sortiert (Anzeige, Grafik, Komfort) und durchsuchbar; ein grüner
Punkt zeigt, welche Mods an sind. Rechts stehen nur die Einstellungen der gewählten Mod. Die Seite
**Allgemein** enthält Menü-Taste, den Hauptschalter für Spiel-Hooks und deren Status.

#### Die Mods

| Mod | Gruppe | Was er macht | Wie |
|---|---|---|---|
| **Keystrokes** | Anzeige | W/A/S/D, Leertaste und Maustasten (mit CPS) | liest den Tastenzustand, nur wenn Minecraft aktiv ist |
| **CPS-Anzeige** | Anzeige | Klicks pro Sekunde links/rechts | zählt echte Mausklicks; simulierte Klicks (Autoclicker) zählen absichtlich nicht |
| **FPS-Anzeige** | Anzeige | Bilder pro Sekunde | misst ImGui ohnehin |
| **Uhrzeit** | Anzeige | Uhrzeit des PCs (24h/12h, optional Sekunden) | Windows-Uhr |
| **Spielzeit** | Anzeige | Wie lange Minecraft schon läuft, zurücksetzbar | eigene Stoppuhr |
| **Fullbright** | Grafik | Alles hell, auch in Höhlen und nachts | Spiel-Helligkeit per Hook, sonst Bildaufhellung (siehe unten) |
| **Zoom** | Grafik | `C` halten, Mausrad ändert die Stärke (die Hotbar wechselt dabei nicht). Optional startet jedes Zoomen mit einer festen Stärke | echter FOV-Zoom per Hook, sonst Lupe (siehe unten). Übergangsdauer einstellbar (Rein- und Rauszoomen getrennt), optional „Custom Cinematic Effect“ (Kamera läuft sanft an und gleitet nach) und an den Zoom angepasste Mausempfindlichkeit (ähnlich Zoomify) |
| **Fadenkreuz** | Grafik | Eigenes Fadenkreuz (Kreuz, Punkt, Kreis, Farbe, Rand) | Overlay in der Bildschirmmitte, nur während man spielt |
| **Farbfilter** | Grafik | Sättigung und Kontrast | Shader auf dem fertigen Spielbild |
| **Menü-Button** | Komfort | Button „Mods“ im Start-/Pause-Menü | erkennt Menüs daran, dass Minecraft die Maus freigibt |

Alle Anzeige-Mods kann man bei offenem Menü mit der Maus verschieben und unter **Aussehen** in Größe,
Textfarbe und Hintergrund anpassen. Alles wird in `mods.cfg` gespeichert.

#### Hooks in Minecraft-Interna (Fullbright, FOV-Zoom)

Menü und fast alle Mods hängen nur an DirectX und Windows und überstehen Updates. **Fullbright** und
**echter Zoom** brauchen dagegen Funktionen *in* Minecraft (`Options::getGamma`, `LevelRendererPlayer::getFov`).
Die findet `native/src/game/Signatures.cpp` über *Signaturen* (Byte-Muster im Programmcode). Weil sich die mit
Updates ändern, ist alles auf „lieber aus als Absturz“ ausgelegt:

1. **Nur eindeutige Treffer:** Passt ein Muster nicht genau einmal, wird der Hook nicht gesetzt. Der Mod nutzt
   dann seinen Ersatzweg (Fullbright → Bildaufhellung, Zoom → Lupe).
2. **Plausibilitätsprüfung:** Liefert die Funktion Werte, die nicht stimmen können (z. B. Sichtfeld 5000°),
   schaltet sich der Hook sofort ab und reicht nur noch das Original durch.
3. **Absturzschutz:** Stürzt Minecraft kurz nach dem Aktivieren der Hooks ab, startet es beim nächsten Mal
   einmalig ohne sie (`gamehooks.pending` in `%AppData%\BedrockClient\`).
4. **Hauptschalter:** Menü → Allgemein → „Spiel-Hooks verwenden“ (gilt ab dem nächsten Start).

**Automatische Erkennung** (`native/src/game/OptionDiscovery.cpp`): Passen die eingebauten Muster nicht (z. B. bei
1.26.70), bieten Fullbright und Zoom in ihren Einstellungen „Erkennung starten“ an. Man schiebt dann in Minecraft
unter Einstellungen > Video den Regler *Helligkeit* bzw. *Sichtfeld* einmal ganz nach links und rechts. Der Client
beobachtet alle Einstellungs-Getter (ohne etwas zu verändern), erkennt den einen, der sich passend bewegt, nutzt ihn
sofort und speichert sein Muster in `signatures.cfg`. Passen mehrere, rät er nicht, sondern bricht ab.

Status und Minecraft-Version stehen im Menü unter **Allgemein** und in `mods.log`. Nach einem Minecraft-Update
kann man neue Muster ohne neu zu bauen in `%AppData%\BedrockClient\signatures.cfg` eintragen:

```
# Name=Muster  (? = beliebiges Byte). Wird vor den eingebauten Mustern probiert.
Options::getGamma=48 83 EC 28 48 8B 01 48 8D 54 24 30 41 B8 36 00 00 00
```

#### Was (noch) nicht geht und warum

- **Button nur im Pause-/Startmenü:** Der Menü-Button erscheint auch im Inventar und Chat, weil wir ohne
  Minecraft-Interna nicht wissen, welches Menü offen ist. Genauer ginge es nur mit weiteren Hooks.
- **Minecrafts eigenes Fadenkreuz ausblenden:** bräuchte Hooks; ein Ressourcenpaket kann es ausblenden.
- **Koordinaten, Rüstungs-/Pfeilanzeige, Ping:** brauchen Daten aus dem Spiel bzw. Netzwerk, also Hooks.
- **Replay-Mod:** Im Aufbau, siehe [Replay Mod](#replay-mod-im-aufbau).
- **Taste K im Chat:** Die DLL weiß noch nicht, ob der Chat offen ist. Wer im Chat oft "k" tippt, stellt die
  Menü-Taste im Menü um (z. B. auf Einfg oder Rechte Umschalt-Taste).

#### Replay Mod (im Aufbau)

Ziel: Sessions in Welten und auf Servern aufnehmen und später mit freier Kamera, Pause und anderen
Perspektiven ansehen, mit MP4-Export. Die Replay Mod nimmt die **Netzwerkpakete** auf, die Minecraft
empfängt, und spielt sie später über einen eigenen kleinen Replay-Server auf dem PC wieder ab.
Den vollständigen Plan mit Risiken gibt es als eigenes Dokument im Projekt.

**Replay-Test 1: Paket-Diagnose** (Menü → *Replays*). Prüft, ob die Grundlage trägt:

- `game/Packets.cpp` findet in Minecraft die Funktion, die Pakete erzeugt (`MinecraftPackets::createPacket`,
  Signatur), hängt sich an die Stelle, an der jedes empfangene Paket weitergereicht wird (ein Hook pro
  Paketart), und wandelt Pakete mit Minecrafts eigener Funktion (`Packet::write`) in Bytes um.
  Den dafür nötigen `BinaryStream` findet es über einen Fehlertext im Spiel, mit Selbsttest.
- `replay/PacketDiagnostics.cpp` zählt alle Pakete nach Art und Empfänger und schreibt nach
  `%AppData%\BedrockClient\replay-test\`: `packets.txt` (Zusammenfassung) und `packets-raw.bin`
  (die ersten 15 Minuten bzw. 300 MB als Rohdaten zum Auswerten).
- Die Hooks **lesen nur**: Jedes Paket geht unverändert an Minecraft weiter. Passt der Aufbau nicht zur
  Minecraft-Version, werden keine Hooks gesetzt und das Menü nennt den Grund.

**Replay-Test 2: Mini-Replay-Server** (Kairo Client → Seite *Replays*). Spielt eine `packets-raw.bin` aus
Test 1 an Minecraft ab. Ablauf:

1. Der Kairo Client startet einen kleinen Server auf `127.0.0.1` (Port 19140, sonst ein freier). Er ist
   nur vom eigenen PC aus erreichbar.
2. Er öffnet `minecraft://connect/?serverUrl=127.0.0.1&serverPort=…`; Minecraft verbindet sich
   (oder man fügt den Server im Spiel von Hand hinzu: `127.0.0.1`, Port wie angezeigt).
3. Der Server spielt die Pakete ab, die das Spiel damals **empfangen** hat, mit den Zeitabständen der Aufnahme.

Aufbau (`src/BedrockClient.Replay`, ohne WPF, mit Unit-Tests in `tests/BedrockClient.Replay.Tests`):

- `Protocol/RakNet/`: das Netzwerkprotokoll unter Minecraft (UDP). Verbindungsaufbau, Bestätigungen (ACK/NACK),
  Nachsenden verlorener Datagramme, Teilen großer Nachrichten, Reihenfolge. Senderate über ein Fenster,
  damit die vielen Megabyte Chunks am Anfang das Spiel nicht überfluten.
- `Protocol/Bedrock/GameBatch.cs`: Minecraft-"Batches" (`0xFE`, Kompression "Flate"). Keine Verschlüsselung:
  Der Server schickt nie `ServerToClientHandshake`, die Verbindung bleibt deshalb unverschlüsselt.
- `Capture/RawCapture.cs`: liest `packets-raw.bin` und erkennt, welcher Empfänger das Spiel ist.
- `Playback/ReplayScript.cs`: das "Drehbuch". Aus den Paketen, die das Spiel damals **gesendet** hat, liest es ab,
  worauf der Server gewartet hat (RequestNetworkSettings, Login, ResourcePackClientResponse,
  RequestChunkRadius). Beim Abspielen gilt dieselbe Reihenfolge. Pakete, die die Wiedergabe stören würden
  (Verschlüsselung, Disconnect, Transfer), werden ausgelassen.
- `Playback/ReplaySession.cs`: sendet zur richtigen Zeit und protokolliert, was das Spiel schickt –
  inklusive Warnungen, wenn es ein Paket nicht lesen kann (`PacketViolationWarning`).
- Protokoll: `%AppData%\BedrockClient\replay-test\replay-server.log`.

**Warum eine NetherNet-Brücke?** Seit 1.26.60 verbindet sich Minecraft für Windows mit eigenen Servern nicht
mehr über RakNet (UDP), sondern über **NetherNet**: Es fragt zuerst per HTTP (`GET /v1/join`, dann
`POST /v1/join/…` mit einem WebRTC-Angebot) auf demselben Port an und schickt die Spieldaten danach über
WebRTC-Datenkanäle. Ein reiner RakNet-Server bekommt vom Spiel gar nichts (Fehler "Terracotta").

Deshalb startet der Kairo Client zusammen mit dem Server `tools/kairo-nethernet-bridge.exe`
(Quelltext in `tools/nethernet-bridge`, Go, nutzt die MIT-Bibliotheken go-nethernet von df-mc und pion/webrtc):

- Sie wartet auf `127.0.0.1:<Port>` (TCP/HTTP) auf Minecraft und baut die WebRTC-Verbindung auf.
- Für jedes verbundene Spiel öffnet sie eine RakNet-Verbindung zum Replay-Server (`127.0.0.1:<Port>`, UDP)
  und reicht die Batches durch. NetherNet-Batches haben kein `0xFE` am Anfang: Die Brücke ergänzt es
  bzw. entfernt es.
- Ihr Schlüssel (`replay-test\nethernet-identity.pem`) bleibt gleich, damit Minecraft dem Server nach
  dem ersten Mal weiter vertraut.
- Ihre Meldungen stehen mit `[NetherNet]` im Protokoll des Replay-Servers.
- Bauen: Go installieren, dann in `tools/nethernet-bridge`
  `GOOS=windows GOARCH=amd64 go build -trimpath -o bin/kairo-nethernet-bridge.exe .`
  Die App kopiert die Datei beim Bauen nach `tools/`. Die GitHub-Action macht das automatisch.

Beim ersten Start fragt Windows evtl., ob die Brücke ins Netzwerk darf: **Zulassen** wählen
(Abbrechen kann eine Sperr-Regel anlegen). Minecraft fragt evtl., ob man dem Server vertraut: bestätigen.

Geprüft wurde der Server zusätzlich mit dem quelloffenen Minecraft-Client von gophertunnel (Protokoll 2259 =
1.26.70): Er verbindet sich, meldet sich an und liest alle Pakete einer echten Einzelspieler-Aufnahme ohne Fehler –
direkt über RakNet und auch über NetherNet durch die Brücke.

**Replay-Schritt 3: Zuschauer-Modus.** Beim Abspielen ist man nicht mehr der aufgenommene Spieler, sondern
ein unsichtbarer Zuschauer, der frei herumfliegt. Der aufgenommene Spieler läuft als eigene Figur (mit Skin)
durch die Welt. Das macht `Playback/SpectatorConversion.cs`, bevor die Wiedergabe beginnt:

- `StartGame`: Der Zuschauer bekommt neue Nummern und den Spielmodus "Zuschauer". Die alten Nummern gehören
  ab dann der Figur. Pakete an diese Nummern (Rüstung, Gegenstand in der Hand, Schleichen ...) treffen
  damit automatisch die Figur.
- Spielerliste: Der Eintrag des aufgenommenen Spielers bekommt eine neue UUID, weil Zuschauer und Figur
  dasselbe Konto sind. Über diese UUID findet das Spiel den Skin.
- Nach `PlayStatus` "PlayerSpawn": `AddPlayer` lässt die Figur erscheinen.
- Was das Spiel damals **gesendet** hat, wird zu Paketen an das Spiel: `PlayerAuthInput` wird zu
  `MovePlayer`; `Animate` (Arm schwingen) und `MobEquipment` gehen unverändert durch.
- Pakete nur für den eigenen Spieler fallen weg: Lebenspunkte, Spielmodus, Fähigkeiten, Bewegungskorrekturen.

Damit das auch auf Servern geht, liest die Mod seit diesem Schritt mit, was das Spiel **sendet**
(`kObservedSentIds` in `native/src/game/Packets.h`): Bewegung, Arm schwingen, Gegenstand in der Hand, Bauen und
Interagieren. Dafür hängt sie sich in `writeWithSerializationMode` (Bauplan-Eintrag 5) dieser Paketarten ein: Darüber
wandelt Minecraft gesendete Pakete um, und die Mod wandelt sie in dem Moment selbst um (wie empfangene Pakete). Diese Pakete stehen mit Empfänger `0x80` in `packets-raw.bin`. `Login` wird nie gespeichert,
außer den ersten 4 Bytes (Protokollnummer), denn es enthält die Zugangsdaten des Kontos. Die Reihenfolge der
Anmeldung leitet der Replay-Server bei Server-Aufnahmen deshalb selbst ab.

**Replay-Schritt 4: Wiedergabe steuern** (Kairo Client → Seite *Replays*, unter dem Fortschrittsbalken):
Pause/Weiter, Langsamer/Schneller (0,25× bis 8×), ±10 Sekunden und ein Schieberegler für die Stelle.

- `ReplaySession` hat eine eigene Uhr für die Aufnahme. Sie läuft in der Welt mit `Speed` und steht bei `Paused`.
  Die Anmeldung läuft immer 1:1 durch, sonst bricht Minecraft sie ab.
- Vorspulen: alle Pakete bis zur Zielstelle gehen sofort raus (`SeekForward`), danach läuft die Uhr normal weiter.
- Zurückspulen geht nicht direkt, denn Minecraft kann Gesendetes nicht "vergessen". Der Server schickt deshalb ein
  `Transfer`-Paket an sich selbst: Minecraft verbindet sich neu, und die neue Verbindung spult bis zur Stelle vor.
  Klappt der Transfer nicht, merkt sich der Server die Stelle für das nächste Verbinden ("Erneut verbinden").
- Pause und Geschwindigkeit bleiben beim Neuverbinden erhalten.
- Die Oberfläche ruft `ReplayServer.SetPaused/SetSpeed/Seek/SeekBy` auf. Die Befehle landen in einer Warteschlange,
  die der Server-Thread abarbeitet, damit Verbindung und Sitzung weiter ohne Sperren auskommen.

**Replay-Schritt 5: Abspielen direkt im Spiel** (Mod-Menü → *Replays* → *Replays anschauen*). Man klickt auf eine
Aufnahme, tritt dem Server „Kairo Replay“ bei und wechselt danach Aufnahmen direkt im K-Menü. Der Kairo Client muss
dafür nicht offen sein.

- Minecraft zeigt eine Welt nur an, wenn ein Server sie schickt (auch Einzelspielerwelten laufen intern so).
  Der Replay-Server bleibt also, aber unsichtbar: Die Mod startet `KairoReplayHost.exe` (liegt neben
  `KairoClient.exe`, Projekt `src/BedrockClient.ReplayHost`). Das Programm hat kein Fenster, startet Server und
  NetherNet-Brücke und öffnet den `minecraft://connect`-Link.
- Steuerung über eine Named Pipe mit Textbefehlen (`status`, `pause`, `resume`, `speed`, `seek`, `seekby`, `leave`,
  siehe `ReplayControl.cs`). Die Mod-Seite steckt in `native/src/replay/ReplayPlayer.cpp` (eigener Thread, das
  Zeichnen wartet nie auf die Pipe).
- Der `minecraft://connect`-Link wird von Minecraft 1.26.70 ignoriert (bei Frank getestet: aus der Mod, über die
  Windows-Oberfläche und per Win+R). Deshalb tritt man dem Server einmal über *Spielen → Server → Kairo Replay*
  (127.0.0.1 : 19140) bei. Danach wechselt `load <Datei>` die Aufnahme ohne Verlassen: Der Server schickt ein
  `Transfer` zu sich selbst (wie beim Zurückspulen). Die Mod versucht den Link trotzdem, falls er künftig wieder geht.
- `leave` schickt ein `Disconnect` ohne Fehlerbildschirm: Minecraft geht direkt ins Hauptmenü zurück.
- Kein Prozess bleibt übrig: Das Programm läuft in einem Job-Objekt von Minecraft, beendet sich, wenn die Pipe
  zugeht, und beobachtet zusätzlich Minecraft (`--parent-pid`). Verlässt man die Welt selbst, beendet die Mod das
  Replay nach ein paar Sekunden.
- Aufnahmen: alle `*.bin` in `%AppData%\BedrockClient\replays` und `replay-test`, neueste zuerst.
  Protokoll: `replay-test\replay-host.log`.

#### Fair Play

Die Mods sind rein visuell bzw. Komfort, wie bei Onix/Flarial. **Nicht** enthalten und auch nicht geplant:
Reach, Killaura, Autoclicker, Fly/Speed, X-Ray, Paketmanipulation oder das Umgehen von Anticheats.
Teste zuerst im Einzelspieler. Auf Servern nur, wenn Clients dort erlaubt sind – im Zweifel vorher fragen.

#### Wenn etwas nicht klappt

`%AppData%\BedrockClient\mods.log` – dort schreibt die DLL jeden Schritt hinein (welche DirectX-Version,
ob das Overlay bereit ist, Fehler beim Einhängen).

---

## Ein neues Modul hinzufügen

Beispiel: ein Modul „Server-Favoriten“.

1. **Projekt anlegen** – am einfachsten das Dashboard-Projekt kopieren und umbenennen:
   `src/BedrockClient.Modules.Servers/BedrockClient.Modules.Servers.csproj`, dann `dotnet sln add …`.
2. **ViewModel und View** erstellen: `ServersViewModel` (erbt von `ObservableObject`) und `ServersView.xaml` (UserControl).
3. **Modulklasse** schreiben:

   ```csharp
   public sealed class ServersModule : IModule
   {
       public string Id => "servers";
       public string DisplayName => "Server";
       public string IconGlyph => "";           // Icon aus "Segoe Fluent Icons"
       public int Order => 10;                        // nach dem Dashboard (0)
       public NavigationPlacement Placement => NavigationPlacement.Top;
       public Type PageViewModelType => typeof(ServersViewModel);

       public void RegisterServices(IServiceCollection services)
       {
           services.AddPage<ServersViewModel, ServersView>();
           // eigene Services des Moduls hier registrieren
       }
   }
   ```

4. **Registrieren**: Projekt in `BedrockClient.App` referenzieren und in `ModuleCatalog.cs` eine Zeile ergänzen:
   `services.AddModule<ServersModule>();`

Fertig – der Eintrag erscheint in der Sidebar und kann als Startseite gewählt werden.

**Premium-Modul?** Eine Zeile mehr in der Modulklasse genügt:
`public string? RequiredFeature => FeatureKeys.MeineFunktion;` (Konstante in `Core/Premium/Entitlements.cs` ergänzen
und im `PlanCatalog` dem Premium-Paket zuordnen). Ohne Freischaltung zeigt die Sidebar ein Schloss, und statt
der Seite erscheint ein Hinweis mit Link zum Konto. Vorlage: `BedrockClient.Modules.Statistics`.

---

## Mod-Menü bauen

Die Mod-DLL ist C++ und wird mit **CMake** und dem **MSVC-Compiler** gebaut.

1. **Visual Studio 2022 oder 2026** installieren, mit der Arbeitslast **"Desktopentwicklung mit C++"**
   (enthält CMake und das Windows SDK).
2. Im Ordner des Projekts eine *Developer PowerShell for VS* öffnen und:

   ```powershell
   cmake -S native -B native/build -A x64          # einmalig: lädt Dear ImGui + MinHook und richtet alles ein
   cmake --build native/build --config Release     # baut native/build/bin/Release/BedrockClient.Mods.dll
   dotnet build                                    # App bauen – kopiert die DLL nach ...\mods\
   ```

3. App starten → **Spielen** → **Minecraft starten**. Im Spiel **K** drücken.

> Läuft Minecraft noch mit geladener DLL, ist die Datei gesperrt. Zum Neu-Bauen Minecraft vorher schließen.

## Einen neuen Mod hinzufügen

1. In `native/src/mods/` zwei Dateien anlegen, Vorlage: `FpsCounter.h/.cpp`.
   Für eine Anzeige auf dem Bildschirm von `HudMod` ableiten und `DrawHud()` füllen.
2. In `native/src/mods/ModManager.cpp` in `CreateMods()` eine Zeile ergänzen.
3. Die `.cpp`-Datei in `native/CMakeLists.txt` bei `add_library(BedrockClientMods ...)` eintragen.

Das Menü zeigt den Mod automatisch in der Seitenleiste an (Gruppe über `GetCategory()`); Ein/Aus,
HUD-Position und -Aussehen werden gespeichert. Braucht der Mod eine Funktion in Minecraft, legt er den Hook in
`InstallHooks()` über `game::CreateHook(...)` an (Vorlage: `Fullbright.cpp`) und hat immer einen Ersatzweg.
Gemeinsame Bedienelemente (Schalter, Tastenbelegung, Farbwähler) liegen in `native/src/ui/Widgets.h`.

---

## Ideen für die nächsten Schritte

- Menü-Button nur im Pause-/Startmenü (Bildschirmname per Hook erkennen)
- Mods direkt in der App ein-/ausschalten (gemeinsame `mods.cfg`)

- Echten Konto-Server und Zahlungsanbieter anbinden (siehe Abschnitt 11)
- Weitere Module, z. B. Server-Favoriten mit Online-Status, Statistiken, Community-News
- Logging in eine Datei für einfachere Fehlersuche
- Installer (z. B. MSIX)

