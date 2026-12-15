using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class DruckerverbindungTests
{
    [Theory]
    [InlineData(true, 0, 10)]
    [InlineData(true, 600, 10)]
    [InlineData(false, 0, 1)]
    [InlineData(false, 59, 1)]
    [InlineData(false, 61, 5)]
    public void Ohne_Verbindung_wird_schnell_neu_versucht(bool verbunden, int getrenntSekunden, int erwartet) =>
        Assert.Equal(TimeSpan.FromSeconds(erwartet), Druckerverbindung.Wartezeit(verbunden, TimeSpan.FromSeconds(getrenntSekunden)));
}
