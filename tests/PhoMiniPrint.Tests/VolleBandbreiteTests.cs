using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class VolleBandbreiteTests
{
    private static BildElement Bild(int breite, int hoehe, Action<byte[]>? malen = null)
    {
        var p = new byte[breite * hoehe * 4];
        Array.Fill(p, (byte)255);
        malen?.Invoke(p);
        return new BildElement(BitmapSource.Create(breite, hoehe, 96, 96, PixelFormats.Bgra32, null, p, breite * 4));
    }

    [Fact]
    public void Hochformat_nutzt_die_volle_Breite_und_bestimmt_die_Laenge()
    {
        var etikett = new Etikett { Laenge = 30 };
        var bild = Bild(923, 2000);

        Assert.True(Layout.VolleBandbreite(etikett, bild));

        Assert.Equal(48, bild.Hoehe);
        Assert.Equal(104, bild.Breite);
        Assert.Equal(108, etikett.Laenge); // plus 2 mm Rand links und rechts
        Assert.Empty(Layout.Pruefen(MitBild(etikett, bild)));
    }

    [Fact]
    public void Querformat_bleibt_ungedreht()
    {
        var etikett = new Etikett();
        var bild = Bild(400, 300);

        Assert.False(Layout.VolleBandbreite(etikett, bild));

        Assert.Equal(Drehung.Grad0, bild.Drehung);
        Assert.Equal((64.0, 48.0), (bild.Breite, bild.Hoehe));
        Assert.Empty(Layout.Pruefen(MitBild(etikett, bild)));
    }

    [Fact]
    public void Oberkante_des_Hochformats_kommt_zuerst_aus_dem_Drucker()
    {
        // Oberes Zehntel schwarz, Rest weiß.
        var bild = Bild(100, 200, p =>
        {
            for (var i = 0; i < 100 * 20; i++)
            {
                p[i * 4] = p[(i * 4) + 1] = p[(i * 4) + 2] = 0;
            }
        });
        var etikett = new Etikett();
        Layout.VolleBandbreite(etikett, bild);

        var raster = Renderer.Rastern(MitBild(etikett, bild), 50);

        Assert.True(raster[192, 16 + 30], "Anfang des Etiketts müsste schwarz sein.");
        Assert.False(raster[192, raster.Hoehe - 60], "Ende des Etiketts müsste weiß sein.");
    }

    [Fact]
    public void Volle_Bandbreite_ist_der_Standard() => Assert.True(Einstellungen.Standard.BilderVolleBandbreite);

    private static Etikett MitBild(Etikett etikett, BildElement bild)
    {
        etikett.Elemente.Add(bild);
        return etikett;
    }
}
