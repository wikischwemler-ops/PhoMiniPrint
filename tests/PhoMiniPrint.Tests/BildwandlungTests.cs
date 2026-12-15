using PhoMiniPrint.Core;

namespace PhoMiniPrint.Tests;

public class BildwandlungTests
{
    private const int B = 80;
    private const int H = 60;

    /// <summary>Bild in Pbgra32 (voll deckend) aus einer Grau-Funktion.</summary>
    private static byte[] Bild(Func<int, int, byte> grau)
    {
        var p = new byte[B * H * 4];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < B; x++)
            {
                var i = ((y * B) + x) * 4;
                var g = grau(x, y);
                p[i] = g;
                p[i + 1] = g;
                p[i + 2] = g;
                p[i + 3] = 255;
            }
        }

        return p;
    }

    private static bool InScheibe(int x, int y) => ((x - 40) * (x - 40)) + ((y - 30) * (y - 30)) < 18 * 18;

    private static int Zaehlen(bool[] s, Func<int, int, bool> wo)
    {
        var n = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] && wo(i % B, i / B))
            {
                n++;
            }
        }

        return n;
    }

    [Fact]
    public void Schwarz_bleibt_voll_und_Weiss_bleibt_leer()
    {
        Assert.Equal(B * H, Bildwandlung.Wandeln(Bild((_, _) => 0), B, H, Bildeinstellungen.Standard).Count(s => s));
        Assert.Equal(0, Bildwandlung.Wandeln(Bild((_, _) => 255), B, H, Bildeinstellungen.Standard).Count(s => s));
    }

    [Fact]
    public void Transparente_Flaechen_bleiben_weiss()
    {
        var p = Bild((_, _) => 0);
        for (var i = 3; i < p.Length; i += 4)
        {
            p[i] = 0;
            p[i - 1] = p[i - 2] = p[i - 3] = 0;
        }

        Assert.DoesNotContain(true, Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Standard));
    }

    [Fact]
    public void Hintergrund_wird_erkannt_und_bleibt_weiss()
    {
        var p = Bild((x, y) => InScheibe(x, y) ? (byte)110 : (byte)235);

        var s = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt);

        Assert.Equal(0, Zaehlen(s, (x, y) => !InScheibe(x, y) && !InScheibe(x - 2, y) && !InScheibe(x + 2, y) && !InScheibe(x, y - 2) && !InScheibe(x, y + 2)));
        Assert.True(Zaehlen(s, InScheibe) > 200);
    }

    [Fact]
    public void Flaechiger_Hintergrund_hat_den_eingestellten_Ton()
    {
        var p = Bild((x, y) => InScheibe(x, y) ? (byte)60 : (byte)240);
        var e = Bildeinstellungen.Freigestellt with { Hintergrund = Hintergrundart.Flaeche, HintergrundWert = 25, Umriss = false };

        var s = Bildwandlung.Wandeln(p, B, H, e);

        var aussen = Zaehlen(s, (x, y) => x < 15);
        Assert.InRange(aussen, 15 * H * 0.2, 15 * H * 0.3);
    }

    [Fact]
    public void Umriss_zeichnet_den_Rand_des_Objekts()
    {
        // Sehr helles Objekt: ohne Umriss kaum Punkte, mit Umriss ein geschlossener Ring.
        var p = Bild((x, y) => InScheibe(x, y) ? (byte)200 : (byte)250);
        var ohne = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt with { Umriss = false, Intensitaet = 0 });
        var mit = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt with { Intensitaet = 0 });

        Assert.True(mit.Count(v => v) > ohne.Count(v => v) + 80);
        Assert.True(mit[(30 * B) + 22] || mit[(30 * B) + 23], "Linker Rand der Scheibe fehlt.");
    }

    [Fact]
    public void Verlauf_im_Objekt_bleibt_als_Verlauf_erhalten()
    {
        // Objekt = Verlauf (über das ganze Bild, kein einheitlicher Rand): links dunkel, rechts hell.
        var p = Bild((x, _) => (byte)(40 + (x * 2)));

        var s = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt);

        var links = Zaehlen(s, (x, _) => x < 20);
        var mitte = Zaehlen(s, (x, _) => x is >= 30 and < 50);
        var rechts = Zaehlen(s, (x, _) => x >= 60);
        Assert.True(links > mitte && mitte > rechts, $"{links} / {mitte} / {rechts}");
        Assert.True(rechts > 0, "Die hellsten Töne verlieren jede Zeichnung.");
    }

    [Fact]
    public void Intensitaet_macht_das_Objekt_dunkler()
    {
        var p = Bild((x, _) => (byte)(40 + (x * 2)));

        var hell = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt with { Intensitaet = 30 }).Count(v => v);
        var dunkel = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt with { Intensitaet = 70 }).Count(v => v);

        Assert.True(dunkel > hell * 1.2, $"{hell} → {dunkel}");
    }

    [Fact]
    public void Duenne_Linien_bleiben_erhalten()
    {
        // Feine Striche (1 und 2 Punkte breit) neben einer großen Fläche, wie bei kleinen Logos oder Schrift.
        var p = Bild((x, y) =>
            InScheibe(x, y) ? (byte)40
            : x == 5 && y is > 5 and < 55 ? (byte)30
            : x is 10 or 11 && y is > 5 and < 55 ? (byte)30
            : y == 57 && x is > 20 and < 60 ? (byte)30
            : (byte)240);

        var s = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt);

        Assert.True(Zaehlen(s, (x, y) => x == 5 && y is > 5 and < 55) >= 45, "1-Punkt-Strich senkrecht fehlt.");
        Assert.True(Zaehlen(s, (x, y) => x is 10 or 11 && y is > 5 and < 55) >= 90, "2-Punkt-Strich fehlt.");
        Assert.True(Zaehlen(s, (x, y) => y == 57 && x is > 20 and < 60) >= 35, "1-Punkt-Strich waagerecht fehlt.");
    }

    [Fact]
    public void Grafik_ist_eine_feste_Schwelle()
    {
        var grau = Enumerable.Range(0, 10).Select(i => i * 28.0).ToArray();
        var s = new bool[10];

        Bildwandlung.Streuen(grau, 10, 1, Enumerable.Repeat(true, 10).ToArray(), Rasterverfahren.Grafik, s);

        Assert.Equal([true, true, true, true, true, false, false, false, false, false], s);
    }

    [Fact]
    public void Tonkurve_ist_in_der_Mitte_neutral()
    {
        Assert.Equal(100, Bildwandlung.Tonkurve(100, 50, 50), 6);
        Assert.True(Bildwandlung.Tonkurve(100, 80, 50) < 100);
        Assert.True(Bildwandlung.Tonkurve(100, 20, 50) > 100);
    }

    [Fact]
    public void Original_schneidet_keinen_Hintergrund_weg()
    {
        // Grauer Kopfbereich bis zum Bildrand, darunter weiße Seite mit dunkler Scheibe (wie ein Screenshot).
        var p = Bild((x, y) => y < 10 ? (byte)190 : InScheibe(x, y) ? (byte)40 : (byte)255);

        var s = Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Original);

        Assert.InRange(Zaehlen(s, (_, y) => y < 9), 9 * B * 0.1, 9 * B * 0.45);
        Assert.Equal(0, Zaehlen(s, (x, y) => y > 50 && !InScheibe(x, y)));
        Assert.Equal(0, Zaehlen(Bildwandlung.Wandeln(p, B, H, Bildeinstellungen.Freigestellt), (_, y) => y < 9));
    }

    [Fact]
    public void Neue_Bilder_verwenden_die_Vorlage_Original() =>
        Assert.Equal(Bildeinstellungen.Original, Bildeinstellungen.Standard);
}
