Erster MCP-Server für PhoMiniPrint: KI-Assistenten entwerfen Etiketten, zeigen die Vorschau und drucken auf dem T02. `phominiprint-mcp.exe` laden, in einen Ordner legen und einmal eintragen.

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

Vorschau und Ablauf sind getestet, der Ausdruck auf einem echten T02 noch nicht.
