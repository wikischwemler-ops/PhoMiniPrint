using System.IO;
using System.Net.Http;
using System.Net;
using System.Text;
using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class AktualisierungTests
{
    private const string ReleaseJson = """
        {
          "tag_name": "v1.2.0",
          "assets": [
            { "name": "PhoMiniPrint-Setup-1.2.0.exe", "browser_download_url": "https://example.invalid/setup.exe" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.invalid/sums.txt" }
          ]
        }
        """;

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("V2.0", "2.0.0")]
    [InlineData("1.4.0-beta.1", "1.4.0")]
    [InlineData("1.0.0+abc", "1.0.0")]
    public void Versionen_werden_gelesen(string eingabe, string erwartet)
    {
        Assert.Equal(erwartet, Aktualisierung.Text(Aktualisierung.VersionLesen(eingabe)!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v1.x.0")]
    [InlineData("1.2.3.4")]
    public void Ungueltige_Versionen_ergeben_null(string eingabe)
    {
        Assert.Null(Aktualisierung.VersionLesen(eingabe));
    }

    [Theory]
    [InlineData("v1.10.0", "1.9.0", PruefErgebnisArt.NeuereVersion)]
    [InlineData("v1.0.1", "1.0.0", PruefErgebnisArt.NeuereVersion)]
    [InlineData("v1.0.0", "1.0.0", PruefErgebnisArt.Aktuell)]
    [InlineData("v0.9.0", "1.0.0", PruefErgebnisArt.Aktuell)]
    [InlineData("nightly", "1.0.0", PruefErgebnisArt.Fehler)]
    public void Versionen_werden_numerisch_verglichen(string tag, string eigen, PruefErgebnisArt erwartet)
    {
        var ergebnis = Aktualisierung.Bewerten(new ReleaseInfo(tag, []), eigen);
        Assert.Equal(erwartet, ergebnis.Art);
    }

    [Fact]
    public void Meldungen_nennen_die_Versionen()
    {
        Assert.Equal("PhoMiniPrint ist aktuell (1.0.0).", Aktualisierung.Bewerten(new ReleaseInfo("v1.0.0", []), "1.0.0").Meldung);
        var neu = Aktualisierung.Bewerten(new ReleaseInfo("v1.2.0", []), "1.0.0");
        Assert.Equal("1.2.0", neu.NeueVersion);
        Assert.StartsWith("Version 1.2.0 ist verfügbar", neu.Meldung);
    }

    [Fact]
    public void Release_Antwort_wird_gelesen_und_Dateien_gefunden()
    {
        var release = Aktualisierung.ReleaseLesen(ReleaseJson);

        Assert.Equal("v1.2.0", release.Tag);
        Assert.Equal("PhoMiniPrint-Setup-1.2.0.exe", Aktualisierung.InstallerFinden(release)?.Name);
        Assert.Equal("SHA256SUMS.txt", Aktualisierung.PruefsummenFinden(release)?.Name);
    }

    [Fact]
    public void Release_ohne_Pruefsummen_hat_keine_Pruefsummendatei()
    {
        var release = new ReleaseInfo("v1.0.0", [new ReleaseDatei("PhoMiniPrint-Setup-1.0.0.exe", "u")]);
        Assert.Null(Aktualisierung.PruefsummenFinden(release));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("kein json")]
    public void Kaputte_Antwort_ergibt_verstaendlichen_Fehler(string json)
    {
        Assert.Throws<AktualisierungsFehler>(() => Aktualisierung.ReleaseLesen(json));
    }

    [Fact]
    public void Pruefsummen_werden_aus_beiden_sha256sum_Formaten_gelesen()
    {
        var a = new string('a', 64);
        var b = new string('B', 64);
        var inhalt = $"{a}  andere.exe\r\n{b} *PhoMiniPrint-Setup-1.2.0.exe\r\nunsinn\n";

        Assert.Equal(new string('b', 64), Aktualisierung.PruefsummeLesen(inhalt, "PhoMiniPrint-Setup-1.2.0.exe"));
        Assert.Equal(a, Aktualisierung.PruefsummeLesen(inhalt, "andere.exe"));
        Assert.Null(Aktualisierung.PruefsummeLesen(inhalt, "fehlt.exe"));
    }

    [Fact]
    public void Sha256_entspricht_bekanntem_Wert()
    {
        using var s = new MemoryStream(Encoding.ASCII.GetBytes("abc"));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Aktualisierung.Sha256(s));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, PruefErgebnisArt.KeinRelease)]
    [InlineData(HttpStatusCode.Forbidden, PruefErgebnisArt.Fehler)]
    [InlineData(HttpStatusCode.InternalServerError, PruefErgebnisArt.Fehler)]
    public async Task Pruefung_behandelt_Serverantworten(HttpStatusCode code, PruefErgebnisArt erwartet)
    {
        var pruefer = new Updatepruefer(new HttpClient(new Antworten(_ => new HttpResponseMessage(code))));
        Assert.Equal(erwartet, (await pruefer.PruefenAsync("1.0.0")).Art);
    }

    [Fact]
    public async Task Pruefung_ohne_Netz_wirft_nicht()
    {
        var pruefer = new Updatepruefer(new HttpClient(new Antworten(_ => throw new HttpRequestException("offline"))));
        var ergebnis = await pruefer.PruefenAsync("1.0.0");
        Assert.Equal(PruefErgebnisArt.Fehler, ergebnis.Art);
    }

    [Fact]
    public async Task Pruefung_fragt_releases_latest_ab()
    {
        Uri? gefragt = null;
        var pruefer = new Updatepruefer(new HttpClient(new Antworten(r =>
        {
            gefragt = r.RequestUri;
            return Text(ReleaseJson);
        })));

        var ergebnis = await pruefer.PruefenAsync("1.0.0");

        Assert.Equal("https://api.github.com/repos/wikischwemler-ops/PhoMiniPrint/releases/latest", gefragt?.ToString());
        Assert.Equal(PruefErgebnisArt.NeuereVersion, ergebnis.Art);
    }

    [Fact]
    public async Task Download_mit_passender_Pruefsumme_liefert_Installer()
    {
        var inhalt = Encoding.ASCII.GetBytes("installer");
        var hash = Aktualisierung.Sha256(new MemoryStream(inhalt));
        using var ordner = new TempOrdner();
        var pruefer = new Updatepruefer(new HttpClient(Server(inhalt, $"{hash}  PhoMiniPrint-Setup-1.2.0.exe\n")));

        var pfad = await pruefer.HerunterladenAsync(Aktualisierung.ReleaseLesen(ReleaseJson), zielordner: ordner.Pfad);

        Assert.Equal(inhalt, File.ReadAllBytes(pfad));
    }

    [Fact]
    public async Task Download_mit_falscher_Pruefsumme_wird_geloescht()
    {
        using var ordner = new TempOrdner();
        var pruefer = new Updatepruefer(new HttpClient(Server("manipuliert"u8.ToArray(), $"{new string('0', 64)}  PhoMiniPrint-Setup-1.2.0.exe\n")));

        var fehler = await Assert.ThrowsAsync<AktualisierungsFehler>(() =>
            pruefer.HerunterladenAsync(Aktualisierung.ReleaseLesen(ReleaseJson), zielordner: ordner.Pfad));

        Assert.Contains("Prüfsumme", fehler.Message);
        Assert.Empty(Directory.GetFiles(ordner.Pfad));
    }

    [Fact]
    public async Task Download_ohne_Pruefsummendatei_wird_abgelehnt()
    {
        var release = new ReleaseInfo("v1.2.0", [new ReleaseDatei("PhoMiniPrint-Setup-1.2.0.exe", "https://example.invalid/setup.exe")]);
        var pruefer = new Updatepruefer(new HttpClient(new Antworten(_ => throw new InvalidOperationException("darf nicht laden"))));

        var fehler = await Assert.ThrowsAsync<AktualisierungsFehler>(() => pruefer.HerunterladenAsync(release));
        Assert.Contains("SHA256SUMS.txt", fehler.Message);
    }

    private static Antworten Server(byte[] installer, string summen) => new(r =>
        r.RequestUri!.AbsolutePath.EndsWith("sums.txt", StringComparison.Ordinal)
            ? Text(summen)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(installer) });

    private static HttpResponseMessage Text(string text) =>
        new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8) };

    private sealed class Antworten(Func<HttpRequestMessage, HttpResponseMessage> antwort) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(antwort(request));
    }

    private sealed class TempOrdner : IDisposable
    {
        public string Pfad { get; } = Directory.CreateTempSubdirectory("PhoMiniPrint-Test-").FullName;
        public void Dispose() => Directory.Delete(Pfad, recursive: true);
    }
}
