using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhoMiniPrint.Printer;

namespace PhoMiniPrint.Core;

/// <summary>
/// Rendert ein Etikett in Druckerpunkte (F-08). Dieselbe Zeichenroutine dient später der Bandansicht,
/// damit Ansicht und Ausdruck übereinstimmen (ARCHITECTURE V-04).
/// </summary>
public static class Renderer
{
    /// <summary>
    /// Letztes Rasterergebnis je Bild: Verschieben von Text oder der Regler „Stärke für Schwarz“
    /// wandeln die Bilder nicht neu um. Hängt am Bildelement und verschwindet mit ihm.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BildElement, BildErgebnis> Zwischenspeicher = new();

    private sealed record BildSchluessel(BitmapSource Quelle, double X, double Y, double Breite, double Hoehe, Drehung Drehung, double Fx, double Fy, Bildeinstellungen Wandlung);

    private sealed record BildErgebnis(BildSchluessel Schluessel, bool[] Schwarz);

    /// <summary>Millimeter je typografischem Punkt.</summary>
    public const double MmProPt = 25.4 / 72.0;

    /// <summary>
    /// Erzeugt das Rasterbild für den T02: 384 Punkte quer zum Band, eine Zeile je 1/8 mm Länge.
    /// Ausrichtung (gemessen in M1): Zeile 0 = Anfang des Etiketts; Spalte 0 = untere Bandkante
    /// in der Bandansicht. Dadurch erscheint der Ausdruck seitenrichtig, wenn der Anfang links liegt.
    /// </summary>
    /// <param name="staerkeSchwarzProzent">Regler „Stärke für Schwarz“ 0–100 % (FR-007).</param>
    public static Rasterbild Rastern(Etikett etikett, int staerkeSchwarzProzent, Kalibrierung? kalibrierung = null)
    {
        ArgumentNullException.ThrowIfNull(etikett);
        ArgumentOutOfRangeException.ThrowIfLessThan(staerkeSchwarzProzent, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(staerkeSchwarzProzent, 100);
        kalibrierung ??= Kalibrierung.Keine;

        return StaAusfuehren(() =>
        {
            var zeilen = Math.Max(1, Layout.MmZuPunkten(etikett.Laenge, kalibrierung.FaktorLaenge));
            var spalten = T02Geraet.DruckbreitePunkte;
            var fx = T02Geraet.PunkteProMm * kalibrierung.FaktorLaenge;
            var fy = T02Geraet.PunkteProMm * kalibrierung.FaktorHoehe;
            var raster = new Rasterbild(spalten, zeilen);

            // Bitmap: x = Länge, y = bedruckbare Höhe. Rasterspalte = spalten − 1 − y.
            void Setzen(int x, int y) => raster[spalten - 1 - y, x] = true;

            // Text: scharf über die Schwelle „Stärke für Schwarz“.
            var texte = etikett.Elemente.OfType<TextElement>().ToList();
            if (texte.Count > 0)
            {
                var pixel = EbeneRendern(zeilen, spalten, 0, 0, fx, fy, texte);
                var schwelle = 255.0 * staerkeSchwarzProzent / 100.0;
                for (var y = 0; y < spalten; y++)
                {
                    for (var x = 0; x < zeilen; x++)
                    {
                        var i = ((y * zeilen) + x) * 4;
                        var weiss = 255 - pixel[i + 3];
                        if (IstSchwarz((byte)(pixel[i + 2] + weiss), (byte)(pixel[i + 1] + weiss), (byte)(pixel[i] + weiss), schwelle))
                        {
                            Setzen(x, y);
                        }
                    }
                }
            }

            // Bilder: jedes in seinem Ausschnitt, mit eigenem Bildkonverter (Objekt/Hintergrund, Rastern).
            foreach (var bild in etikett.Elemente.OfType<BildElement>())
            {
                var x0 = Math.Clamp((int)Math.Floor(bild.X * fx), 0, zeilen);
                var x1 = Math.Clamp((int)Math.Ceiling(bild.Rechts * fx), 0, zeilen);
                var y0 = Math.Clamp((int)Math.Floor((bild.Y - Etikett.UnbedruckbarMm) * fy), 0, spalten);
                var y1 = Math.Clamp((int)Math.Ceiling((bild.Unten - Etikett.UnbedruckbarMm) * fy), 0, spalten);
                if (x1 <= x0 || y1 <= y0)
                {
                    continue;
                }

                var b = x1 - x0;
                var h = y1 - y0;
                var schluessel = new BildSchluessel(bild.Quelle, bild.X, bild.Y, bild.Breite, bild.Hoehe, bild.Drehung, fx, fy, bild.Wandlung);
                bool[] schwarz;
                if (Zwischenspeicher.TryGetValue(bild, out var gespeichert) && gespeichert.Schluessel == schluessel)
                {
                    schwarz = gespeichert.Schwarz;
                }
                else
                {
                    schwarz = Bildwandlung.Wandeln(EbeneRendern(b, h, x0, y0, fx, fy, [bild]), b, h, bild.Wandlung);
                    Zwischenspeicher.AddOrUpdate(bild, new BildErgebnis(schluessel, schwarz));
                }

                for (var y = 0; y < h; y++)
                {
                    for (var x = 0; x < b; x++)
                    {
                        if (schwarz[(y * b) + x])
                        {
                            Setzen(x0 + x, y0 + y);
                        }
                    }
                }
            }

            return raster;
        });
    }

    /// <summary>
    /// Rendert Elemente in einen Ausschnitt der Druck-Bitmap (Pbgra32, transparenter Grund).
    /// Bilder werden hochwertig verkleinert, damit Fotos vor dem Rastern nicht flimmern.
    /// </summary>
    private static byte[] EbeneRendern(int breite, int hoehe, int x0, int y0, double fx, double fy, IEnumerable<Element> elemente)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-x0, -y0));
            dc.PushTransform(new ScaleTransform(fx, fy));
            dc.PushTransform(new TranslateTransform(0, -Etikett.UnbedruckbarMm));
            ElementeZeichnen(dc, elemente);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        var bitmap = new RenderTargetBitmap(breite, hoehe, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixel = new byte[breite * hoehe * 4];
        bitmap.CopyPixels(pixel, breite * 4, 0);
        return pixel;
    }

    /// <summary>Helligkeit 0–255 (ITU-R BT.601); schwarz, wenn dunkler als die Schwelle.</summary>
    public static bool IstSchwarz(byte rot, byte gruen, byte blau, double schwelle) =>
        ((0.299 * rot) + (0.587 * gruen) + (0.114 * blau)) < schwelle;

    /// <summary>Zeichnet alle Elemente im Etikett-Raum (mm). Wird auch für die Bandansicht verwendet.</summary>
    public static void Zeichnen(DrawingContext dc, Etikett etikett)
    {
        ArgumentNullException.ThrowIfNull(dc);
        ArgumentNullException.ThrowIfNull(etikett);
        ElementeZeichnen(dc, etikett.Elemente);
    }

    private static void ElementeZeichnen(DrawingContext dc, IEnumerable<Element> elemente)
    {
        foreach (var element in elemente)
        {
            // Lokales Kästchen vor der Drehung; bei 90°/270° sind Breite und Höhe vertauscht.
            var quer = element.Drehung is Drehung.Grad90 or Drehung.Grad270;
            var b0 = quer ? element.Hoehe : element.Breite;
            var h0 = quer ? element.Breite : element.Hoehe;

            dc.PushTransform(new TranslateTransform(element.X + (element.Breite / 2), element.Y + (element.Hoehe / 2)));
            dc.PushTransform(new RotateTransform((int)element.Drehung));
            var kasten = new Rect(-b0 / 2, -h0 / 2, b0, h0);

            switch (element)
            {
                case BildElement bild:
                    dc.DrawImage(bild.Quelle, kasten);
                    break;
                case TextElement text when !string.IsNullOrEmpty(text.Text):
                    TextInKastenZeichnen(dc, text, kasten);
                    break;
            }

            dc.Pop();
            dc.Pop();
        }
    }

    /// <summary>
    /// Zeichnet den Text in natürlicher Größe und skaliert ihn gleichmäßig in seinen Kasten.
    /// So stimmen Anfasser, Ansicht und Druck überein, auch nachdem der Kasten mit der Maus verändert wurde.
    /// </summary>
    private static void TextInKastenZeichnen(DrawingContext dc, TextElement text, Rect kasten)
    {
        var ft = TextFormatieren(text);
        var natB = Math.Max(ft.WidthIncludingTrailingWhitespace, 1e-6);
        var natH = Math.Max(ft.Height, 1e-6);
        var s = Math.Min(kasten.Width / natB, kasten.Height / natH);
        var dx = (kasten.Width - (natB * s)) / 2;
        var dy = (kasten.Height - (natH * s)) / 2;
        dc.PushTransform(new TranslateTransform(kasten.X + dx, kasten.Y + dy));
        dc.PushTransform(new ScaleTransform(s, s));
        dc.DrawText(ft, new Point(0, 0));
        dc.Pop();
        dc.Pop();
    }

    /// <summary>
    /// Übernimmt die Größe des Kastens in die Schriftgröße (nach Ziehen an einer Ecke oder Einpassen),
    /// damit der Dialog die tatsächliche Größe in pt zeigt.
    /// </summary>
    public static void SchriftgroesseAusKasten(TextElement text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrEmpty(text.Text) || text.Breite <= 0 || text.Hoehe <= 0)
        {
            return;
        }

        StaAusfuehren(() =>
        {
            var ft = TextFormatieren(text);
            var quer = text.Drehung is Drehung.Grad90 or Drehung.Grad270;
            var b0 = quer ? text.Hoehe : text.Breite;
            var h0 = quer ? text.Breite : text.Hoehe;
            var s = Math.Min(b0 / ft.WidthIncludingTrailingWhitespace, h0 / ft.Height);
            text.GroessePt = Math.Round(text.GroessePt * s, 1);
            return 0;
        });
    }

    /// <summary>Bemisst einen Text und setzt Breite/Höhe des Elements (in mm, auf Druckerpunkte gerundet).</summary>
    public static void TextBemessen(TextElement text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StaAusfuehren(() =>
        {
            var ft = TextFormatieren(text);
            // Aufrunden: eine minimal zu schmale Breite würde beim Zeichnen einen Zeilenumbruch auslösen.
            var b = Layout.AufPunktAufrunden(Math.Max(Layout.PunktMm, ft.WidthIncludingTrailingWhitespace));
            var h = Layout.AufPunktAufrunden(Math.Max(Layout.PunktMm, ft.Height));
            var quer = text.Drehung is Drehung.Grad90 or Drehung.Grad270;
            text.Breite = quer ? h : b;
            text.Hoehe = quer ? b : h;
            return 0;
        });
    }

    /// <summary>Formatiert den Text in natürlicher Größe; Zeilen nur an Zeilenumbrüchen, Ausrichtung je Zeile.</summary>
    private static FormattedText TextFormatieren(TextElement text)
    {
        var typeface = new Typeface(
            new FontFamily(text.Schriftart),
            FontStyles.Normal,
            text.Fett ? FontWeights.Bold : FontWeights.Normal,
            FontStretches.Normal);
        var ft = new FormattedText(
            text.Text,
            CultureInfo.GetCultureInfo("de-DE"),
            FlowDirection.LeftToRight,
            typeface,
            text.GroessePt * MmProPt,
            Brushes.Black,
            1.0)
        {
            TextAlignment = text.Ausrichtung switch
            {
                Textausrichtung.Mittig => TextAlignment.Center,
                Textausrichtung.Rechts => TextAlignment.Right,
                _ => TextAlignment.Left,
            },
        };
        if (text.Ausrichtung != Textausrichtung.Links)
        {
            // Ausrichtung wirkt nur mit fester Breite: breiteste Zeile plus Spielraum gegen Umbruch.
            ft.MaxTextWidth = ft.WidthIncludingTrailingWhitespace + 1e-3;
        }

        return ft;
    }

    /// <summary>WPF-Grafik braucht einen STA-Thread; außerhalb der Oberfläche wird einer gestartet.</summary>
    private static T StaAusfuehren<T>(Func<T> arbeit)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return arbeit();
        }

        T? ergebnis = default;
        Exception? fehler = null;
        var thread = new Thread(() =>
        {
            try
            {
                ergebnis = arbeit();
            }
            catch (Exception ex)
            {
                fehler = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fehler is not null)
        {
            throw new InvalidOperationException("Rendern fehlgeschlagen.", fehler);
        }

        return ergebnis!;
    }
}
