Full manual. Short version: [README.md](../README.md)

<p align="center">
  <img src="bilder/drucker.svg" alt="PhoMiniPrint – mini thermal printer with a paper strip, 40 mm dimension and Bluetooth connection to the PC" width="720">
</p>

<h1 align="center">
  <img src="bilder/icon.svg" alt="" width="40" align="center"> PhoMiniPrint
</h1>

<p align="center">
  Windows program with a German interface for printing in <b>exact size</b> on the <b>Phomemo T02</b> mini thermal printer over Bluetooth.
</p>

---

## Goal

- Print pictures **to the millimetre** (±1 mm), the aspect ratio is kept
- **Tape view**: the picture is fitted into the tape and adjusted with the mouse
- Rotate by 0°, 90°, 180° and 270°
- Left, right, top and bottom margins can be set separately
- **Calibration** with a test page, the values are saved
- Print **text with symbols**
- **Picture converter**: prints photos and screenshots completely dithered, on request cut out without the background
- **Connects by itself** at the start and as soon as the printer is switched on; the **connection time** since program start is always in the status bar
- Connection over **Bluetooth**, interface entirely in **German**
- **Every screen size**: the window opens fully visible on every screen (13 to 27 inches), the content grows and shrinks in proportion; after a change of screen the window comes back by itself
- **Light or dark**: menu **Design** (`F12`: next one) with light (default), dark or like Windows and seventeen colour themes (Graphite, Instrument, Steel blue, Windows 11, Monochrome, Petrol, Arctic, One Dark Pro, Harbor, Islands, Flow, Mint, Blue, Gold, Coral, Plum, Nova; in Flow windows fade in softly); the choice is saved
- Windows 11, delivered as an **installer**, C# with .NET (WPF)

## Status

✅ **Version 1.0.9** – all milestones M0–M8 done, acceptance see [docs/ABNAHME.md](ABNAHME.md). New in 1.0.9: the window fits every screen from 13 to 27 inches. New in 1.0.8: MCP server for AI programs. New in 1.0.7: tooltips on all sliders and buttons. New in 1.0.6: the connection is checked before every print and renewed if needed. Since 1.0.5: new pictures use the full tape width, connection time since program start. Since 1.0.4: pictures are printed completely by default (presets Original, Freigestellt, Logo), connection time in the status bar. Since 1.0.3: the setup window appears in front during an update. Since 1.0.2: picture converter (object and background dithered separately). Since 1.0.1: update check at the press of a button. Exact print of 40 × 40 mm confirmed on the device. Installer: `tools/installer_bauen.ps1`.

```bash
dotnet build PhoMiniPrint.slnx
dotnet test PhoMiniPrint.slnx
```

| Document (German) | Content |
|---|---|
| [Requirements](REQUIREMENTS.md) | approved requirements |
| [Functional design](FUNCTIONAL_DESIGN.md) | all functions in detail |
| [Process flows](PROCESS_FLOWS.md) | processes as diagrams |
| [Architecture](ARCHITECTURE.md) | components, measurement system, T02 protocol |
| [Implementation plan](IMPLEMENTATION_PLAN.md) | milestones M0–M8 |
| [Analysis](ANALYSIS_SUMMARY.md) · [Open questions](OPEN_QUESTIONS.md) · [Input](REQUIREMENTS_INPUT.md) · [Draft](REQUIREMENTS_DRAFT.md) | background |

## Picture converter

A thermal printer knows only black and white. PhoMiniPrint therefore converts every picture to the print resolution (8 dots/mm). New pictures use the **full tape width** (48 mm): the length adapts, portrait pictures are rotated and shown upright in the view. For labels with a fixed length, switch **Neue Bilder** (new pictures) to **In Etikett** (into label).

There are three presets:

- **Original** (default) – the whole picture is dithered evenly, nothing is cut away; white stays paper white, small print stays sharp. For photos, screenshots and pictures with text.
- **Freigestellt** (cut out) – the background is found from the edge of the picture and left out (or printed as a calm **area** or a faded **picture**); the tones are spread over the object only, with an outline on request. For portraits and single objects.
- **Logo** – pure black and white with a fixed threshold. For logos and line drawings.

Every preset can be adjusted further with the sliders (intensity, contrast, tone balance, details, dithering by Atkinson or Floyd–Steinberg).

The sliders are under **BILDKONVERTER** as soon as a picture is selected, and apply per picture. The tape view shows the print result immediately. Text is still printed sharply through **Stärke für Schwarz** (strength for black).

<img src="bilder/bildkonverter.png" alt="Vertical tape view with a dithered demo portrait at full tape width and the picture converter card with its three presets" width="720">

## AI connection (MCP)

With `phominiprint-mcp.exe`, AI assistants can design and print labels through the [Model Context Protocol](https://modelcontextprotocol.io). It is a single file and does not need the installed program; it takes margins, calibration and print density from the program's settings.

Download the file from the [releases](https://github.com/wikischwemler-ops/PhoMiniPrint/releases/latest), put it into a folder of your choice and register it once.

The server runs with every AI program that supports MCP over stdio. Most of them take this entry in their MCP configuration:

```json
{"mcpServers": {"phominiprint": {"command": "C:\\Tools\\phominiprint-mcp.exe"}}}
```

| Program | Where to enter it |
|---|---|
| Claude Desktop | Settings, Developer, Edit config |
| Gemini CLI | `%USERPROFILE%\.gemini\settings.json` |
| GitHub Copilot | `%USERPROFILE%\.copilot\mcp-config.json`, with `"type": "stdio", "tools": ["*"]` added to the entry |
| ChatGPT, Codex | `codex mcp add phominiprint -- "C:\Tools\phominiprint-mcp.exe"` |
| Claude Code | `claude mcp add --scope user phominiprint -- "C:\Tools\phominiprint-mcp.exe"` |

Other programs: add an MCP server of type "stdio" with the same command there.

| Tool | Task |
|---|---|
| `drucker_status` | Finds the paired T02, asks for battery and paper |
| `etikett_vorschau` | Shows a label made of text, a picture or both exactly as it would be printed |
| `etikett_drucken` | Prints the same label, up to 10 copies |

Only one program at a time can use the printer: please close PhoMiniPrint before printing through the AI. Texts and preview pictures go to the provider of the AI.

## Building the installer

You need the .NET 10 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```bash
powershell -ExecutionPolicy Bypass -File tools/installer_bauen.ps1
```

Result: `artefakte/PhoMiniPrint-Setup-<version>.exe` with the .NET runtime included, `artefakte/phominiprint-mcp.exe` and `artefakte/SHA256SUMS.txt`. **All three files belong to every release** (otherwise the update function refuses the installation), e.g. `gh release create v<version> artefakte/PhoMiniPrint-Setup-<version>.exe artefakte/SHA256SUMS.txt`. The version number is only in `Directory.Build.props`. The program icon is created with `tools/icon_erzeugen.ps1` from `src/PhoMiniPrint.App/Ressourcen/ProgrammIcon.xaml`.

## Updates

Under **Hilfe → Nach Updates suchen …** (help, check for updates) or in the info window, PhoMiniPrint asks for the newest [GitHub release](https://github.com/wikischwemler-ops/PhoMiniPrint/releases) at the press of a button – never in the background, without an account and without personal data. It uses the redirect from `releases/latest` to the release tag, not the GitHub API (which allows only 60 requests per hour without sign-in). If there is a newer version, **Herunterladen und installieren** (download and install) loads the `SHA256SUMS.txt` of the release and the installer named in it to `%TEMP%`, verifies the checksum and starts the setup wizard, which you click through yourself; PhoMiniPrint closes for this. If the checksum is missing or wrong, nothing is installed.


## Background

[TiMini-Print](https://github.com/Dejniel/TiMini-Print) already prints on the T02 but cannot print in exact size. It serves as a reference for the Bluetooth print protocol (Apache-2.0).

## Contributing

Branches have exactly two levels `xxx/yyy` (e.g. `feat/bandansicht`), changes go to `main` by pull request. Switch on the hooks once per clone: `tools\git_hooks_einrichten.bat`.

---

<sub>Phomemo is a trademark of its respective owner. PhoMiniPrint is an independent project.</sub>
