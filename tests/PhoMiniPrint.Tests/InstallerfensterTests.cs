using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class InstallerfensterTests
{
    private const int Setup = 4711;
    private static readonly HashSet<nint> Keine = [];

    private static FensterInfo Fenster(
        nint handle = 100, string titel = "Setup – PhoMiniPrint", int breite = 600, int hoehe = 450,
        bool sichtbar = true, bool besitzer = false, int pid = Setup, string? bild = @"C:\Users\x\AppData\Local\Temp\PhoMiniPrint-Setup-1.0.2.exe") =>
        new(handle, titel, breite, hoehe, sichtbar, besitzer, pid, bild);

    [Fact]
    public void Assistent_des_gestarteten_Prozesses_wird_erkannt() =>
        Assert.True(Installerfenster.IstAssistent(Fenster(), Keine, Setup));

    [Fact]
    public void Assistent_des_Inno_Hilfsprozesses_wird_erkannt() =>
        Assert.True(Installerfenster.IstAssistent(
            Fenster(pid: 999, bild: @"C:\Users\x\AppData\Local\Temp\is-AB12C.tmp\PhoMiniPrint-Setup-1.0.2.TMP"), Keine, Setup));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(49, 400)]
    [InlineData(400, 49)]
    public void Leere_oder_winzige_Fenster_zaehlen_nicht(int breite, int hoehe) =>
        Assert.False(Installerfenster.IstAssistent(Fenster(breite: breite, hoehe: hoehe), Keine, Setup));

    [Fact]
    public void Unsichtbare_besessene_und_titellose_Fenster_zaehlen_nicht()
    {
        Assert.False(Installerfenster.IstAssistent(Fenster(sichtbar: false), Keine, Setup));
        Assert.False(Installerfenster.IstAssistent(Fenster(besitzer: true), Keine, Setup));
        Assert.False(Installerfenster.IstAssistent(Fenster(titel: " "), Keine, Setup));
    }

    [Fact]
    public void Schon_vorher_offene_Fenster_zaehlen_nicht() =>
        Assert.False(Installerfenster.IstAssistent(Fenster(handle: 100), new HashSet<nint> { 100 }, Setup));

    [Fact]
    public void Fremde_Programme_zaehlen_nicht() =>
        Assert.False(Installerfenster.IstAssistent(Fenster(pid: 999, bild: @"C:\Program Files\Browser\browser.exe"), Keine, Setup));

    [Fact]
    public void Fremdes_Fenster_ohne_lesbaren_Pfad_zaehlt_nicht() =>
        Assert.False(Installerfenster.IstAssistent(Fenster(pid: 999, bild: null), Keine, Setup));
}
