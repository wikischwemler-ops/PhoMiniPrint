using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhoMiniPrint.Core;
using PhoMiniPrint.Mcp;

namespace PhoMiniPrint.Tests;

/// <summary>MCP-Server: Protokoll, Aufbau der Etiketten und Drucken mit einer Drucker-Attrappe.</summary>
public sealed class McpTests : IDisposable
{
    private sealed class Attrappe : IDrucker
    {
        public List<Druckdaten> Gedruckt { get; } = [];

        /// <summary>So viele Drucke gelingen, danach fehlt Papier.</summary>
        public int Papier { get; init; } = 100;

        public JsonObject Status(string? bevorzugteAdresse) => new() { ["bereit"] = true };

        public Druckergebnis Drucken(Druckdaten daten, string? bevorzugteAdresse)
        {
            if (Gedruckt.Count >= Papier)
            {
                return new Druckergebnis(false, "Kein Papier oder Deckel offen.");
            }

            Gedruckt.Add(daten);
            return new Druckergebnis(true, "Gedruckt.");
        }
    }

    private readonly string _bild = Path.Combine(Path.GetTempPath(), $"phomini-mcp-{Guid.NewGuid():N}.png");

    public void Dispose() => File.Delete(_bild);

    private static McpServer Server(IDrucker? drucker = null) =>
        new("1.0.0", "", new Werkzeuge(drucker ?? new Attrappe(), () => Einstellungen.Standard).Alle());

    private static JsonObject Fragen(McpServer server, string methode, JsonObject parameter) =>
        server.Beantworten(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 7, ["method"] = methode, ["params"] = parameter }.ToJsonString())!;

    private static JsonObject Aufrufen(McpServer server, string werkzeug, string argumente) =>
        (JsonObject)Fragen(server, "tools/call", new JsonObject { ["name"] = werkzeug, ["arguments"] = JsonNode.Parse(argumente) })["result"]!;

    private static BitmapFrame Bild(JsonObject ergebnis) =>
        BitmapFrame.Create(new MemoryStream(Convert.FromBase64String((string)ergebnis["content"]![1]!["data"]!)));

    private void BildSchreiben(int breite, int hoehe)
    {
        var pixel = new byte[breite * hoehe];
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(breite, hoehe, 96, 96, PixelFormats.Gray8, null, pixel, breite)));
        using var datei = File.Create(_bild);
        encoder.Save(datei);
    }

    [Fact]
    public void Protokoll()
    {
        var server = Server();
        Assert.Equal("2025-06-18", (string?)Fragen(server, "initialize", new() { ["protocolVersion"] = "2025-06-18" })["result"]!["protocolVersion"]);
        Assert.Equal("2025-11-25", (string?)Fragen(server, "initialize", new() { ["protocolVersion"] = "1999" })["result"]!["protocolVersion"]);
        Assert.Equal(7, (int)Fragen(server, "ping", [])["id"]!);
        var liste = Fragen(server, "tools/list", [])["result"]!["tools"]!.AsArray();
        Assert.Equal(["etikett_drucken"], liste.Where(w => !(bool)w!["annotations"]!["readOnlyHint"]!).Select(w => (string)w!["name"]!));
        Assert.Null(server.Beantworten("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        Assert.Equal(-32700, (int)server.Beantworten("{kaputt")!["error"]!["code"]!);
        Assert.Equal(-32600, (int)server.Beantworten("[]")!["error"]!["code"]!);
        Assert.Equal(-32601, (int)Fragen(server, "unsinn", [])["error"]!["code"]!);
        Assert.Equal(-32602, (int)Fragen(server, "tools/call", new() { ["name"] = "x" })["error"]!["code"]!);
    }

    [Fact]
    public void Bedienen_SchreibtEineZeileJeAntwort_MitUmlauten()
    {
        var ausgabe = new StringWriter();
        Server().Bedienen(new StringReader("{\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"etikett_vorschau\",\"arguments\":{}}}\n\n{\"id\":2,\"method\":\"ping\"}\n"), ausgabe);
        var zeilen = ausgabe.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, zeilen.Length);
        Assert.Contains("Bitte text oder bild angeben.", zeilen[0]);
    }

    [Fact]
    public void Text_OhneLaenge_WirdSoLangWieNoetig()
    {
        var kurz = Aufrufen(Server(), "etikett_vorschau", """{"text":"Ab"}""");
        var lang = Aufrufen(Server(), "etikett_vorschau", """{"text":"Schrauben M4 × 20"}""");
        Assert.Null(lang["isError"]);
        var (k, l) = ((double)kurz["structuredContent"]!["laenge_mm"]!, (double)lang["structuredContent"]!["laenge_mm"]!);
        Assert.InRange(k, 10, 40);
        Assert.True(l > 2 * k, $"{l} mm, {k} mm");
        Assert.Equal(Etikettbau.StandardgroessePt, (double)lang["structuredContent"]!["schriftgroesse_pt"]!);
        var bild = Bild(lang);
        Assert.Equal((Layout.MmZuPunkten(l), 384), ((int)Math.Round(bild.PixelWidth / 1.0), bild.PixelHeight));
    }

    [Fact]
    public void Text_MitLaenge_FuelltDasEtikett()
    {
        var e = Etikettbau.Bauen(new Etikettwunsch { Text = "Küche", LaengeMm = 60 }, Raender.Standard);
        var text = Assert.IsType<TextElement>(Assert.Single(e.Elemente));
        Assert.Equal(60, e.Laenge);
        Assert.InRange(text.Breite, 55, 56);
        Assert.True(text.GroessePt > Etikettbau.StandardgroessePt);
    }

    [Fact]
    public void ZuGrosserText_WirdVerkleinert()
    {
        var e = Etikettbau.Bauen(new Etikettwunsch { Text = "Ein langer Text", LaengeMm = 30, SchriftgroessePt = 100 }, Raender.Standard);
        Assert.Empty(Layout.Pruefen(e));
        Assert.True(((TextElement)e.Elemente[0]).GroessePt < 100);
    }

    [Fact]
    public void Hochformat_LiegtQuerZumBand()
    {
        var quer = Etikettbau.Bauen(new Etikettwunsch { Text = "Milch\nBrot\nEier", Hochformat = true, SchriftgroessePt = 20 }, Raender.Standard);
        Assert.Equal(Drehung.Grad270, quer.Elemente[0].Drehung);
        var vorschau = Bild(Aufrufen(Server(), "etikett_vorschau", """{"text":"Milch\nBrot\nEier","hochformat":true,"schriftgroesse_pt":20}"""));
        Assert.Equal(384, vorschau.PixelWidth);
    }

    [Fact]
    public void Bild_NutztVolleBandbreite_UndTextStehtDaneben()
    {
        BildSchreiben(200, 100);
        var allein = Etikettbau.Bauen(new Etikettwunsch { Bild = _bild }, Raender.Standard);
        Assert.Equal(Etikett.DruckhoeheMm, allein.Elemente[0].Hoehe);
        Assert.Equal(100, allein.Laenge);

        foreach (var laenge in new double?[] { null, 80 })
        {
            var beides = Etikettbau.Bauen(new Etikettwunsch { Bild = _bild, Text = "Bohrer", LaengeMm = laenge }, Raender.Standard);
            Assert.Equal(2, beides.Elemente.Count);
            Assert.True(beides.Elemente[1].X >= beides.Elemente[0].Rechts);
            Assert.Equal(laenge ?? beides.Laenge, beides.Laenge);
        }
    }

    [Fact]
    public void Drucken_MitKopien_UndAbbruchOhnePapier()
    {
        var drucker = new Attrappe { Papier = 3 };
        var gut = Aufrufen(Server(drucker), "etikett_drucken", """{"text":"Test","kopien":2}""");
        Assert.Equal(2, (int)gut["structuredContent"]!["gedruckt"]!);
        Assert.Equal(2, drucker.Gedruckt.Count);
        var schlecht = Aufrufen(Server(drucker), "etikett_drucken", """{"text":"Test","kopien":3}""");
        Assert.True((bool)schlecht["isError"]!);
        Assert.Contains("1 von 3", (string)schlecht["content"]![0]!["text"]!);
    }

    [Fact]
    public void Vorschau_DrucktNichts()
    {
        var drucker = new Attrappe();
        Aufrufen(Server(drucker), "etikett_vorschau", """{"text":"Test"}""");
        Assert.Empty(drucker.Gedruckt);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"text":"  "}""")]
    [InlineData("""{"text":5}""")]
    [InlineData("""{"text":"a","farbe":"rot"}""")]
    [InlineData("""{"text":"a","laenge_mm":5}""")]
    [InlineData("""{"text":"a","laenge_mm":9999}""")]
    [InlineData("""{"text":"a","kopien":11}""")]
    [InlineData("""{"text":"a","kopien":1.5}""")]
    [InlineData("""{"text":"a","ausrichtung":"oben"}""")]
    [InlineData("""{"text":"a","schriftart":"Gibt es nicht 4711"}""")]
    [InlineData("""{"bild":"C:\\gibt\\es\\nicht.png"}""")]
    [InlineData("""{"bild":"C:\\Windows\\win.ini"}""")]
    [InlineData("""{"text":null}""")]
    [InlineData("[]")]
    public void FalscheArgumente_DruckenNichts(string argumente)
    {
        var drucker = new Attrappe();
        Assert.True((bool)Aufrufen(Server(drucker), "etikett_drucken", argumente)["isError"]!);
        Assert.Empty(drucker.Gedruckt);
    }
}
