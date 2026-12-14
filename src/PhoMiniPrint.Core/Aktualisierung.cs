using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace PhoMiniPrint.Core;

/// <summary>Art des Ergebnisses der Update-Prüfung.</summary>
public enum PruefErgebnisArt
{
    /// <summary>Die eigene Version ist gleich oder neuer als das neueste Release.</summary>
    Aktuell,
    /// <summary>Es gibt eine neuere Version.</summary>
    NeuereVersion,
    /// <summary>Im Repository ist noch kein Release veröffentlicht.</summary>
    KeinRelease,
    /// <summary>Die Prüfung ist fehlgeschlagen (Netz, Server, unlesbare Antwort).</summary>
    Fehler,
}

/// <summary>Ergebnis der Update-Prüfung mit fertigem Meldungstext; <paramref name="Tag"/> ist das Release-Tag (z. B. "v1.2.0").</summary>
public sealed record PruefErgebnis(PruefErgebnisArt Art, string Meldung, string? NeueVersion = null, string? Tag = null);

/// <summary>Installer laut SHA256SUMS.txt: Dateiname und erwartete SHA-256-Summe (Hex klein).</summary>
public sealed record InstallerEintrag(string Name, string Sha256);

/// <summary>Fehler beim Herunterladen oder Prüfen eines Updates, mit verständlicher Meldung.</summary>
public sealed class AktualisierungsFehler(string meldung, Exception? ursache = null) : Exception(meldung, ursache);

/// <summary>
/// Reine Logik der Update-Prüfung: Tag aus der Weiterleitung lesen, Versionen vergleichen,
/// Installer und Prüfsumme aus SHA256SUMS.txt lesen. Ohne Netz und ohne Oberfläche, damit sie testbar ist.
/// </summary>
public static class Aktualisierung
{
    /// <summary>Name der Prüfsummendatei in jedem Release.</summary>
    public const string PruefsummenDatei = "SHA256SUMS.txt";

    /// <summary>
    /// Liest eine Versionsangabe wie "v1.2.3" oder "1.2" als <see cref="Version"/> (Major.Minor.Build).
    /// Build-Metadaten ("+abc") werden ignoriert. Gibt null zurück, wenn die Angabe keine Version ist.
    /// </summary>
    public static Version? VersionLesen(string? angabe)
    {
        if (string.IsNullOrWhiteSpace(angabe)) return null;
        var s = angabe.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var ende = s.IndexOfAny(['-', '+', ' ']);
        if (ende >= 0) s = s[..ende];

        var teile = s.Split('.');
        if (teile.Length is < 1 or > 3) return null;
        var zahlen = new int[3];
        for (var i = 0; i < teile.Length; i++)
        {
            if (!int.TryParse(teile[i], NumberStyles.None, CultureInfo.InvariantCulture, out zahlen[i])) return null;
        }
        return new Version(zahlen[0], zahlen[1], zahlen[2]);
    }

    /// <summary>Vorabversion (Tag mit "-", z. B. "v1.2.0-beta.1")? Solche Versionen werden nie angeboten.</summary>
    public static bool IstVorabversion(string tag) => tag.Contains('-');

    /// <summary>Kurzform MAJOR.MINOR.PATCH einer Version.</summary>
    public static string Text(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";

    /// <summary>
    /// Liest das Tag aus der Weiterleitung von <c>…/releases/latest</c> auf <c>…/releases/tag/&lt;tag&gt;</c>.
    /// Gibt null zurück, wenn die Adresse auf kein Tag zeigt (z. B. noch kein Release: Weiterleitung auf <c>…/releases</c>).
    /// </summary>
    public static string? TagAusAdresse(Uri? adresse)
    {
        if (adresse is null) return null;
        var pfad = adresse.IsAbsoluteUri ? adresse.AbsolutePath : adresse.OriginalString.Split('?', '#')[0];
        const string marke = "/releases/tag/";
        var i = pfad.IndexOf(marke, StringComparison.Ordinal);
        if (i < 0) return null;
        var tag = Uri.UnescapeDataString(pfad[(i + marke.Length)..].TrimEnd('/'));
        return string.IsNullOrWhiteSpace(tag) || tag.Contains('/') ? null : tag;
    }

    /// <summary>Vergleicht das Release-Tag mit der eigenen Version und formuliert die Meldung.</summary>
    public static PruefErgebnis Bewerten(string tag, string eigeneVersion)
    {
        var neu = VersionLesen(tag);
        var eigen = VersionLesen(eigeneVersion);
        if (neu is null || eigen is null)
        {
            return new PruefErgebnis(PruefErgebnisArt.Fehler, $"Die Versionsangabe „{tag}“ ist ungültig.");
        }
        return neu > eigen && !IstVorabversion(tag)
            ? new PruefErgebnis(PruefErgebnisArt.NeuereVersion, $"Version {Text(neu)} ist verfügbar (installiert: {Text(eigen)}).", Text(neu), tag)
            : new PruefErgebnis(PruefErgebnisArt.Aktuell, $"PhoMiniPrint ist aktuell ({Text(eigen)}).");
    }

    /// <summary>Reiner Dateiname ohne Pfadanteile und ohne "..".</summary>
    public static bool IstReinerDateiname(string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        !name.Contains('/') && !name.Contains('\\') && !name.Contains("..") &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    /// <summary>
    /// Sucht in SHA256SUMS.txt (Zeilen "hash  name" oder "hash *name", wie sha256sum sie schreibt)
    /// den Installer: Name enthält "setup" und endet auf ".exe", reiner Dateiname. Null, wenn keiner da ist.
    /// </summary>
    public static InstallerEintrag? InstallerAusPruefsummen(string inhalt)
    {
        foreach (var (hash, name) in PruefsummenZeilen(inhalt))
        {
            if (name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                IstReinerDateiname(name))
            {
                return new InstallerEintrag(name, hash);
            }
        }
        return null;
    }

    private static IEnumerable<(string Hash, string Name)> PruefsummenZeilen(string inhalt)
    {
        foreach (var roh in inhalt.Split('\n'))
        {
            var zeile = roh.Trim();
            var leer = zeile.IndexOfAny([' ', '\t']);
            if (leer != 64) continue;
            var hash = zeile[..64];
            if (!hash.All(Uri.IsHexDigit)) continue;
            var name = zeile[leer..].TrimStart(' ', '\t');
            if (name.StartsWith('*')) name = name[1..];
            yield return (hash.ToLowerInvariant(), name);
        }
    }

    /// <summary>SHA-256 eines Datenstroms als Hex in Kleinbuchstaben.</summary>
    public static string Sha256(Stream daten) => Convert.ToHexStringLower(SHA256.HashData(daten));

    /// <summary>Prüft eine Datei gegen die erwartete SHA-256-Summe.</summary>
    public static bool PruefsummeStimmt(string pfad, string erwartet)
    {
        using var f = File.OpenRead(pfad);
        return string.Equals(Sha256(f), erwartet, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Fragt auf Knopfdruck das neueste GitHub-Release ab und lädt den Installer geprüft herunter.
/// Nutzt nur die Web-Adressen von github.com (keine API, daher kein Stundenlimit),
/// keine Prüfung im Hintergrund, kein Token, keine persönlichen Daten.
/// </summary>
/// <param name="ohneUmleitung">Client, der Weiterleitungen NICHT folgt (für <c>releases/latest</c>).</param>
/// <param name="mitUmleitung">Client für Downloads, der Weiterleitungen folgt; ohne Angabe wird <paramref name="ohneUmleitung"/> verwendet.</param>
public sealed class Updatepruefer(HttpClient ohneUmleitung, HttpClient? mitUmleitung = null, string repository = Updatepruefer.StandardRepository) : IDisposable
{
    /// <summary>GitHub-Repository dieses Programms.</summary>
    public const string StandardRepository = "wikischwemler-ops/PhoMiniPrint";

    private readonly HttpClient _download = mitUmleitung ?? ohneUmleitung;
    private bool _clientsGehoerenMir;

    private string Basis => $"https://github.com/{repository}/releases";

    /// <summary>Erzeugt einen Updatepruefer mit eigenen HttpClients (allgemeiner User-Agent).</summary>
    public static Updatepruefer Erzeugen()
    {
        var abfrage = ClientErzeugen(new HttpClientHandler { AllowAutoRedirect = false }, TimeSpan.FromSeconds(30));
        var download = ClientErzeugen(new HttpClientHandler { AllowAutoRedirect = true }, TimeSpan.FromMinutes(10));
        return new Updatepruefer(abfrage, download) { _clientsGehoerenMir = true };
    }

    private static HttpClient ClientErzeugen(HttpMessageHandler handler, TimeSpan timeout)
    {
        var http = new HttpClient(handler) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PhoMiniPrint-Updater", "1.0"));
        return http;
    }

    /// <summary>Prüft, ob es eine neuere Version als <paramref name="eigeneVersion"/> gibt. Wirft nicht.</summary>
    public async Task<PruefErgebnis> PruefenAsync(string eigeneVersion, CancellationToken abbruch = default)
    {
        try
        {
            using var antwort = await ohneUmleitung.GetAsync($"{Basis}/latest", HttpCompletionOption.ResponseHeadersRead, abbruch).ConfigureAwait(false);
            var status = (int)antwort.StatusCode;

            Uri? ziel = status is >= 300 and < 400
                ? antwort.Headers.Location
                : antwort.IsSuccessStatusCode ? antwort.RequestMessage?.RequestUri : null; // falls doch umgeleitet wurde

            if (status is >= 300 and < 400 || antwort.IsSuccessStatusCode)
            {
                var tag = Aktualisierung.TagAusAdresse(ziel);
                return tag is null
                    ? new PruefErgebnis(PruefErgebnisArt.KeinRelease, "Es ist noch keine Version veröffentlicht.")
                    : Aktualisierung.Bewerten(tag, eigeneVersion);
            }
            if (antwort.StatusCode == HttpStatusCode.NotFound)
            {
                return new PruefErgebnis(PruefErgebnisArt.KeinRelease, "Es ist noch keine Version veröffentlicht.");
            }
            if (antwort.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new PruefErgebnis(PruefErgebnisArt.Fehler, "GitHub hat zu viele Anfragen gezählt. Bitte später erneut versuchen.");
            }
            return new PruefErgebnis(PruefErgebnisArt.Fehler, $"GitHub antwortet nicht wie erwartet (HTTP {status}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !abbruch.IsCancellationRequested)
        {
            return new PruefErgebnis(PruefErgebnisArt.Fehler, "Keine Verbindung zu GitHub. Bitte Internetverbindung prüfen.");
        }
    }

    /// <summary>
    /// Lädt SHA256SUMS.txt und den darin genannten Installer des Releases <paramref name="tag"/>
    /// in einen eigenen Ordner unter %TEMP% und prüft die SHA-256-Summe. Gibt den Pfad des geprüften Installers zurück.
    /// </summary>
    /// <exception cref="AktualisierungsFehler">Datei fehlt, Download fehlgeschlagen oder Prüfsumme falsch.</exception>
    public async Task<string> HerunterladenAsync(string tag, IProgress<double>? fortschritt = null, string? zielordner = null, CancellationToken abbruch = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        var tagTeil = Uri.EscapeDataString(tag);
        string? pfad = null;

        try
        {
            string summenText;
            using (var antwort = await _download.GetAsync($"{Basis}/download/{tagTeil}/{Aktualisierung.PruefsummenDatei}", abbruch).ConfigureAwait(false))
            {
                if (antwort.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new AktualisierungsFehler($"Das Release enthält keine {Aktualisierung.PruefsummenDatei}. Ohne Prüfsumme wird aus Sicherheitsgründen nicht installiert.");
                }
                if (!antwort.IsSuccessStatusCode)
                {
                    throw new AktualisierungsFehler($"{Aktualisierung.PruefsummenDatei} konnte nicht geladen werden (HTTP {(int)antwort.StatusCode}).");
                }
                summenText = await antwort.Content.ReadAsStringAsync(abbruch).ConfigureAwait(false);
            }

            var installer = Aktualisierung.InstallerAusPruefsummen(summenText)
                ?? throw new AktualisierungsFehler($"In {Aktualisierung.PruefsummenDatei} steht kein Installer (*Setup*.exe).");

            zielordner ??= Path.Combine(Path.GetTempPath(), "PhoMiniPrint-Update");
            Directory.CreateDirectory(zielordner);
            pfad = Path.Combine(zielordner, installer.Name);

            using (var antwort = await _download.GetAsync($"{Basis}/download/{tagTeil}/{Uri.EscapeDataString(installer.Name)}", HttpCompletionOption.ResponseHeadersRead, abbruch).ConfigureAwait(false))
            {
                if (!antwort.IsSuccessStatusCode)
                {
                    throw new AktualisierungsFehler($"Der Download ist fehlgeschlagen (HTTP {(int)antwort.StatusCode}).");
                }
                var gesamt = antwort.Content.Headers.ContentLength;
                await using var quelle = await antwort.Content.ReadAsStreamAsync(abbruch).ConfigureAwait(false);
                await using var ziel = File.Create(pfad);
                var puffer = new byte[81920];
                long gelesen = 0;
                int n;
                while ((n = await quelle.ReadAsync(puffer, abbruch).ConfigureAwait(false)) > 0)
                {
                    await ziel.WriteAsync(puffer.AsMemory(0, n), abbruch).ConfigureAwait(false);
                    gelesen += n;
                    if (gesamt > 0) fortschritt?.Report((double)gelesen / gesamt.Value);
                }
            }

            if (!Aktualisierung.PruefsummeStimmt(pfad, installer.Sha256))
            {
                File.Delete(pfad);
                throw new AktualisierungsFehler("Die Prüfsumme des Installers stimmt nicht. Die Datei wurde gelöscht und nicht ausgeführt.");
            }
            return pfad;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !abbruch.IsCancellationRequested)
        {
            if (pfad is not null)
            {
                try { File.Delete(pfad); } catch (IOException) { }
            }
            throw new AktualisierungsFehler("Der Download ist fehlgeschlagen. Bitte Internetverbindung prüfen.", ex);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_clientsGehoerenMir) return;
        ohneUmleitung.Dispose();
        _download.Dispose();
    }
}
