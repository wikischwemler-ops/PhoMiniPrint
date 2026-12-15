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
- **Bildkonverter**: Objekt und Hintergrund werden getrennt in Graustufen umgesetzt und gerastert, damit Fotos erkennbar bleiben
- Verbindung über **Bluetooth**, Oberfläche komplett auf **Deutsch**
- Windows 11, Auslieferung als **Installer**, C# mit .NET (WPF)

## Stand

✅ **Version 1.0.3** – alle Meilensteine M0–M8 umgesetzt, Abnahme siehe [docs/ABNAHME.md](docs/ABNAHME.md). Neu in 1.0.3: Beim Update erscheint das Setup-Fenster ganz vorne. Seit 1.0.2: Bildkonverter (Objekt und Hintergrund getrennt gerastert). Seit 1.0.1: Update-Prüfung auf Knopfdruck. Exakter Druck 40 × 40 mm am Gerät bestätigt. Installer: `tools/installer_bauen.ps1`.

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

Ein Thermodrucker kennt nur Schwarz und Weiß. Damit Fotos und Grafiken trotzdem erkennbar bleiben, wandelt PhoMiniPrint jedes Bild in Druckauflösung (8 Punkte/mm) so um:

1. **Objekt erkennen** – vom Bildrand aus wird der Hintergrund gesucht (folgt auch Verläufen wie Himmel); der Rest ist das Objekt. Findet sich kein klares Objekt, gilt das ganze Bild als Objekt.
2. **Graustufen getrennt gewichten** – das Objekt nutzt den vollen Bereich von Weiß bis Schwarz (Tonwert-Ausgleich nur über das Objekt), helle Flächen wie Haut behalten Zeichnung. Der Hintergrund bleibt **weiß**, wird eine ruhige **Fläche** in einem wählbaren Grau oder bleibt abgeschwächt als **Bild** sichtbar.
3. **Rastern** – Objekt mit Fehlerstreuung (Atkinson oder Floyd–Steinberg) oder als **Grafik** mit fester Schwelle für Logos; auf Wunsch mit Umrisslinie.

Die Regler stehen unter **BILDKONVERTER**, sobald ein Bild ausgewählt ist, und gelten je Bild. Die Bandansicht zeigt sofort das Druckergebnis. Text wird weiterhin scharf über **Stärke für Schwarz** gedruckt.

<img src="docs/bilder/bildkonverter.png" alt="Bandansicht mit gerastertem Demo-Porträt und Karte Bildkonverter mit Reglern für Hintergrund-Erkennung, Intensität, Kontrast, Tonwert-Ausgleich und Details" width="720">

## Installer bauen

Voraussetzungen: .NET 10 SDK und [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```bash
powershell -ExecutionPolicy Bypass -File tools/installer_bauen.ps1
```

Ergebnis: `artefakte/PhoMiniPrint-Setup-<Version>.exe`, mit eingebauter .NET-Laufzeit, und `artefakte/SHA256SUMS.txt`. **Beide Dateien gehören an jedes Release** (sonst verweigert die Update-Funktion die Installation), z. B. `gh release create v<Version> artefakte/PhoMiniPrint-Setup-<Version>.exe artefakte/SHA256SUMS.txt`. Die Versionsnummer steht nur in `Directory.Build.props`. Das Programm-Icon wird mit `tools/icon_erzeugen.ps1` aus `src/PhoMiniPrint.App/Ressourcen/ProgrammIcon.xaml` erzeugt.

## Updates

Unter **Hilfe → Nach Updates suchen …** (oder im Info-Fenster) fragt PhoMiniPrint auf Knopfdruck das neueste [GitHub-Release](https://github.com/wikischwemler-ops/PhoMiniPrint/releases) ab – nie im Hintergrund, ohne Konto und ohne persönliche Daten. Dafür dient die Weiterleitung von `releases/latest` auf das Release-Tag, nicht die GitHub-API (die erlaubt ohne Anmeldung nur 60 Anfragen pro Stunde). Ist eine neuere Version da, lädt **Herunterladen und installieren** die `SHA256SUMS.txt` des Releases und den darin genannten Installer nach `%TEMP%`, prüft die Prüfsumme und startet den Setup-Assistenten, durch den man selbst klickt; PhoMiniPrint beendet sich dabei. Fehlt die Prüfsumme oder stimmt sie nicht, wird nichts installiert.

<img src="docs/bilder/update-pruefung.png" alt="Update-Bereich im Info-Fenster: Version 1.0.0 ist verfügbar, Knopf Herunterladen und installieren" width="480">

## Hintergrund

[TiMini-Print](https://github.com/Dejniel/TiMini-Print) druckt bereits auf dem T02, kann aber nicht in exakter Größe drucken. Es dient als Referenz für das Bluetooth-Druckprotokoll (Apache-2.0).

## Mitarbeit

Branches nur zweistufig `xxx/yyy` (z. B. `feat/bandansicht`), Änderungen per Pull Request nach `main`. Hooks einmal je Klon aktivieren: `tools\git_hooks_einrichten.bat`.

---

<sub>Phomemo ist eine Marke des jeweiligen Inhabers. PhoMiniPrint ist ein unabhängiges Projekt.</sub>
