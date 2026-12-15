using System.IO;
using PhoMiniPrint.Core;
using PhoMiniPrint.Printer;

namespace PhoMiniPrint.Tests;

public class DruckabbruchTests
{
    private static readonly Druckdaten Daten = new(new byte[1280], new Rasterbild(8, 8), 8);

    [Fact]
    public void Tote_Verbindung_faellt_vor_dem_Senden_auf()
    {
        var kanal = new Attrappe { AntwortAbAbfrage = int.MaxValue };
        var ergebnis = Druckdienst.AufVerbindungDrucken(kanal, Daten);
        Assert.Equal(Verbindungsverlust.VorDemSenden, ergebnis.Verlust);
        Assert.Equal(0, kanal.Gesendet);
    }

    [Fact]
    public void Einzelne_ueberhoerte_Abfrage_verhindert_den_Druck_nicht()
    {
        var kanal = new Attrappe { AntwortAbAbfrage = 2 };
        Assert.True(Druckdienst.AufVerbindungDrucken(kanal, Daten).Erfolgreich);
    }

    [Fact]
    public void Fehler_beim_ersten_Paket_gilt_als_nichts_gedruckt()
    {
        var ergebnis = Druckdienst.AufVerbindungDrucken(new Attrappe { AbbruchBeiByte = 0 }, Daten);
        Assert.Equal(Verbindungsverlust.VorDemSenden, ergebnis.Verlust);
        Assert.Contains("IOException", ergebnis.Ursache);
    }

    [Fact]
    public void Abbruch_mitten_im_Senden_wird_nicht_wiederholbar_gemeldet()
    {
        var ergebnis = Druckdienst.AufVerbindungDrucken(new Attrappe { AbbruchBeiByte = 640 }, Daten);
        Assert.Equal(Verbindungsverlust.BeimDrucken, ergebnis.Verlust);
        Assert.Contains("50 %", ergebnis.Meldung);
    }

    [Fact]
    public void Kein_Papier_ist_kein_Verbindungsverlust()
    {
        var ergebnis = Druckdienst.AufVerbindungDrucken(new Attrappe { Papier = 0x88 }, Daten);
        Assert.False(ergebnis.Erfolgreich);
        Assert.Equal(Verbindungsverlust.Keiner, ergebnis.Verlust);
    }

    private sealed class Attrappe : IDruckkanal
    {
        private int _abfragen;

        public int AntwortAbAbfrage { get; init; } = 1;
        public int AbbruchBeiByte { get; init; } = int.MaxValue;
        public byte Papier { get; init; } = 0x89;
        public int Gesendet { get; private set; }
        public int AnzahlMeldungen => 0;

        public (T02Meldung? Antwort, TimeSpan Dauer) AbfrageMitAntwort(byte[] befehl, byte kennung, TimeSpan frist) =>
            (++_abfragen >= AntwortAbAbfrage ? new T02Meldung(kennung, Papier) : null, TimeSpan.Zero);

        public void Senden(ReadOnlySpan<byte> daten, IProgress<double>? fortschritt = null, TimeSpan? schreibfrist = null)
        {
            for (var start = 0; start < daten.Length; start += 128)
            {
                if (start >= AbbruchBeiByte)
                {
                    throw new IOException("Gerät weg");
                }

                Gesendet += Math.Min(128, daten.Length - start);
                fortschritt?.Report((double)Gesendet / daten.Length);
            }
        }

        public bool AufFertigmeldungWarten(int abMeldung, TimeSpan frist) => true;
    }
}
