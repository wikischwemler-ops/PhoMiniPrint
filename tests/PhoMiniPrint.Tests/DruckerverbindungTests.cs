using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class DruckerverbindungTests
{
    [Theory]
    [InlineData(true, 0, 5)]
    [InlineData(true, 600, 5)]
    [InlineData(false, 0, 0.25)]
    [InlineData(false, 59, 0.25)]
    [InlineData(false, 61, 5)]
    public void Ohne_Verbindung_wird_schnell_neu_versucht(bool verbunden, int getrenntSekunden, double erwartet) =>
        Assert.Equal(TimeSpan.FromSeconds(erwartet), Druckerverbindung.Wartezeit(verbunden, TimeSpan.FromSeconds(getrenntSekunden)));

    [Fact]
    public void Nach_fehlender_Antwort_wird_schnell_nachgefragt() =>
        Assert.Equal(TimeSpan.FromSeconds(1), Druckerverbindung.Wartezeit(verbunden: true, TimeSpan.Zero, ausfaelle: 1));

    [Fact]
    public void Verbindungszeit_wird_in_Sekunden_mit_Komma_angezeigt()
    {
        Assert.Equal("2,4 s", Druckerstatus.VerbindungszeitText(TimeSpan.FromMilliseconds(2430)));
        Assert.Equal("1:00 min", Druckerstatus.VerbindungszeitText(TimeSpan.FromSeconds(59.97) + TimeSpan.FromMilliseconds(30)));
        Assert.Equal("1:05 min", Druckerstatus.VerbindungszeitText(TimeSpan.FromSeconds(65.4)));
        Assert.Equal("–", Druckerstatus.VerbindungszeitText(null));
    }
}
