using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class FensterpassungTests
{
    /// <summary>Fenster des Programms: gestaltete Größe und kleinste erlaubte Größe (wie im XAML).</summary>
    private static readonly (string Name, Entwurfsgroesse Design, double MinWidth, double MinHeight)[] Windows =
    [
        ("Hauptfenster", new(1180, 820), 860, 480),
    ];

    // Übliche Bildschirme: Auflösung ohne Taskleiste und Windows-Skalierung
    [Theory]
    [InlineData("13 Zoll, 1920x1080, 150 %", 1920, 1008, 1.5)]
    [InlineData("13 Zoll, 1920x1200, 150 %", 1920, 1128, 1.5)]
    [InlineData("13 Zoll, 2560x1600, 200 %", 2560, 1504, 2.0)]
    [InlineData("13 Zoll, 1366x768, 100 %", 1366, 720, 1.0)]
    [InlineData("14 Zoll, 1920x1080, 175 %", 1920, 996, 1.75)]
    [InlineData("16 Zoll, 2560x1600, 150 %", 2560, 1528, 1.5)]
    [InlineData("19 Zoll, 1280x1024, 100 %", 1280, 976, 1.0)]
    [InlineData("19 Zoll, 1440x900, 100 %", 1440, 852, 1.0)]
    [InlineData("24 Zoll, 1920x1080, 100 %", 1920, 1032, 1.0)]
    [InlineData("27 Zoll, 2560x1440, 100 %", 2560, 1392, 1.0)]
    [InlineData("27 Zoll, 3840x2160, 150 %", 3840, 2088, 1.5)]
    [InlineData("sehr klein, 1024x600, 100 %", 1024, 552, 1.0)]
    [InlineData("hochkant, 1080x1920, 100 %", 1080, 1872, 1.0)]
    public void Jedes_Fenster_oeffnet_ganz_auf_dem_Bildschirm(string display, int width, int height, double scale)
    {
        // Der zweite Bildschirm liegt links oberhalb des ersten.
        foreach (var work in new[] { new Pixelrechteck(0, 0, width, height), new Pixelrechteck(-width, -200, width, height) })
        foreach (var (name, design, minWidth, minHeight) in Windows)
        {
            var w = Fensterpassung.Start(work, scale, design);
            Assert.True(w.X > work.X && w.Y > work.Y && w.Right < work.Right && w.Bottom < work.Bottom, $"{name}, {display}: {w} in {work}");
            Assert.InRange(Fensterpassung.Zoom(work, scale, design), Fensterpassung.MinZoom, Fensterpassung.MaxZoom);
            // WPF erzwingt die Mindestgröße: Sie muss kleiner sein als die Startgröße, wenn die Fläche knapp ist.
            Assert.True(minWidth * scale < work.Width * 0.94 && minHeight * scale < work.Height * 0.94, $"{name}, {display}: Mindestgröße zu groß");
        }
    }

    [Fact]
    public void Inhalt_waechst_im_Verhaeltnis_zum_Bildschirm()
    {
        var design = new Entwurfsgroesse(1180, 820);
        var laptop = Fensterpassung.Zoom(new Pixelrechteck(0, 0, 1920, 1008), 1.5, design);
        var desktop = Fensterpassung.Zoom(new Pixelrechteck(0, 0, 1920, 1032), 1.0, design);
        var large = Fensterpassung.Zoom(new Pixelrechteck(0, 0, 2560, 1392), 1.0, design);
        Assert.True(laptop < 1 && laptop < desktop && desktop < large, $"{laptop} {desktop} {large}");
    }

    [Fact]
    public void Fenster_kommt_nach_Bildschirmwechsel_zurueck()
    {
        var laptop = new Pixelrechteck(0, 0, 1920, 1008);
        Assert.Equal(new Pixelrechteck(0, 0, 1920, 1008), Fensterpassung.Inside(new Pixelrechteck(2100, -300, 2400, 1300), laptop));
        Assert.Equal(new Pixelrechteck(1120, 408, 800, 600), Fensterpassung.Inside(new Pixelrechteck(1700, 900, 800, 600), laptop));
        Assert.Equal(new Pixelrechteck(100, 100, 800, 600), Fensterpassung.Inside(new Pixelrechteck(100, 100, 800, 600), laptop));
    }

    [Fact]
    public void Dialog_schrumpft_bis_er_passt()
    {
        var laptop = new Pixelrechteck(0, 0, 1920, 1008);
        Assert.Equal(1, Fensterpassung.Shrink(new Pixelrechteck(0, 0, 780, 900), laptop));
        var tall = new Pixelrechteck(0, 0, 780, 1200);
        Assert.True(tall.Height * Fensterpassung.Shrink(tall, laptop) < laptop.Height);
    }
}
