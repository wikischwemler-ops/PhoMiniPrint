using System.Diagnostics;
using System.IO;
using PhoMiniPrint.Printer;

namespace PhoMiniPrint.Core;

/// <summary>
/// Hält die Verbindung zum T02 offen, fragt alle 5 s Akku und Papier ab (F-01, F-02) und druckt
/// über dieselbe Verbindung. Während eines Drucks ruhen die Abfragen; Meldungen des Druckers
/// werden aber immer ausgewertet. Bleibt eine Antwort aus, wird nach 1 s nachgefragt;
/// nach drei Ausfällen in Folge wird getrennt und neu verbunden. Vor jedem Druck wird die Verbindung geprüft
/// und, falls sie tot ist, erst erneuert.
/// Ohne Verbindung wird in kurzen Abständen weiterprobiert, damit ein eingeschalteter Drucker
/// ohne Zutun gleich bereit ist.
/// </summary>
public sealed class Druckerverbindung : IDisposable
{
    public static readonly TimeSpan Abfrageabstand = TimeSpan.FromSeconds(5);

    /// <summary>Pause bis zur Nachfrage, wenn der Drucker eine Abfrage nicht beantwortet hat.</summary>
    public static readonly TimeSpan Nachfrageabstand = TimeSpan.FromSeconds(1);

    /// <summary>So lange nach einem Druck zählen fehlende Antworten nicht (der T02 überhört dann Abfragen).</summary>
    private static readonly TimeSpan SchonzeitNachDruck = TimeSpan.FromSeconds(10);

    /// <summary>Pause zwischen Verbindungsversuchen kurz nach Start oder Abbruch.</summary>
    public static readonly TimeSpan KurzePause = TimeSpan.FromMilliseconds(250);

    /// <summary>Pause, wenn der Drucker schon länger weg ist (schont andere Bluetooth-Geräte).</summary>
    public static readonly TimeSpan LangePause = TimeSpan.FromSeconds(5);

    /// <summary>So lange nach Start oder Abbruch wird mit kurzer Pause probiert.</summary>
    public static readonly TimeSpan EiligeZeit = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan Antwortfrist = TimeSpan.FromSeconds(2);
    private const int MaxAusfaelle = 3;

    private const byte KennungUeberhitzt = 0x03;
    private const byte KennungAkku = 0x04;
    private const byte KennungPapier = 0x06;

    private readonly SemaphoreSlim _zugriff = new(1, 1);
    private readonly CancellationTokenSource _ende = new();
    private readonly Akkuglaettung _akku = new();
    private readonly Verbindungsqualitaet _qualitaet = new();
    private readonly Lock _statusSperre = new();
    private readonly Func<(string? Adresse, string? ComPort)> _zuletztVerwendet;

    private SppVerbindung? _verbindung;
    private T02Fundstelle? _drucker;
    private Druckerstatus _status = Druckerstatus.Unverbunden;
    private int _ausfaelle;
    private int _fehlversuche;
    private bool _sucheErzwingen;
    private bool _verbindetAngezeigt;
    private long _beginn;
    private DateTime _druckende = DateTime.MinValue;
    private DateTime _getrenntSeit = DateTime.UtcNow;
    private Task? _schleife;

    /// <param name="zuletztVerwendet">Liefert Adresse und COM-Port des zuletzt verwendeten Druckers (F-10).</param>
    public Druckerverbindung(Func<(string? Adresse, string? ComPort)> zuletztVerwendet)
    {
        _zuletztVerwendet = zuletztVerwendet;
    }

    /// <summary>Neuer Status; wird auf einem Hintergrund-Thread ausgelöst.</summary>
    public event EventHandler<Druckerstatus>? StatusGeaendert;

    /// <summary>Ein Drucker wurde gefunden und verbunden (für „zuletzt verwendet“).</summary>
    public event EventHandler<T02Fundstelle>? Verbunden;

    public Druckerstatus Status
    {
        get
        {
            lock (_statusSperre)
            {
                return _status;
            }
        }
    }

    /// <summary>Startet Verbindungsaufbau und regelmäßige Abfrage im Hintergrund.</summary>
    public void Starten() => _schleife ??= Task.Run(() => SchleifeAsync(_ende.Token));

    /// <summary>Pause bis zur nächsten Runde: verbunden = Statusabfrage, sonst nächster Verbindungsversuch.</summary>
    public static TimeSpan Wartezeit(bool verbunden, TimeSpan getrenntSeit, int ausfaelle = 0) =>
        verbunden ? (ausfaelle > 0 ? Nachfrageabstand : Abfrageabstand) : getrenntSeit < EiligeZeit ? KurzePause : LangePause;

    /// <summary>
    /// Sofort neu suchen und verbinden (Menü „Drucker suchen“). Läuft im Hintergrund: Windows blockiert
    /// beim Öffnen des Ports bis zu einer halben Minute, wenn der Drucker aus ist.
    /// </summary>
    public async Task NeuVerbindenAsync()
    {
        await _zugriff.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                Trennen();
                _fehlversuche = 0;
                _sucheErzwingen = true; // nicht den gemerkten Port nehmen, sondern wirklich suchen
                Abfragen();
            }).ConfigureAwait(false);
        }
        finally
        {
            _zugriff.Release();
        }
    }

    /// <summary>Druckt über die offene Verbindung; verbindet vorher, falls nötig.</summary>
    public async Task<Druckergebnis> DruckenAsync(Druckdaten daten, IProgress<Druckfortschritt>? fortschritt)
    {
        ArgumentNullException.ThrowIfNull(daten);
        await _zugriff.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var ergebnis = EinmalDrucken(daten, fortschritt);
                if (ergebnis.Verlust == Verbindungsverlust.VorDemSenden)
                {
                    // Noch nichts gedruckt: Verbindung ist erneuert, der zweite Versuch ist gefahrlos.
                    ergebnis = EinmalDrucken(daten, fortschritt);
                }

                return ergebnis;
            }).ConfigureAwait(false);
        }
        finally
        {
            _zugriff.Release();
        }
    }

    private Druckergebnis EinmalDrucken(Druckdaten daten, IProgress<Druckfortschritt>? fortschritt)
    {
        fortschritt?.Report(new Druckfortschritt(Druckphase.Verbinden, 0));
        if (_verbindung is null && !Verbinden(imHintergrund: false))
        {
            return new Druckergebnis(false, _drucker is null
                ? "Kein gekoppelter T02 gefunden. Bitte den Drucker einschalten und in Windows koppeln."
                : $"Keine Verbindung zum {_drucker.Name} ({_drucker.ComPort}). Ist der Drucker eingeschaltet?");
        }

        StatusAendern(s => s with { Zustand = Verbindungszustand.Druckt });
        var uhr = Stopwatch.StartNew();
        var ergebnis = Druckdienst.AufVerbindungDrucken(_verbindung!, daten, fortschritt);
        if (ergebnis.Verlust == Verbindungsverlust.Keiner)
        {
            _druckende = DateTime.UtcNow;
            _akku.DruckBeendet(_druckende);
            StatusAendern(s => s with { Zustand = Verbindungszustand.Bereit });
            return ergebnis;
        }

        // Nicht auf IstOffen verlassen: Windows meldet den Port auch nach einem Bluetooth-Abbruch als offen.
        Verbindungsprotokoll.Schreiben(
            $"Druck {ergebnis.Verlust} nach {uhr.Elapsed.TotalSeconds:0.0} s, {daten.Auftrag.Length} Byte, {daten.Zeilen} Zeilen – {ergebnis.Meldung} – {ergebnis.Ursache}");
        Trennen();
        return ergebnis;
    }

    private async Task SchleifeAsync(CancellationToken abbruch)
    {
        while (true)
        {
            if (await _zugriff.WaitAsync(0, abbruch).ConfigureAwait(false))
            {
                try
                {
                    Abfragen();
                }
                finally
                {
                    _zugriff.Release();
                }
            }

            await Task.Delay(Wartezeit(_verbindung is not null, DateTime.UtcNow - _getrenntSeit, _ausfaelle), abbruch).ConfigureAwait(false);
        }
    }

    /// <summary>Eine Abfragerunde: ggf. verbinden, dann Akku und Papier abfragen.</summary>
    private void Abfragen()
    {
        if (_verbindung is null && !Verbinden(imHintergrund: true))
        {
            return;
        }

        var akku = Abfrage(T02Befehle.AbfrageAkku(), KennungAkku);
        // Ist die Verbindung schon beim Schreiben gescheitert, nicht noch einmal auf die Frist warten.
        var papier = _ausfaelle >= MaxAusfaelle ? null : Abfrage(T02Befehle.AbfragePapier(), KennungPapier);
        if (akku is null && papier is null && _ausfaelle >= MaxAusfaelle)
        {
            Verbindungsprotokoll.Schreiben("Drucker antwortet nicht mehr, verbinde neu.");
            Trennen();
            return;
        }

        StatusAendern(s => s with { Zustand = Verbindungszustand.Bereit, VerbindungsqualitaetProzent = _qualitaet.Prozent });
    }

    private T02Meldung? Abfrage(byte[] befehl, byte kennung)
    {
        try
        {
            var (antwort, dauer) = _verbindung!.AbfrageMitAntwort(befehl, kennung, Antwortfrist);
            if (antwort is null)
            {
                _qualitaet.Ausfall();
                if (DateTime.UtcNow - _druckende > SchonzeitNachDruck)
                {
                    _ausfaelle++;
                }

                return null;
            }

            _qualitaet.Erfolg(dauer);
            _ausfaelle = 0;
            return antwort;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            Verbindungsprotokoll.Schreiben($"Abfrage gescheitert – {Verbindungsprotokoll.Beschreiben(ex)}");
            _qualitaet.Ausfall();
            _ausfaelle = MaxAusfaelle;
            return null;
        }
    }

    /// <summary>
    /// Verbindet mit dem Drucker. Zuerst wird der zuletzt verwendete Port direkt geöffnet (spart die
    /// Gerätesuche), bei jedem dritten Versuch wird gesucht. Auch ein eingeschalteter T02 antwortet manchmal
    /// erst beim zweiten Versuch (gemessen: 2 von 8); so lange bleibt die Anzeige „Verbinde …“ stehen.
    /// </summary>
    private bool Verbinden(bool imHintergrund)
    {
        // Spätere Versuche im Hintergrund lassen die Anzeige „nicht verbunden“ stehen (kein Flackern).
        if (!_verbindetAngezeigt)
        {
            _beginn = Stopwatch.GetTimestamp();
        }

        if (!imHintergrund || _fehlversuche == 0)
        {
            _verbindetAngezeigt = true;
            StatusAendern(_ => Druckerstatus.Unverbunden with { Zustand = Verbindungszustand.Verbindet });
        }

        var (adresse, letzterPort) = _zuletztVerwendet();
        var suchen = _sucheErzwingen || _fehlversuche % 3 == 2;
        _sucheErzwingen = false;
        if (!suchen && !string.IsNullOrEmpty(adresse) && !string.IsNullOrEmpty(letzterPort))
        {
            _drucker = new T02Fundstelle(T02Geraet.Geraetenamen[0], adresse, letzterPort);
            var ergebnis = Oeffnen(_drucker, letzterPort, versuche: 1, antwortPruefen: true);
            if (ergebnis == Oeffnung.Verbunden)
            {
                return true;
            }

            // Port vorhanden, Drucker antwortet nicht: aus oder außer Reichweite – gleich weiterprobieren.
            if (ergebnis == Oeffnung.NichtErreichbar && imHintergrund)
            {
                return Fehlgeschlagen(imHintergrund);
            }
        }

        _drucker = Druckdienst.DruckerSuchen(adresse);
        if (_drucker?.ComPort is not { } port)
        {
            return Fehlgeschlagen(imHintergrund);
        }

        return Oeffnen(_drucker, port, imHintergrund ? 1 : 2, antwortPruefen: false) == Oeffnung.Verbunden || Fehlgeschlagen(imHintergrund);
    }

    private bool Fehlgeschlagen(bool imHintergrund)
    {
        _fehlversuche++;
        if (imHintergrund && _verbindetAngezeigt && _drucker?.ComPort is not null
            && _fehlversuche < 3 && Stopwatch.GetElapsedTime(_beginn) < TimeSpan.FromSeconds(12))
        {
            return false;
        }

        _verbindetAngezeigt = false;
        StatusAendern(_ => Druckerstatus.Unverbunden with { Name = _drucker?.Name, ComPort = _drucker?.ComPort });
        return false;
    }

    private enum Oeffnung
    {
        Verbunden,
        NichtErreichbar,
        FalscherPort,
    }

    /// <param name="antwortPruefen">Gemerkter Port: erst gültig, wenn dort wirklich ein T02 antwortet.</param>
    private Oeffnung Oeffnen(T02Fundstelle drucker, string port, int versuche, bool antwortPruefen)
    {
        var verbindung = new SppVerbindung(port);
        try
        {
            verbindung.Oeffnen(versuche);
            if (!antwortPruefen)
            {
                Thread.Sleep(300);
            }
            else if (verbindung.AbfrageMitAntwort(T02Befehle.AbfrageAkku(), KennungAkku, Antwortfrist).Antwort is null)
            {
                verbindung.Dispose();
                return Oeffnung.FalscherPort;
            }
        }
        catch (FileNotFoundException)
        {
            // Port gibt es nicht mehr (neu gekoppelt).
            verbindung.Dispose();
            return Oeffnung.FalscherPort;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException or ArgumentException)
        {
            verbindung.Dispose();
            return Oeffnung.NichtErreichbar;
        }

        if (_ende.IsCancellationRequested)
        {
            // Programm wurde während des Verbindens beendet.
            verbindung.Dispose();
            return Oeffnung.NichtErreichbar;
        }

        verbindung.MeldungEmpfangen += (_, m) => MeldungAuswerten(m);
        _verbindung = verbindung;
        _ausfaelle = 0;
        _fehlversuche = 0;
        _verbindetAngezeigt = false;
        _qualitaet.Zuruecksetzen();
        StatusAendern(s => s with { Zustand = Verbindungszustand.Bereit, Name = drucker.Name, ComPort = port, Verbindungszeit = s.Verbindungszeit ?? Druckerstatus.SeitProgrammstart });
        Verbunden?.Invoke(this, drucker);
        return Oeffnung.Verbunden;
    }

    private void Trennen()
    {
        _verbindung?.Dispose();
        _verbindung = null;
        _getrenntSeit = DateTime.UtcNow;
        _qualitaet.Zuruecksetzen();
        StatusAendern(s => Druckerstatus.Unverbunden with { Name = s.Name, ComPort = s.ComPort });
    }

    /// <summary>Wertet jede Meldung sofort aus, auch spontane während des Drucks.</summary>
    private void MeldungAuswerten(T02Meldung m)
    {
        switch (m.Kennung)
        {
            case KennungAkku when m.Wert <= 100:
                _akku.Hinzufuegen(m.Wert, DateTime.UtcNow);
                StatusAendern(s => s with { AkkuProzent = _akku.Wert });
                break;
            case KennungPapier:
                StatusAendern(s => s with { Papier = m.Wert == 0x88 ? Papierzustand.KeinPapier : Papierzustand.Ok });
                break;
            case KennungUeberhitzt:
                StatusAendern(s => s with { Ueberhitzt = m.Wert == 0xA9 });
                break;
        }
    }

    private void StatusAendern(Func<Druckerstatus, Druckerstatus> aenderung)
    {
        Druckerstatus neu;
        lock (_statusSperre)
        {
            neu = aenderung(_status);
            neu = neu with { Verbindungszeit = neu.Verbindungszeit ?? _status.Verbindungszeit };
            if (neu == _status)
            {
                return;
            }

            _status = neu;
        }

        StatusGeaendert?.Invoke(this, neu);
    }

    public void Dispose()
    {
        _ende.Cancel();
        var fertig = true;
        try
        {
            // Steckt die Schleife gerade im Öffnen des Ports fest (Drucker aus), nicht darauf warten:
            // Der Hintergrund-Thread endet mit dem Programm.
            fertig = _schleife?.Wait(_verbindung is null ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(3)) ?? true;
        }
        catch (AggregateException)
        {
            // Abbruch der Schleife ist erwartet.
        }

        _verbindung?.Dispose();
        if (fertig)
        {
            _ende.Dispose();
            _zugriff.Dispose();
        }
    }
}
