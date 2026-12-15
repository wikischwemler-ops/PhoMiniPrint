namespace PhoMiniPrint.Printer;

/// <summary>Was ein Druckvorgang von der Verbindung braucht; in Tests durch eine Attrappe ersetzbar.</summary>
public interface IDruckkanal
{
    int AnzahlMeldungen { get; }

    (T02Meldung? Antwort, TimeSpan Dauer) AbfrageMitAntwort(byte[] befehl, byte kennung, TimeSpan frist);

    void Senden(ReadOnlySpan<byte> daten, IProgress<double>? fortschritt = null, TimeSpan? schreibfrist = null);

    bool AufFertigmeldungWarten(int abMeldung, TimeSpan frist);
}
