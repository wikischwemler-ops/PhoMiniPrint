using System.IO;
using System.Net.Http;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace PhoMiniPrint.Core;

/// <summary>Eine Datei (Asset) eines GitHub-Releases.</summary>
public sealed record ReleaseDatei(string Name, string DownloadUrl);

/// <summary>Das neueste GitHub-Release: Tag und Dateien.</summary>
public sealed record ReleaseInfo(string Tag, IReadOnlyList<ReleaseDatei> Dateien);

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

/// <summary>Ergebnis der Update-Prüfung mit fertigem Meldungstext.</summary>
public sealed record PruefErgebnis(PruefErgebnisArt Art, string Meldung, string? NeueVersion = null, ReleaseInfo? Release = null);

/// <summary>Fehler beim Herunterladen oder Prüfen eines Updates, mit verständlicher Meldung.</summary>
public sealed class AktualisierungsFehler(string meldung, Exception? ursache = null) : Exception(meldung, ursache);

/// <summary>
/// Reine Logik der Update-Prüfung: Versionen vergleichen, Release-Antwort lesen,
/// Installer und Prüfsummen finden. Ohne Netz und ohne Oberfläche, damit sie testbar ist.
/// </summary>
public static class Aktualisierung
{
    /// <summary>Name der Prüfsummendatei in jedem Release.</summary>
    public const string PruefsummenDatei = "SHA256SUMS.txt";

    /// <summary>
    /// Liest eine Versionsangabe wie "v1.2.3", "1.2" oder "1.2.3-beta" als <see cref="Version"/> (Major.Minor.Build).
    /// Gibt null zurück, wenn die Angabe keine Version ist.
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

    /// <summary>Kurzform MAJOR.MINOR.PATCH einer Version.</summary>
    public static string Text(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";

    /// <summary>Liest die Antwort von <c>/releases/latest</c>.</summary>
    /// <exception cref="AktualisierungsFehler">Antwort ist kein gültiges Release.</exception>
    public static ReleaseInfo ReleaseLesen(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var wurzel = doc.RootElement;
            var tag = wurzel.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag)) throw new AktualisierungsFehler("Die Antwort von GitHub enthält keine Versionsangabe.");

            var dateien = new List<ReleaseDatei>();
            if (wurzel.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(url)) dateien.Add(new ReleaseDatei(name, url));
                }
            }
            return new ReleaseInfo(tag, dateien);
        }
        catch (JsonException ex)
        {
            throw new AktualisierungsFehler("Die Antwort von GitHub konnte nicht gelesen werden.", ex);
        }
    }

    /// <summary>Vergleicht das Release mit der eigenen Version und formuliert die Meldung.</summary>
    public static PruefErgebnis Bewerten(ReleaseInfo release, string eigeneVersion)
    {
        ArgumentNullException.ThrowIfNull(release);
        var neu = VersionLesen(release.Tag);
        var eigen = VersionLesen(eigeneVersion);
        if (neu is null || eigen is null)
        {
            return new PruefErgebnis(PruefErgebnisArt.Fehler, $"Die Versionsangabe „{release.Tag}“ ist ungültig.");
        }
        return neu > eigen
            ? new PruefErgebnis(PruefErgebnisArt.NeuereVersion, $"Version {Text(neu)} ist verfügbar (installiert: {Text(eigen)}).", Text(neu), release)
            : new PruefErgebnis(PruefErgebnisArt.Aktuell, $"PhoMiniPrint ist aktuell ({Text(eigen)}).");
    }

    /// <summary>Sucht den Installer (<c>*Setup*.exe</c>) unter den Dateien des Releases.</summary>
    public static ReleaseDatei? InstallerFinden(ReleaseInfo release) =>
        release.Dateien.FirstOrDefault(d =>
            d.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase) &&
            d.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>Sucht <c>SHA256SUMS.txt</c> unter den Dateien des Releases.</summary>
    public static ReleaseDatei? PruefsummenFinden(ReleaseInfo release) =>
        release.Dateien.FirstOrDefault(d => d.Name.Equals(PruefsummenDatei, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Liest die SHA-256-Summe einer Datei aus dem Inhalt von SHA256SUMS.txt
    /// (Zeilen "hash  name" oder "hash *name", wie sha256sum sie schreibt). Ergebnis in Kleinbuchstaben oder null.
    /// </summary>
    public static string? PruefsummeLesen(string inhalt, string dateiname)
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
            if (name.Equals(dateiname, StringComparison.OrdinalIgnoreCase)) return hash.ToLowerInvariant();
        }
        return null;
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
/// Keine Prüfung im Hintergrund, kein Token, keine persönlichen Daten.
/// </summary>
public sealed class Updatepruefer(HttpClient http, string repository = Updatepruefer.StandardRepository)
{
    /// <summary>GitHub-Repository dieses Programms.</summary>
    public const string StandardRepository = "wikischwemler-ops/PhoMiniPrint";

    /// <summary>Erzeugt einen HttpClient mit allgemeinem User-Agent für die GitHub-API.</summary>
    public static HttpClient ClientErzeugen()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PhoMiniPrint-Updater", "1.0"));
        return http;
    }

    /// <summary>Prüft, ob es eine neuere Version als <paramref name="eigeneVersion"/> gibt. Wirft nicht.</summary>
    public async Task<PruefErgebnis> PruefenAsync(string eigeneVersion, CancellationToken abbruch = default)
    {
        try
        {
            using var anfrage = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
            anfrage.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var antwort = await http.SendAsync(anfrage, abbruch).ConfigureAwait(false);

            if (antwort.StatusCode == HttpStatusCode.NotFound)
            {
                return new PruefErgebnis(PruefErgebnisArt.KeinRelease, "Es ist noch keine Version veröffentlicht.");
            }
            if (antwort.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return new PruefErgebnis(PruefErgebnisArt.Fehler, "GitHub hat zu viele Anfragen gezählt. Bitte später erneut versuchen.");
            }
            if (!antwort.IsSuccessStatusCode)
            {
                return new PruefErgebnis(PruefErgebnisArt.Fehler, $"GitHub antwortet nicht wie erwartet (HTTP {(int)antwort.StatusCode}).");
            }

            var json = await antwort.Content.ReadAsStringAsync(abbruch).ConfigureAwait(false);
            return Aktualisierung.Bewerten(Aktualisierung.ReleaseLesen(json), eigeneVersion);
        }
        catch (AktualisierungsFehler ex)
        {
            return new PruefErgebnis(PruefErgebnisArt.Fehler, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !abbruch.IsCancellationRequested)
        {
            return new PruefErgebnis(PruefErgebnisArt.Fehler, "Keine Verbindung zu GitHub. Bitte Internetverbindung prüfen.");
        }
    }

    /// <summary>
    /// Lädt Installer und SHA256SUMS.txt des Releases in einen eigenen Ordner unter %TEMP%
    /// und prüft die SHA-256-Summe. Gibt den Pfad des geprüften Installers zurück.
    /// </summary>
    /// <exception cref="AktualisierungsFehler">Datei fehlt, Download fehlgeschlagen oder Prüfsumme falsch.</exception>
    public async Task<string> HerunterladenAsync(ReleaseInfo release, IProgress<double>? fortschritt = null, string? zielordner = null, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        var installer = Aktualisierung.InstallerFinden(release)
            ?? throw new AktualisierungsFehler("Das Release enthält keinen Installer.");
        var summen = Aktualisierung.PruefsummenFinden(release)
            ?? throw new AktualisierungsFehler($"Das Release enthält keine {Aktualisierung.PruefsummenDatei}. Ohne Prüfsumme wird aus Sicherheitsgründen nicht installiert.");
        if (installer.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || installer.Name.Contains(".."))
        {
            throw new AktualisierungsFehler("Der Dateiname des Installers ist ungültig.");
        }

        zielordner ??= Path.Combine(Path.GetTempPath(), "PhoMiniPrint-Update");
        Directory.CreateDirectory(zielordner);
        var pfad = Path.Combine(zielordner, installer.Name);

        try
        {
            var summenText = await http.GetStringAsync(summen.DownloadUrl, abbruch).ConfigureAwait(false);
            var erwartet = Aktualisierung.PruefsummeLesen(summenText, installer.Name)
                ?? throw new AktualisierungsFehler($"In {Aktualisierung.PruefsummenDatei} steht keine Prüfsumme für {installer.Name}.");

            using (var antwort = await http.GetAsync(installer.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, abbruch).ConfigureAwait(false))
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

            if (!Aktualisierung.PruefsummeStimmt(pfad, erwartet))
            {
                File.Delete(pfad);
                throw new AktualisierungsFehler("Die Prüfsumme des Installers stimmt nicht. Die Datei wurde gelöscht und nicht ausgeführt.");
            }
            return pfad;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !abbruch.IsCancellationRequested)
        {
            try { File.Delete(pfad); } catch (IOException) { }
            throw new AktualisierungsFehler("Der Download ist fehlgeschlagen. Bitte Internetverbindung prüfen.", ex);
        }
    }
}
