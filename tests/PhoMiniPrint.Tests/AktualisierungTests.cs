using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class AktualisierungTests
{
    private const string Releases = "https://github.com/wikischwemler-ops/PhoMiniPrint/releases";
    private const string InstallerName = "PhoMiniPrint-Setup-1.2.0.exe";

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("V2.0", "2.0.0")]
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
    [InlineData("v2.0.0-beta.1", "1.0.0", PruefErgebnisArt.Aktuell)]
    [InlineData("nightly", "1.0.0", PruefErgebnisArt.Fehler)]
    public void Versionen_werden_numerisch_verglichen_Vorabversionen_nie_angeboten(string tag, string eigen, PruefErgebnisArt erwartet)
    {
        Assert.Equal(erwartet, Aktualisierung.Bewerten(tag, eigen).Art);
    }

    [Fact]
    public void Meldungen_nennen_die_Versionen()
    {
        Assert.Equal("PhoMiniPrint ist aktuell (1.0.0).", Aktualisierung.Bewerten("v1.0.0", "1.0.0").Meldung);
        var neu = Aktualisierung.Bewerten("v1.2.0", "1.0.0");
        Assert.Equal("1.2.0", neu.NeueVersion);
        Assert.Equal("v1.2.0", neu.Tag);
        Assert.StartsWith("Version 1.2.0 ist verfügbar", neu.Meldung);
    }

    [Theory]
    [InlineData(Releases + "/tag/v1.2.0", "v1.2.0")]
    [InlineData(Releases + "/tag/v1.2.0/", "v1.2.0")]
    [InlineData("/wikischwemler-ops/PhoMiniPrint/releases/tag/v1.0.0", "v1.0.0")]
    [InlineData(Releases, null)]
    [InlineData(Releases + "/tag/", null)]
    public void Tag_wird_aus_der_Weiterleitung_gelesen(string adresse, string? erwartet)
    {
        Assert.Equal(erwartet, Aktualisierung.TagAusAdresse(new Uri(adresse, UriKind.RelativeOrAbsolute)));
    }

    [Fact]
    public void Installer_wird_aus_Pruefsummen_gelesen_beide_sha256sum_Formate()
    {
        var a = new string('a', 64);
        var b = new string('B', 64);
        var inhalt = $"{a}  liesmich.txt\r\n{b} *{InstallerName}\r\nunsinn\n";

        Assert.Equal(new InstallerEintrag(InstallerName, new string('b', 64)), Aktualisierung.InstallerAusPruefsummen(inhalt));
    }

    [Theory]
    [InlineData("../PhoMiniPrint-Setup.exe")]
    [InlineData("sub/PhoMiniPrint-Setup.exe")]
    [InlineData("sub\\PhoMiniPrint-Setup.exe")]
    [InlineData("PhoMiniPrint-Setup.zip")]
    [InlineData("PhoMiniPrint.exe")]
    public void Unpassende_oder_gefaehrliche_Namen_werden_nicht_genommen(string name)
    {
        Assert.Null(Aktualisierung.InstallerAusPruefsummen($"{new string('c', 64)}  {name}\n"));
    }

    [Fact]
    public void Sha256_entspricht_bekanntem_Wert()
    {
        using var s = new MemoryStream(Encoding.ASCII.GetBytes("abc"));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Aktualisierung.Sha256(s));
    }

    [Fact]
    public async Task Pruefung_liest_Tag_aus_Location_ohne_API()
    {
        Uri? gefragt = null;
        using var pruefer = new Updatepruefer(new HttpClient(new Antworten(r =>
        {
            gefragt = r.RequestUri;
            return Weiterleitung(Releases + "/tag/v1.2.0");
        })));

        var ergebnis = await pruefer.PruefenAsync("1.0.0");

        Assert.Equal(Releases + "/latest", gefragt?.ToString());
        Assert.Equal(PruefErgebnisArt.NeuereVersion, ergebnis.Art);
        Assert.Equal("v1.2.0", ergebnis.Tag);
    }

    [Fact]
    public async Task Weiterleitung_ohne_Tag_bedeutet_kein_Release()
    {
        using var pruefer = new Updatepruefer(new HttpClient(new Antworten(_ => Weiterleitung(Releases))));
        Assert.Equal(PruefErgebnisArt.KeinRelease, (await pruefer.PruefenAsync("1.0.0")).Art);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, PruefErgebnisArt.KeinRelease)]
    [InlineData(HttpStatusCode.TooManyRequests, PruefErgebnisArt.Fehler)]
    [InlineData(HttpStatusCode.InternalServerError, PruefErgebnisArt.Fehler)]
    public async Task Pruefung_behandelt_Serverantworten(HttpStatusCode code, PruefErgebnisArt erwartet)
    {
        using var pruefer = new Updatepruefer(new HttpClient(new Antworten(_ => new HttpResponseMessage(code))));
        Assert.Equal(erwartet, (await pruefer.PruefenAsync("1.0.0")).Art);
    }

    [Fact]
    public async Task Pruefung_ohne_Netz_wirft_nicht()
    {
        using var pruefer = new Updatepruefer(new HttpClient(new Antworten(_ => throw new HttpRequestException("offline"))));
        Assert.Equal(PruefErgebnisArt.Fehler, (await pruefer.PruefenAsync("1.0.0")).Art);
    }

    [Fact]
    public async Task Download_mit_passender_Pruefsumme_liefert_Installer()
    {
        var inhalt = Encoding.ASCII.GetBytes("installer");
        var hash = Aktualisierung.Sha256(new MemoryStream(inhalt));
        var gefragt = new List<string>();
        using var ordner = new TempOrdner();
        using var pruefer = new Updatepruefer(new HttpClient(Server(inhalt, $"{hash}  {InstallerName}\n", gefragt)));

        var pfad = await pruefer.HerunterladenAsync("v1.2.0", zielordner: ordner.Pfad);

        Assert.Equal(inhalt, File.ReadAllBytes(pfad));
        Assert.Equal([Releases + "/download/v1.2.0/SHA256SUMS.txt", Releases + "/download/v1.2.0/" + InstallerName], gefragt);
    }

    [Fact]
    public async Task Download_mit_falscher_Pruefsumme_wird_geloescht()
    {
        using var ordner = new TempOrdner();
        using var pruefer = new Updatepruefer(new HttpClient(Server("manipuliert"u8.ToArray(), $"{new string('0', 64)}  {InstallerName}\n")));

        var fehler = await Assert.ThrowsAsync<AktualisierungsFehler>(() => pruefer.HerunterladenAsync("v1.2.0", zielordner: ordner.Pfad));

        Assert.Contains("Prüfsumme", fehler.Message);
        Assert.Empty(Directory.GetFiles(ordner.Pfad));
    }

    [Fact]
    public async Task Download_ohne_Pruefsummendatei_wird_abgelehnt()
    {
        var gefragt = new List<string>();
        using var pruefer = new Updatepruefer(new HttpClient(new Antworten(r =>
        {
            gefragt.Add(r.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        })));

        var fehler = await Assert.ThrowsAsync<AktualisierungsFehler>(() => pruefer.HerunterladenAsync("v1.2.0"));

        Assert.Contains("SHA256SUMS.txt", fehler.Message);
        Assert.Single(gefragt); // Installer wird gar nicht erst geladen
    }

    private static Antworten Server(byte[] installer, string summen, List<string>? gefragt = null) => new(r =>
    {
        gefragt?.Add(r.RequestUri!.ToString());
        return r.RequestUri!.AbsolutePath.EndsWith("/SHA256SUMS.txt", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(summen, Encoding.UTF8) }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(installer) };
    });

    private static HttpResponseMessage Weiterleitung(string ziel)
    {
        var antwort = new HttpResponseMessage(HttpStatusCode.Found);
        antwort.Headers.Location = new Uri(ziel);
        return antwort;
    }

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
