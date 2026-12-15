using System.IO;
using PhoMiniPrint.Printer;

namespace PhoMiniPrint.Core;

/// <summary>Abschnitt eines Druckvorgangs für Fortschritt und Animation (FR-022).</summary>
public enum Druckphase
{
    Verbinden,
    Senden,
    Drucken,
    Fertig,
}

/// <summary>Fortschritt: Phase und Anteil 0–1 innerhalb der Phase.</summary>
public sealed record Druckfortschritt(Druckphase Phase, double Anteil);

/// <summary>Ob und wann die Verbindung während eines Druckvorgangs verloren ging.</summary>
public enum Verbindungsverlust
{
    Keiner,

    /// <summary>Vor dem ersten Paket: Es wurde nichts gedruckt, ein neuer Versuch ist gefahrlos.</summary>
    VorDemSenden,

    /// <summary>Nach dem ersten Paket: kein automatischer Neudruck, sonst käme das Etikett doppelt.</summary>
    BeimDrucken,
}

/// <summary>Ergebnis eines Druckvorgangs mit deutscher Meldung.</summary>
public sealed record Druckergebnis(bool Erfolgreich, string Meldung)
{
    public Verbindungsverlust Verlust { get; init; }

    /// <summary>Technische Ursache für das Protokoll.</summary>
    public string? Ursache { get; init; }
}

/// <summary>
/// Sendet einen fertigen Druckauftrag an den gekoppelten T02 (F-08).
/// Blockiert; aus der Oberfläche in einem Hintergrund-Task aufrufen.
/// </summary>
public static class Druckdienst
{
    /// <summary>Kennung und Wert der Meldung „kein Papier“ (M1: 1A 06 88; auch bei offenem Deckel).</summary>
    private const byte KennungPapier = 0x06;
    private const byte WertKeinPapier = 0x88;

    /// <summary>Kurz nach einem Druck überhört der T02 einzelne Abfragen; erst danach gilt die Verbindung als tot.</summary>
    private const int MaxPapierabfragen = 3;
    private static readonly TimeSpan Papierfrist = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Sucht einen gekoppelten T02 mit COM-Port; der zuletzt verwendete (Bluetooth-Adresse) hat Vorrang.
    /// Null, wenn keiner gefunden wurde.
    /// </summary>
    public static T02Fundstelle? DruckerSuchen(string? bevorzugteAdresse = null)
    {
        try
        {
            var gefunden = T02Suche.Suchen().Where(f => f.ComPort is not null).ToList();
            return gefunden.FirstOrDefault(f => string.Equals(f.Adresse, bevorzugteAdresse, StringComparison.OrdinalIgnoreCase))
                   ?? gefunden.FirstOrDefault();
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static Druckergebnis Drucken(Druckdaten daten, IProgress<Druckfortschritt>? fortschritt = null, string? bevorzugteAdresse = null)
    {
        ArgumentNullException.ThrowIfNull(daten);
        fortschritt?.Report(new Druckfortschritt(Druckphase.Verbinden, 0));

        var drucker = DruckerSuchen(bevorzugteAdresse);
        if (drucker?.ComPort is not { } port)
        {
            return new Druckergebnis(false, "Kein gekoppelter T02 gefunden. Bitte den Drucker einschalten und in Windows koppeln.");
        }

        using var verbindung = new SppVerbindung(port);
        try
        {
            verbindung.Oeffnen();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException)
        {
            return new Druckergebnis(false, $"Keine Verbindung zum {drucker.Name} ({port}). Ist der Drucker eingeschaltet?");
        }

        Thread.Sleep(300);
        return AufVerbindungDrucken(verbindung, daten, fortschritt);
    }

    /// <summary>Druckt über eine bereits geöffnete Verbindung: Papier prüfen, senden, auf „Druck fertig“ warten.</summary>
    /// <remarks>Die Antwort auf die Papierabfrage beweist zugleich, dass die Verbindung noch lebt.</remarks>
    public static Druckergebnis AufVerbindungDrucken(IDruckkanal verbindung, Druckdaten daten, IProgress<Druckfortschritt>? fortschritt = null)
    {
        ArgumentNullException.ThrowIfNull(verbindung);
        ArgumentNullException.ThrowIfNull(daten);
        var weiterleitung = new Fortschrittsweiterleitung(fortschritt);
        try
        {
            T02Meldung? papier = null;
            for (var versuch = 0; versuch < MaxPapierabfragen && papier is null; versuch++)
            {
                papier = verbindung.AbfrageMitAntwort(T02Befehle.AbfragePapier(), KennungPapier, Papierfrist).Antwort;
            }

            if (papier is null)
            {
                return Unterbrochen(0, "keine Antwort auf die Papierabfrage");
            }

            if (papier.Value.Wert == WertKeinPapier)
            {
                return new Druckergebnis(false, "Kein Papier oder Deckel offen.");
            }

            var ab = verbindung.AnzahlMeldungen;
            fortschritt?.Report(new Druckfortschritt(Druckphase.Senden, 0));
            verbindung.Senden(daten.Auftrag, weiterleitung, SppVerbindung.SchreibfristDruck);

            fortschritt?.Report(new Druckfortschritt(Druckphase.Drucken, 0));
            if (!verbindung.AufFertigmeldungWarten(ab, Druckfrist(daten.Zeilen)))
            {
                return new Druckergebnis(false, "Der Drucker hat das Druckende nicht gemeldet. Papierstau?");
            }

            fortschritt?.Report(new Druckfortschritt(Druckphase.Fertig, 1));
            return new Druckergebnis(true, $"Gedruckt: {daten.Bild.Hoehe / (double)T02Geraet.PunkteProMm:0.#} mm.");
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException)
        {
            return Unterbrochen(weiterleitung.Anteil, Verbindungsprotokoll.Beschreiben(ex));
        }
    }

    private static Druckergebnis Unterbrochen(double gesendet, string ursache) => gesendet <= 0
        ? new Druckergebnis(false, "Der Drucker antwortet nicht. Ist er eingeschaltet und in Reichweite?")
        {
            Verlust = Verbindungsverlust.VorDemSenden,
            Ursache = ursache,
        }
        : new Druckergebnis(false, $"Verbindung beim Drucken abgebrochen ({gesendet * 100:0} % gesendet). Bitte noch einmal drucken.")
        {
            Verlust = Verbindungsverlust.BeimDrucken,
            Ursache = ursache,
        };

    /// <summary>Wartezeit auf „Druck fertig“: Druckzeit (Schätzung 0,11 s/mm) plus 30 s Zuschlag, weil dunkle Bilder langsamer drucken.</summary>
    public static TimeSpan Druckfrist(int zeilen) =>
        TimeSpan.FromSeconds((zeilen / (double)T02Geraet.PunkteProMm * 0.11) + 30);

    /// <summary>Wandelt den Sendefortschritt (0–1) in einen <see cref="Druckfortschritt"/> um.</summary>
    private sealed class Fortschrittsweiterleitung(IProgress<Druckfortschritt>? ziel) : IProgress<double>
    {
        public double Anteil { get; private set; }

        public void Report(double value)
        {
            Anteil = value;
            ziel?.Report(new Druckfortschritt(Druckphase.Senden, value));
        }
    }
}
