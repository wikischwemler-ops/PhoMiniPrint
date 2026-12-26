using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhoMiniPrint.Core;
using PhoMiniPrint.Printer;

namespace PhoMiniPrint.Mcp;

/// <summary>Zugang zum Drucker; in Tests durch eine Attrappe ersetzbar.</summary>
public interface IDrucker
{
    JsonObject Status(string? bevorzugteAdresse);

    Druckergebnis Drucken(Druckdaten daten, string? bevorzugteAdresse);
}

/// <summary>Die Werkzeuge für die KI.</summary>
public sealed class Werkzeuge(IDrucker drucker, Func<Einstellungen> einstellungen)
{
    public const string Anleitung =
        "Druckt Etiketten auf dem Bluetooth-Thermodrucker Phomemo T02 (Papier 50 mm hoch, bedruckbar 48 mm, 8 Punkte/mm, nur Schwarz und Weiß). "
        + "Erst mit etikett_vorschau ansehen, dann drucken. Gedruckt wird nur, wenn der Benutzer es möchte: Papier lässt sich nicht zurückholen. "
        + "Umbrüche im Text setzt du selbst mit \\n.";

    public IReadOnlyList<Werkzeug> Alle() =>
    [
        new("drucker_status", "Druckerstatus",
            "Sucht den gekoppelten T02 und fragt Akku und Papier ab. Druckt nichts.",
            Schema([]), NurLesen: true, _ => new Antwort(drucker.Status(einstellungen().LetzterDrucker))),
        new("etikett_vorschau", "Etikett ansehen",
            "Zeigt ein Etikett aus Text, Bild oder beidem genau so, wie es gedruckt würde. Druckt nichts.",
            Schema(EtikettArgumente()), NurLesen: true, a => Vorbereiten(a).Vorschau),
        new("etikett_drucken", "Etikett drucken",
            "Druckt ein Etikett mit denselben Argumenten wie etikett_vorschau. Nur auf Wunsch des Benutzers. "
            + "Bricht die Verbindung beim Drucken ab, nicht von selbst wiederholen, sondern nachfragen.",
            Schema([.. EtikettArgumente(), new("kopien", Zahl("integer", "Anzahl gleicher Etiketten. Standard 1.", 1, 10))]),
            NurLesen: false, Drucken),
    ];

    private static KeyValuePair<string, JsonNode?>[] EtikettArgumente() =>
    [
        new("text", Feld("string", "Text, Zeilen mit \\n getrennt. Umlaute, Symbole und Emojis sind möglich.")),
        new("bild", Feld("string", "Voller Pfad eines PNG- oder JPG-Bildes. Zusammen mit text steht das Bild links daneben.")),
        new("laenge_mm", Zahl("number", "Länge des Etiketts entlang des Bandes. Standard: so lang wie nötig.", 10, Etikettbau.MaxLaengeMm)),
        new("schriftgroesse_pt", Zahl("number", $"Standard: füllt das Etikett bei fester Länge, sonst {Etikettbau.StandardgroessePt:0} pt. Zu großer Text wird verkleinert.", 4, 200)),
        new("schriftart", Feld("string", "Name einer installierten Schrift. Standard: Segoe UI.")),
        new("fett", Feld("boolean", "Standard false.")),
        new("ausrichtung", Auswahl("Ausrichtung mehrerer Zeilen. Standard mittig.", "links", "mittig", "rechts")),
        new("hochformat", Feld("boolean", "true: quer zum Band lesen, wie ein Kassenbon (Zeilen höchstens 46 mm breit). Standard false: entlang des Bandes.")),
        new("bildvorlage", Auswahl("original: Fotos und Screenshots; freigestellt: Objekt ohne Hintergrund; logo: reines Schwarz-Weiß. Standard original.", "original", "freigestellt", "logo")),
        new("staerke_schwarz", Zahl("integer", "Ab wann Text schwarz wird, 0 bis 100. Standard: wie im Programm.", 0, 100)),
        new("druckdichte", Zahl("integer", "Wie kräftig gedruckt wird, 0 bis 100. Standard: wie im Programm.", 0, 100)),
    ];

    private (Druckdaten Daten, Antwort Vorschau) Vorbereiten(JsonObject a)
    {
        var e = einstellungen();
        var schrift = Text(a, "schriftart") ?? "Segoe UI";
        if (!Fonts.SystemFontFamilies.Any(f => string.Equals(f.Source, schrift, StringComparison.OrdinalIgnoreCase)))
        {
            throw new WerkzeugFehler($"Die Schrift „{schrift}“ ist nicht installiert.");
        }

        var wunsch = new Etikettwunsch
        {
            Text = Text(a, "text"),
            Bild = Text(a, "bild"),
            LaengeMm = a["laenge_mm"]?.GetValue<double>(),
            SchriftgroessePt = a["schriftgroesse_pt"]?.GetValue<double>(),
            Schriftart = schrift,
            Fett = a["fett"]?.GetValue<bool>() ?? false,
            Ausrichtung = Text(a, "ausrichtung") switch
            {
                "links" => Textausrichtung.Links,
                "rechts" => Textausrichtung.Rechts,
                _ => Textausrichtung.Mittig,
            },
            Hochformat = a["hochformat"]?.GetValue<bool>() ?? false,
            Bildvorlage = Text(a, "bildvorlage") switch
            {
                "freigestellt" => Bildeinstellungen.Freigestellt,
                "logo" => Bildeinstellungen.Grafik,
                _ => Bildeinstellungen.Original,
            },
        };

        Etikett etikett;
        try
        {
            etikett = Etikettbau.Bauen(wunsch, e.Raender);
        }
        catch (BildFehler ex)
        {
            throw new WerkzeugFehler($"{wunsch.Bild}: {ex.Message}");
        }

        var daten = Druckvorbereitung.Erstellen(etikett, new Druckeinstellungen(
            a["staerke_schwarz"]?.GetValue<int>() ?? e.StaerkeSchwarzProzent,
            a["druckdichte"]?.GetValue<int>() ?? e.DruckdichteProzent,
            e.Kalibrierung));

        var werte = new JsonObject { ["laenge_mm"] = Math.Round(etikett.Laenge, 1), ["bandhoehe_mm"] = Etikett.BandhoeheMm };
        if (etikett.Elemente.OfType<TextElement>().FirstOrDefault() is { } text)
        {
            werte["schriftgroesse_pt"] = text.GroessePt;
            if (Zeichenpruefung.NichtDruckbar(text.Text, text.Schriftart) is { Count: > 0 } fehlend)
            {
                werte["hinweis"] = $"Diese Zeichen kennt keine installierte Schrift: {string.Join(" ", fehlend)}";
            }
        }

        // Hochformat aufrecht zeigen, damit es sich lesen lässt.
        var gedreht = etikett.Elemente[0].Drehung == Drehung.Grad270;
        return (daten, new Antwort(werte, Png(Vorschau.Ansicht(daten.Bild), gedreht)));
    }

    private Antwort Drucken(JsonObject a)
    {
        var kopien = a["kopien"]?.GetValue<int>() ?? 1;
        a = (JsonObject)a.DeepClone();
        a.Remove("kopien");
        var (daten, vorschau) = Vorbereiten(a);
        for (var i = 1; i <= kopien; i++)
        {
            var ergebnis = drucker.Drucken(daten, einstellungen().LetzterDrucker);
            if (!ergebnis.Erfolgreich)
            {
                throw new WerkzeugFehler($"{ergebnis.Meldung} Fertig gedruckt: {i - 1} von {kopien}.");
            }
        }

        vorschau.Werte["gedruckt"] = kopien;
        return vorschau with { Png = null };
    }

    private static byte[] Png(BitmapSource bild, bool gedreht)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(gedreht ? new TransformedBitmap(bild, new RotateTransform(90)) : bild));
        using var ziel = new MemoryStream();
        encoder.Save(ziel);
        return ziel.ToArray();
    }

    private static string? Text(JsonObject a, string name) => a[name]?.GetValue<string>();

    private static JsonObject Schema(IEnumerable<KeyValuePair<string, JsonNode?>> felder) =>
        new() { ["type"] = "object", ["properties"] = new JsonObject(felder) };

    private static JsonObject Feld(string typ, string beschreibung) => new() { ["type"] = typ, ["description"] = beschreibung };

    private static JsonObject Zahl(string typ, string beschreibung, double min, double max)
    {
        var feld = Feld(typ, beschreibung);
        feld["minimum"] = min;
        feld["maximum"] = max;
        return feld;
    }

    private static JsonObject Auswahl(string beschreibung, params string[] werte)
    {
        var feld = Feld("string", beschreibung);
        feld["enum"] = new JsonArray([.. werte.Select(w => JsonValue.Create(w))]);
        return feld;
    }
}
