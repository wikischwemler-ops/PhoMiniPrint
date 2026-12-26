using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoMiniPrint.Mcp;

/// <summary>Fehler, dessen Meldung die KI bekommt, damit sie ihren Aufruf korrigieren kann.</summary>
public sealed class WerkzeugFehler(string meldung) : Exception(meldung);

/// <summary>Ergebnis eines Werkzeugs: Werte und optional ein PNG-Bild zum Ansehen.</summary>
public sealed record Antwort(JsonObject Werte, byte[]? Png = null);

/// <param name="Schema">JSON-Schema der Argumente.</param>
/// <param name="NurLesen">false, wenn das Werkzeug etwas bewirkt (z. B. druckt).</param>
public sealed record Werkzeug(string Name, string Titel, string Beschreibung, JsonObject Schema, bool NurLesen, Func<JsonObject, Antwort> Ausfuehren);

/// <summary>Model Context Protocol über Standardein- und -ausgabe: eine JSON-RPC-Nachricht je Zeile.</summary>
public sealed class McpServer(string version, string anleitung, IReadOnlyList<Werkzeug> werkzeuge)
{
    /// <summary>Neueste zuerst. Wer eine andere Fassung verlangt, bekommt die neueste.</summary>
    private static readonly string[] Protokollversionen = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>Umlaute bleiben lesbar; die Ausgabe landet nie in HTML.</summary>
    private static readonly JsonSerializerOptions Ausgabe = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Beantwortet Nachrichten, bis der Client die Eingabe schließt.</summary>
    public void Bedienen(TextReader eingabe, TextWriter ausgabe)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        ArgumentNullException.ThrowIfNull(ausgabe);
        while (eingabe.ReadLine() is { } zeile)
        {
            if (!string.IsNullOrWhiteSpace(zeile) && Beantworten(zeile) is { } antwort)
            {
                ausgabe.Write(antwort.ToJsonString(Ausgabe) + "\n");
                ausgabe.Flush();
            }
        }
    }

    /// <summary>Null bei Benachrichtigungen, denn die bekommen keine Antwort.</summary>
    public JsonObject? Beantworten(string zeile)
    {
        JsonObject? nachricht;
        try
        {
            nachricht = JsonNode.Parse(zeile) as JsonObject;
        }
        catch (JsonException)
        {
            return Fehler(null, -32700, "Kein gültiges JSON.");
        }

        if (nachricht is null || Text(nachricht, "method") is not { } methode)
        {
            return Fehler(nachricht?["id"], -32600, "Keine Methode angegeben.");
        }

        if (!nachricht.TryGetPropertyValue("id", out var id))
        {
            return null;
        }

        var parameter = nachricht["params"] as JsonObject ?? [];
        switch (methode)
        {
            case "initialize":
                var gewuenscht = Text(parameter, "protocolVersion");
                return Ergebnis(id, new JsonObject
                {
                    ["protocolVersion"] = Protokollversionen.Contains(gewuenscht) ? gewuenscht : Protokollversionen[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "phominiprint", ["title"] = "PhoMiniPrint", ["version"] = version },
                    ["instructions"] = anleitung,
                });
            case "ping":
                return Ergebnis(id, []);
            case "tools/list":
                return Ergebnis(id, new JsonObject { ["tools"] = new JsonArray([.. werkzeuge.Select(Beschreiben)]) });
            case "tools/call":
                var name = Text(parameter, "name");
                return werkzeuge.FirstOrDefault(w => w.Name == name) is { } werkzeug
                    ? Ergebnis(id, Aufrufen(werkzeug, parameter["arguments"]))
                    : Fehler(id, -32602, $"Unbekanntes Werkzeug: {name}");
            default:
                return Fehler(id, -32601, $"Unbekannte Methode: {methode}");
        }
    }

    private static JsonNode Beschreiben(Werkzeug w) => new JsonObject
    {
        ["name"] = w.Name,
        ["title"] = w.Titel,
        ["description"] = w.Beschreibung,
        ["inputSchema"] = w.Schema.DeepClone(),
        ["annotations"] = new JsonObject { ["readOnlyHint"] = w.NurLesen, ["destructiveHint"] = false, ["openWorldHint"] = false },
    };

    private static JsonObject Aufrufen(Werkzeug werkzeug, JsonNode? argumente)
    {
        try
        {
            var a = argumente switch
            {
                null => [],
                JsonObject o => o,
                _ => throw new WerkzeugFehler("Die Argumente müssen ein Objekt sein."),
            };
            Pruefen(werkzeug.Schema, a);
            var antwort = werkzeug.Ausfuehren(a);
            var inhalt = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = antwort.Werte.ToJsonString(Ausgabe) });
            if (antwort.Png is { } png)
            {
                inhalt.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(png), ["mimeType"] = "image/png" });
            }

            return new JsonObject { ["content"] = inhalt, ["structuredContent"] = antwort.Werte };
        }
        catch (Exception ex)
        {
            // Ein Fehler in einem Werkzeug darf den Server nicht beenden.
            var text = ex is WerkzeugFehler ? ex.Message : $"Interner Fehler: {ex.Message}";
            return new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
                ["isError"] = true,
            };
        }
    }

    /// <summary>
    /// Vergleicht die Argumente mit dem Schema. Falsche Namen oder Typen blieben sonst unbemerkt,
    /// und die KI verließe sich auf ein Etikett, das anders aussieht als verlangt.
    /// </summary>
    private static void Pruefen(JsonObject schema, JsonObject argumente)
    {
        var bekannt = (JsonObject)schema["properties"]!;
        foreach (var (name, wert) in argumente)
        {
            if (bekannt[name] is not JsonObject regel)
            {
                throw new WerkzeugFehler($"Unbekanntes Argument „{name}“. Bekannt: {string.Join(", ", bekannt.Select(b => b.Key))}");
            }

            var typ = Text(regel, "type");
            var art = wert?.GetValueKind() ?? JsonValueKind.Null;
            var passt = typ switch
            {
                "string" => art == JsonValueKind.String,
                "boolean" => art is JsonValueKind.True or JsonValueKind.False,
                "number" => art == JsonValueKind.Number,
                "integer" => art == JsonValueKind.Number && wert!.AsValue().TryGetValue<int>(out _),
                _ => true,
            };
            if (!passt)
            {
                throw new WerkzeugFehler($"Das Argument „{name}“ muss vom Typ {typ} sein.");
            }

            if (regel["enum"] is JsonArray erlaubt && !erlaubt.Any(e => JsonNode.DeepEquals(e, wert)))
            {
                throw new WerkzeugFehler($"Das Argument „{name}“ muss einer dieser Werte sein: {string.Join(", ", erlaubt)}");
            }

            if (art == JsonValueKind.Number)
            {
                var zahl = wert!.AsValue().GetValue<double>();
                var min = regel["minimum"]?.GetValue<double>() ?? double.MinValue;
                var max = regel["maximum"]?.GetValue<double>() ?? double.MaxValue;
                if (zahl < min || zahl > max)
                {
                    throw new WerkzeugFehler($"Das Argument „{name}“ muss zwischen {min} und {max} liegen.");
                }
            }
        }
    }

    private static string? Text(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static JsonObject Ergebnis(JsonNode? id, JsonObject ergebnis) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = ergebnis };

    private static JsonObject Fehler(JsonNode? id, int code, string meldung) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = meldung } };
}
