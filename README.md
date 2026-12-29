<p align="center">
  <img src="docs/bilder/drucker.svg" alt="PhoMiniPrint – Mini-Thermodrucker mit Papierstreifen, 40 mm Maßangabe und Bluetooth-Verbindung zum PC" width="720">
</p>

<h1 align="center">
  <img src="docs/bilder/icon.svg" alt="" width="40" align="center"> PhoMiniPrint
</h1>

<p align="center">
  Deutsches Windows-Programm zum Drucken in <b>exakter Größe</b> auf dem Mini-Thermodrucker <b>Phomemo T02</b> über Bluetooth.
</p>

---

## Ziel

- Bilder **millimetergenau** drucken (±1 mm), Seitenverhältnis bleibt erhalten
- **Bandansicht**: Bild wird ins Band eingepasst und mit der Maus angepasst
- Drehen um 0°, 90°, 180° und 270°
- Ränder links, rechts, oben und unten einzeln einstellbar
- **Kalibrierung** mit Testseite, Werte werden gespeichert
- **Text mit Symbolen** drucken
- **Bildkonverter**: druckt Fotos und Screenshots vollständig gerastert, auf Wunsch freigestellt ohne Hintergrund
- **Verbindet sich von selbst** beim Start und sobald der Drucker eingeschaltet wird; die **Verbindungszeit** ab Programmstart steht immer in der Statusleiste
- Verbindung über **Bluetooth**, Oberfläche komplett auf **Deutsch**
- **Jede Bildschirmgröße**: Das Fenster öffnet auf jedem Bildschirm (13 bis 27 Zoll) vollständig sichtbar, der Inhalt wächst und schrumpft im Verhältnis mit; nach einem Bildschirmwechsel kommt das Fenster von selbst zurück
- **Hell oder dunkel**: Menü **Ansicht** mit Hell (Standard), Dunkel oder wie Windows und sechs Farbthemen (Graphit, Messgerät, Stahlblau, Windows 11, Monochrom, Petrol); die Wahl wird gespeichert
- Windows 11, Auslieferung als **Installer**, C# mit .NET (WPF)

## Stand

✅ **Version 1.0.9** – alle Meilensteine M0–M8 umgesetzt, Abnahme siehe [docs/ABNAHME.md](docs/ABNAHME.md). Neu in 1.0.9: Fenster passt auf jeden Bildschirm von 13 bis 27 Zoll. Neu in 1.0.8: MCP-Server für KI-Programme. Neu in 1.0.7: Sprechblasen an allen Reglern und Knöpfen. Neu in 1.0.6: Verbindung wird vor jedem Druck geprüft und bei Bedarf erneuert. Seit 1.0.5: Neue Bilder nutzen die volle Bandbreite, Verbindungszeit ab Programmstart. Seit 1.0.4: Bilder werden standardmäßig vollständig gedruckt (Vorlagen Original, Freigestellt, Logo), Verbindungszeit in der Statusleiste. Seit 1.0.3: Beim Update erscheint das Setup-Fenster ganz vorne. Seit 1.0.2: Bildkonverter (Objekt und Hintergrund getrennt gerastert). Seit 1.0.1: Update-Prüfung auf Knopfdruck. Exakter Druck 40 × 40 mm am Gerät bestätigt. Installer: `tools/installer_bauen.ps1`.

```bash
dotnet build PhoMiniPrint.slnx
dotnet test PhoMiniPrint.slnx
```

| Dokument | Inhalt |
|---|---|
| [Anforderungen](docs/REQUIREMENTS.md) | fachlich freigegebene Anforderungen |
| [Funktionales Design](docs/FUNCTIONAL_DESIGN.md) | alle Funktionen im Detail |
| [Prozessabläufe](docs/PROCESS_FLOWS.md) | Abläufe als Diagramme |
| [Architektur](docs/ARCHITECTURE.md) | Komponenten, Maßsystem, T02-Protokoll |
| [Umsetzungsplan](docs/IMPLEMENTATION_PLAN.md) | Meilensteine M0–M8 |
| [Analyse](docs/ANALYSIS_SUMMARY.md) · [Offene Fragen](docs/OPEN_QUESTIONS.md) · [Eingabe](docs/REQUIREMENTS_INPUT.md) · [Entwurf](docs/REQUIREMENTS_DRAFT.md) | Herleitung |

## Bildkonverter

Ein Thermodrucker kennt nur Schwarz und Weiß. PhoMiniPrint wandelt jedes Bild deshalb in Druckauflösung (8 Punkte/mm) um. Neue Bilder nutzen die **volle Bandbreite** (48 mm): Die Länge passt sich an, Hochformat wird gedreht und in der Ansicht aufrecht gezeigt. Für Etiketten mit fester Länge unter **Neue Bilder** auf **In Etikett** umschalten.

Drei Vorlagen stehen zur Wahl:

- **Original** (Standard) – das ganze Bild wird gleichmäßig gerastert, nichts wird weggeschnitten; Weiß bleibt Papierweiß, kleine Schrift bleibt scharf. Für Fotos, Screenshots und Bilder mit Text.
- **Freigestellt** – vom Bildrand aus wird der Hintergrund gesucht und weggelassen (wahlweise als ruhige **Fläche** oder abgeschwächtes **Bild** gedruckt); die Tonwerte werden nur über das Objekt verteilt, auf Wunsch mit Umrisslinie. Für Porträts und einzelne Gegenstände.
- **Logo** – reines Schwarz-Weiß mit fester Schwelle. Für Logos und Strichzeichnungen.

Jede Vorlage lässt sich mit den Reglern weiter anpassen (Intensität, Kontrast, Tonwert-Ausgleich, Details, Rasterung nach Atkinson oder Floyd–Steinberg).

Die Regler stehen unter **BILDKONVERTER**, sobald ein Bild ausgewählt ist, und gelten je Bild. Die Bandansicht zeigt sofort das Druckergebnis. Text wird weiterhin scharf über **Stärke für Schwarz** gedruckt.

<img src="docs/bilder/bildkonverter.png" alt="Senkrechte Bandansicht mit gerastertem Demo-Porträt in voller Bandbreite und Karte Bildkonverter mit den Vorlagen Original, Freigestellt und Logo" width="720">

## KI-Anbindung (MCP)

Mit `phominiprint-mcp.exe` können KI-Assistenten Etiketten entwerfen und drucken, über das [Model Context Protocol](https://modelcontextprotocol.io). Es ist eine einzelne Datei und braucht das installierte Programm nicht; Ränder, Kalibrierung und Druckdichte übernimmt sie aus dessen Einstellungen.

Datei von den [Releases](https://github.com/wikischwemler-ops/PhoMiniPrint/releases/latest) laden, in einen Ordner deiner Wahl legen und einmal eintragen.

Der Server läuft mit jedem KI-Programm, das MCP über stdio unterstützt. Die meisten nehmen diesen Eintrag in ihrer MCP-Konfiguration:

```json
{"mcpServers": {"phominiprint": {"command": "C:\\Tools\\phominiprint-mcp.exe"}}}
```

| Programm | Wo eintragen |
|---|---|
| Claude Desktop | Einstellungen, Entwickler, Konfiguration bearbeiten |
| Gemini CLI | `%USERPROFILE%\.gemini\settings.json` |
| GitHub Copilot | `%USERPROFILE%\.copilot\mcp-config.json`, im Eintrag zusätzlich `"type": "stdio", "tools": ["*"]` |
| ChatGPT, Codex | `codex mcp add phominiprint -- "C:\Tools\phominiprint-mcp.exe"` |
| Claude Code | `claude mcp add --scope user phominiprint -- "C:\Tools\phominiprint-mcp.exe"` |

Andere Programme: dort einen MCP-Server vom Typ „stdio“ mit demselben Befehl anlegen.

| Werkzeug | Aufgabe |
|---|---|
| `drucker_status` | Sucht den gekoppelten T02, fragt Akku und Papier ab |
| `etikett_vorschau` | Zeigt ein Etikett aus Text, Bild oder beidem genau so, wie es gedruckt würde |
| `etikett_drucken` | Druckt dasselbe Etikett, bis zu 10 Kopien |

Den Drucker kann immer nur ein Programm benutzen: Zum Drucken über die KI bitte PhoMiniPrint schließen. Texte und Vorschaubilder gehen an den Anbieter der KI.

## Installer bauen

Voraussetzungen: .NET 10 SDK und [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```bash
powershell -ExecutionPolicy Bypass -File tools/installer_bauen.ps1
```

Ergebnis: `artefakte/PhoMiniPrint-Setup-<Version>.exe`, mit eingebauter .NET-Laufzeit, `artefakte/phominiprint-mcp.exe` und `artefakte/SHA256SUMS.txt`. **Alle drei Dateien gehören an jedes Release** (sonst verweigert die Update-Funktion die Installation), z. B. `gh release create v<Version> artefakte/PhoMiniPrint-Setup-<Version>.exe artefakte/SHA256SUMS.txt`. Die Versionsnummer steht nur in `Directory.Build.props`. Das Programm-Icon wird mit `tools/icon_erzeugen.ps1` aus `src/PhoMiniPrint.App/Ressourcen/ProgrammIcon.xaml` erzeugt.

## Updates

Unter **Hilfe → Nach Updates suchen …** (oder im Info-Fenster) fragt PhoMiniPrint auf Knopfdruck das neueste [GitHub-Release](https://github.com/wikischwemler-ops/PhoMiniPrint/releases) ab – nie im Hintergrund, ohne Konto und ohne persönliche Daten. Dafür dient die Weiterleitung von `releases/latest` auf das Release-Tag, nicht die GitHub-API (die erlaubt ohne Anmeldung nur 60 Anfragen pro Stunde). Ist eine neuere Version da, lädt **Herunterladen und installieren** die `SHA256SUMS.txt` des Releases und den darin genannten Installer nach `%TEMP%`, prüft die Prüfsumme und startet den Setup-Assistenten, durch den man selbst klickt; PhoMiniPrint beendet sich dabei. Fehlt die Prüfsumme oder stimmt sie nicht, wird nichts installiert.

<img src="docs/bilder/update-pruefung.png" alt="Update-Bereich im Info-Fenster: Version 1.0.9 ist verfügbar, Knopf Herunterladen und installieren" width="480">

## Hintergrund

[TiMini-Print](https://github.com/Dejniel/TiMini-Print) druckt bereits auf dem T02, kann aber nicht in exakter Größe drucken. Es dient als Referenz für das Bluetooth-Druckprotokoll (Apache-2.0).

## Mitarbeit

Branches nur zweistufig `xxx/yyy` (z. B. `feat/bandansicht`), Änderungen per Pull Request nach `main`. Hooks einmal je Klon aktivieren: `tools\git_hooks_einrichten.bat`.

---

<sub>Phomemo ist eine Marke des jeweiligen Inhabers. PhoMiniPrint ist ein unabhängiges Projekt.</sub>
