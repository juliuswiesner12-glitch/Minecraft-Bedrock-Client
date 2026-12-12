# Website (Entwurf)

Statische Seite ohne Build-Schritt: `index.html`, `styles.css`, `script.js`.
Zum Ansehen einfach `index.html` im Browser öffnen.

| Was ändern? | Wo? |
|---|---|
| Name des Clients | `script.js` → `const BRAND` (und Fallback im `<title>` von `index.html`) |
| Farben | `styles.css` → Variablen in `:root` (aus der App-Palette "Dark" übernommen) |
| Download-Link | `index.html` → Element mit `data-download`: `href` setzen, `is-disabled` und `aria-disabled` entfernen |
| Preise / Pakete | `index.html` → Abschnitt `#premium` |
| Mods | `index.html` → Abschnitt `#mods`, `data-status="live"` oder `"planned"` |

Name und Logo stehen fest: **Kairo Client**, Logo in `logo.svg` (Kopie von `assets/brand/kairo-logo.svg`).

Noch offen: echte Screenshots statt des CSS-Mockups,
 Impressum/Datenschutz
(in Deutschland Pflicht, sobald die Seite öffentlich ist), Installer-Link, Hosting (z. B. GitHub Pages).
