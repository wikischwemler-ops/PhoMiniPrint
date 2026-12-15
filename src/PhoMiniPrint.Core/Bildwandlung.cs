namespace PhoMiniPrint.Core;

/// <summary>Wie das Objekt eines Bildes in Druckpunkte umgesetzt wird.</summary>
public enum Rasterverfahren
{
    /// <summary>Fehlerstreuung nach Atkinson: klar, helle Flächen bleiben ruhig.</summary>
    Atkinson,

    /// <summary>Fehlerstreuung nach Floyd–Steinberg: weichere Übergänge.</summary>
    FloydSteinberg,

    /// <summary>Feste Schwelle bei 50 %: für Logos und Grafiken.</summary>
    Grafik,
}

/// <summary>Was mit dem Hintergrund eines Bildes geschieht.</summary>
public enum Hintergrundart
{
    /// <summary>Nicht bedrucken: das Objekt steht frei.</summary>
    Weiss,

    /// <summary>Gleichmäßige Fläche im eingestellten Grauton (feines Raster).</summary>
    Flaeche,

    /// <summary>Hintergrund bleibt sichtbar, abgeschwächt um die eingestellte Stärke.</summary>
    Bild,
}

/// <summary>Einstellungen des Bildkonverters je Bild; alle Regler 0–100.</summary>
public sealed record Bildeinstellungen
{
    /// <summary>Vorlage „Original“: ganzes Bild gleichmäßig gerastert, nichts wird weggeschnitten.</summary>
    public static Bildeinstellungen Original { get; } = new();

    /// <summary>Vorlage „Freigestellt“: Objekt ohne Hintergrund, Tonwerte über das Objekt verteilt.</summary>
    public static Bildeinstellungen Freigestellt { get; } = new() { Erkennung = 45, Kontrast = 55, Ausgleich = 60 };

    /// <summary>Vorlage „Grafik“: reines Schwarz-Weiß für Logos und Strichzeichnungen.</summary>
    public static Bildeinstellungen Grafik { get; } = new() { Verfahren = Rasterverfahren.Grafik };

    /// <summary>Einstellung für neue Bilder.</summary>
    public static Bildeinstellungen Standard => Original;

    /// <summary>Wie viel als Hintergrund erkannt wird (höher = mehr); 0 = nicht trennen, ganzes Bild drucken.</summary>
    public int Erkennung { get; init; }

    /// <summary>Umriss des Objekts als schwarze Linie.</summary>
    public bool Umriss { get; init; } = true;

    /// <summary>Helligkeit des Objekts: 50 = unverändert, höher = dunkler.</summary>
    public int Intensitaet { get; init; } = 50;

    public int Kontrast { get; init; } = 50;

    /// <summary>Anteil des Histogramm-Ausgleichs über das Objekt.</summary>
    public int Ausgleich { get; init; }

    /// <summary>Stärke des Nachschärfens.</summary>
    public int Details { get; init; } = 50;

    public Rasterverfahren Verfahren { get; init; } = Rasterverfahren.Atkinson;

    public Hintergrundart Hintergrund { get; init; } = Hintergrundart.Weiss;

    /// <summary>Grauton (Fläche) bzw. Stärke (Bild) des Hintergrunds.</summary>
    public int HintergrundWert { get; init; } = 15;
}

/// <summary>
/// Bildkonverter: trennt Objekt und Hintergrund, setzt beide getrennt in Graustufen um und rastert
/// sie in Druckpunkte. Arbeitet auf Pixeln in Druckauflösung, ohne WPF, damit er testbar bleibt.
/// </summary>
public static class Bildwandlung
{
    /// <summary>Hellster Ton im Objekt: Lichter behalten so noch einzelne Punkte.</summary>
    public const double ObjektWeiss = 235;

    private static readonly int[] Bayer8 =
    [
        0, 32, 8, 40, 2, 34, 10, 42, 48, 16, 56, 24, 50, 18, 58, 26,
        12, 44, 4, 36, 14, 46, 6, 38, 60, 28, 52, 20, 62, 30, 54, 22,
        3, 35, 11, 43, 1, 33, 9, 41, 51, 19, 59, 27, 49, 17, 57, 25,
        15, 47, 7, 39, 13, 45, 5, 37, 63, 31, 55, 23, 61, 29, 53, 21,
    ];

    /// <summary>
    /// Wandelt ein Bild in Druckpunkte.
    /// </summary>
    /// <param name="pbgra">Pixel im Format Pbgra32 (vormultipliziertes Alpha), zeilenweise.</param>
    /// <returns>Je Pixel true = schwarz. Pixel außerhalb des Bildes (Alpha &lt; 50 %) bleiben weiß.</returns>
    public static bool[] Wandeln(byte[] pbgra, int breite, int hoehe, Bildeinstellungen einstellungen)
    {
        ArgumentNullException.ThrowIfNull(pbgra);
        ArgumentNullException.ThrowIfNull(einstellungen);
        var n = breite * hoehe;
        if (pbgra.Length < n * 4)
        {
            throw new ArgumentException("Zu wenige Pixel für die angegebene Größe.", nameof(pbgra));
        }

        // Farbe über Papierweiß, Bildfläche und Graustufen.
        var rot = new double[n];
        var gruen = new double[n];
        var blau = new double[n];
        var grau = new double[n];
        var innen = new bool[n];
        for (var i = 0; i < n; i++)
        {
            var weiss = 255 - pbgra[(i * 4) + 3];
            blau[i] = pbgra[i * 4] + weiss;
            gruen[i] = pbgra[(i * 4) + 1] + weiss;
            rot[i] = pbgra[(i * 4) + 2] + weiss;
            grau[i] = Helligkeit(rot[i], gruen[i], blau[i]);
            innen[i] = pbgra[(i * 4) + 3] >= 128;
        }

        // Erkennung 0: nichts trennen, das ganze Bild ist das Objekt.
        var objekt = einstellungen.Erkennung == 0
            ? (bool[])innen.Clone()
            : ObjektErkennen(rot, gruen, blau, innen, breite, hoehe, einstellungen.Erkennung);
        var objektGrau = ObjektTonwerte(grau, objekt, breite, hoehe, einstellungen);

        var misch = new double[n];
        var hintergrund = new bool[n];
        for (var i = 0; i < n; i++)
        {
            hintergrund[i] = innen[i] && !objekt[i];
            misch[i] = objekt[i] ? objektGrau[i] : HintergrundTon(grau[i], einstellungen);
        }

        var schwarz = new bool[n];
        Streuen(misch, breite, hoehe, objekt, einstellungen.Verfahren, schwarz);
        switch (einstellungen.Hintergrund)
        {
            case Hintergrundart.Flaeche:
                for (var i = 0; i < n; i++)
                {
                    if (hintergrund[i])
                    {
                        var x = i % breite;
                        var y = i / breite;
                        schwarz[i] = misch[i] < (Bayer8[((y & 7) * 8) + (x & 7)] + 0.5) * 4;
                    }
                }

                break;
            case Hintergrundart.Bild:
                Streuen(misch, breite, hoehe, hintergrund, Rasterverfahren.Atkinson, schwarz);
                break;
        }

        if (einstellungen.Umriss)
        {
            UmrissZeichnen(objekt, hintergrund, objektGrau, breite, hoehe, schwarz);
        }

        return schwarz;
    }

    /// <summary>Helligkeit 0–255 nach ITU-R BT.601.</summary>
    public static double Helligkeit(double rot, double gruen, double blau) =>
        (0.299 * rot) + (0.587 * gruen) + (0.114 * blau);

    /// <summary>
    /// Objekt erkennen: Flutfüllung vom Bildrand aus. Ein Punkt gehört zum Hintergrund, wenn er dem
    /// gleitenden Mittel der Farben auf seinem Weg ähnelt (folgt breiten Verläufen, bremst an weichen
    /// Kanten) und der mittleren Randfarbe nicht zu fern ist. Findet sich kein klares Objekt,
    /// gilt das ganze Bild als Objekt.
    /// </summary>
    public static bool[] ObjektErkennen(double[] rot, double[] gruen, double[] blau, bool[] innen, int breite, int hoehe, int erkennung)
    {
        ArgumentNullException.ThrowIfNull(rot);
        ArgumentNullException.ThrowIfNull(gruen);
        ArgumentNullException.ThrowIfNull(blau);
        ArgumentNullException.ThrowIfNull(innen);
        var n = breite * hoehe;
        var lokal = 4 + (erkennung * 0.35);
        var global = 30 + (erkennung * 2.2);

        // Rand des Bildes: Bildpunkte mit einem Nachbarn außerhalb des Bildes.
        var rand = new List<int>();
        int anzahlInnen = 0;
        for (var i = 0; i < n; i++)
        {
            if (!innen[i])
            {
                continue;
            }

            anzahlInnen++;
            var x = i % breite;
            var y = i / breite;
            if (x == 0 || y == 0 || x == breite - 1 || y == hoehe - 1
                || !innen[i - 1] || !innen[i + 1] || !innen[i - breite] || !innen[i + breite])
            {
                rand.Add(i);
            }
        }

        var objekt = (bool[])innen.Clone();
        if (rand.Count == 0)
        {
            return objekt;
        }

        double rm = 0, gm = 0, bm = 0;
        foreach (var i in rand)
        {
            rm += rot[i];
            gm += gruen[i];
            bm += blau[i];
        }

        rm /= rand.Count;
        gm /= rand.Count;
        bm /= rand.Count;

        double Abstand(int i, double r, double g, double b) =>
            Math.Sqrt(((rot[i] - r) * (rot[i] - r)) + ((gruen[i] - g) * (gruen[i] - g)) + ((blau[i] - b) * (blau[i] - b)));

        var hg = new bool[n];
        var refR = new double[n];
        var refG = new double[n];
        var refB = new double[n];
        var stapel = new Stack<int>();
        foreach (var i in rand)
        {
            if (!hg[i] && Abstand(i, rm, gm, bm) < global)
            {
                hg[i] = true;
                refR[i] = rot[i];
                refG[i] = gruen[i];
                refB[i] = blau[i];
                stapel.Push(i);
            }
        }

        Span<int> nachbarn = stackalloc int[4];
        while (stapel.Count > 0)
        {
            var i = stapel.Pop();
            var x = i % breite;
            var y = i / breite;
            nachbarn[0] = x > 0 ? i - 1 : -1;
            nachbarn[1] = x < breite - 1 ? i + 1 : -1;
            nachbarn[2] = y > 0 ? i - breite : -1;
            nachbarn[3] = y < hoehe - 1 ? i + breite : -1;
            foreach (var j in nachbarn)
            {
                if (j < 0 || hg[j] || !innen[j])
                {
                    continue;
                }

                if (Abstand(j, refR[i], refG[i], refB[i]) < lokal && Abstand(j, rm, gm, bm) < global)
                {
                    hg[j] = true;
                    refR[j] = (0.85 * refR[i]) + (0.15 * rot[j]);
                    refG[j] = (0.85 * refG[i]) + (0.15 * gruen[j]);
                    refB[j] = (0.85 * refB[i]) + (0.15 * blau[j]);
                    stapel.Push(j);
                }
            }
        }

        for (var i = 0; i < n; i++)
        {
            objekt[i] = innen[i] && !hg[i];
        }

        // Kleine Löcher schließen, einzelne Krümel entfernen. Kein „Öffnen“: das würde feine
        // Striche (1–2 Punkte breit) aus dem Objekt löschen.
        objekt = Morph(objekt, innen, breite, hoehe, wachsen: true);
        objekt = Morph(objekt, innen, breite, hoehe, wachsen: false);
        KleineInselnEntfernen(objekt, breite, hoehe, MinInselPunkte);

        // Kein klares Objekt (einfarbiges Bild, reiner Verlauf, nur Reste unter 8 %): ganzes Bild verwenden.
        var anzahlObjekt = objekt.Count(o => o);
        if (anzahlInnen == 0 || anzahlObjekt < anzahlInnen * 0.08)
        {
            return (bool[])innen.Clone();
        }

        return objekt;
    }

    /// <summary>Objektteile mit weniger Punkten gelten als Rauschen des Hintergrunds.</summary>
    public const int MinInselPunkte = 4;

    /// <summary>Entfernt zusammenhängende Objektteile (8er-Nachbarschaft) mit weniger als <paramref name="mindestens"/> Punkten.</summary>
    private static void KleineInselnEntfernen(bool[] maske, int breite, int hoehe, int mindestens)
    {
        var besucht = new bool[maske.Length];
        var teil = new List<int>();
        var stapel = new Stack<int>();
        for (var start = 0; start < maske.Length; start++)
        {
            if (!maske[start] || besucht[start])
            {
                continue;
            }

            teil.Clear();
            besucht[start] = true;
            stapel.Push(start);
            while (stapel.Count > 0)
            {
                var i = stapel.Pop();
                teil.Add(i);
                var x = i % breite;
                var y = i / breite;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var xx = x + dx;
                        var yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= breite || yy >= hoehe)
                        {
                            continue;
                        }

                        var j = (yy * breite) + xx;
                        if (maske[j] && !besucht[j])
                        {
                            besucht[j] = true;
                            stapel.Push(j);
                        }
                    }
                }
            }

            if (teil.Count < mindestens)
            {
                foreach (var i in teil)
                {
                    maske[i] = false;
                }
            }
        }
    }

    private static bool[] Morph(bool[] maske, bool[] innen, int breite, int hoehe, bool wachsen)
    {
        var ergebnis = new bool[maske.Length];
        for (var y = 0; y < hoehe; y++)
        {
            for (var x = 0; x < breite; x++)
            {
                var i = (y * breite) + x;
                if (!innen[i])
                {
                    continue;
                }

                var wert = !wachsen;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var xx = Math.Clamp(x + dx, 0, breite - 1);
                        var yy = Math.Clamp(y + dy, 0, hoehe - 1);
                        var j = (yy * breite) + xx;
                        var q = innen[j] ? maske[j] : maske[i];
                        wert = wachsen ? wert || q : wert && q;
                    }
                }

                ergebnis[i] = wert;
            }
        }

        return ergebnis;
    }

    /// <summary>
    /// Tonwerte des Objekts: linear zwischen Schwarz- und Weißpunkt des Objekts gestreckt und per
    /// Histogramm-Ausgleich verteilt (gemischt nach „Ausgleich“), nachgeschärft, dann Tonkurve.
    /// Ist das Objekt fast einfarbig, bleibt sein Ton unverändert (Schwarz bleibt Schwarz).
    /// </summary>
    public static double[] ObjektTonwerte(double[] grau, bool[] objekt, int breite, int hoehe, Bildeinstellungen einstellungen)
    {
        ArgumentNullException.ThrowIfNull(grau);
        ArgumentNullException.ThrowIfNull(objekt);
        ArgumentNullException.ThrowIfNull(einstellungen);
        var n = grau.Length;
        var histogramm = new double[256];
        var anzahl = 0;
        for (var i = 0; i < n; i++)
        {
            if (objekt[i])
            {
                histogramm[Stufe(grau[i])]++;
                anzahl++;
            }
        }

        var (lo, hi) = Grenzen(histogramm, anzahl);
        var ergebnis = new double[n];
        if (hi - lo < 10)
        {
            Array.Copy(grau, ergebnis, n);
        }
        else
        {
            var kumuliert = new double[256];
            kumuliert[0] = histogramm[0];
            for (var s = 1; s < 256; s++)
            {
                kumuliert[s] = kumuliert[s - 1] + histogramm[s];
            }

            var aus = einstellungen.Ausgleich / 100.0;
            for (var i = 0; i < n; i++)
            {
                var linear = Math.Clamp((grau[i] - lo) / (hi - lo), 0, 1);
                var ausgeglichen = kumuliert[Stufe(grau[i])] / anzahl;
                ergebnis[i] = (((1 - aus) * linear) + (aus * ausgeglichen)) * ObjektWeiss;

                // Ganzes Bild: Weiß bleibt Papierweiß, sonst bekämen helle Seiten verstreute Punkte.
                if (einstellungen.Erkennung == 0 && linear >= 1)
                {
                    ergebnis[i] = 255;
                }
            }

            Schaerfen(ergebnis, objekt, breite, hoehe, einstellungen.Details / 40.0);
        }

        for (var i = 0; i < n; i++)
        {
            ergebnis[i] = Tonkurve(ergebnis[i], einstellungen.Intensitaet, einstellungen.Kontrast);
        }

        return ergebnis;
    }

    /// <summary>Schwarz- und Weißpunkt: 1 % der Punkte dürfen jeweils darüber hinaus liegen.</summary>
    private static (int Lo, int Hi) Grenzen(double[] histogramm, int anzahl)
    {
        if (anzahl < 20)
        {
            return (0, 255);
        }

        int lo = 0, hi = 255;
        double summe = 0;
        for (var s = 0; s < 256; s++)
        {
            summe += histogramm[s];
            if (summe > anzahl * 0.01)
            {
                lo = s;
                break;
            }
        }

        summe = 0;
        for (var s = 255; s >= 0; s--)
        {
            summe += histogramm[s];
            if (summe > anzahl * 0.01)
            {
                hi = s;
                break;
            }
        }

        return (lo, hi);
    }

    /// <summary>Unscharf maskieren (Radius 2 Punkte, nur innerhalb des Objekts).</summary>
    private static void Schaerfen(double[] werte, bool[] objekt, int breite, int hoehe, double staerke)
    {
        if (staerke <= 0)
        {
            return;
        }

        var quelle = (double[])werte.Clone();
        for (var y = 0; y < hoehe; y++)
        {
            for (var x = 0; x < breite; x++)
            {
                var i = (y * breite) + x;
                if (!objekt[i])
                {
                    continue;
                }

                double summe = 0, gewichte = 0;
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        var xx = x + dx;
                        var yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= breite || yy >= hoehe || !objekt[(yy * breite) + xx])
                        {
                            continue;
                        }

                        var g = (3 - Math.Abs(dx)) * (3 - Math.Abs(dy));
                        summe += quelle[(yy * breite) + xx] * g;
                        gewichte += g;
                    }
                }

                werte[i] = quelle[i] + (staerke * (quelle[i] - (summe / gewichte)));
            }
        }
    }

    /// <summary>Intensität als Gamma 0,25–4 (50 = 1), Kontrast als Streckung um die Mitte.</summary>
    public static double Tonkurve(double wert, int intensitaet, int kontrast)
    {
        var gamma = Math.Pow(2, (intensitaet - 50) / 25.0);
        var k = Math.Pow(2, (kontrast - 50) / 25.0);
        var v = Math.Pow(Math.Clamp(wert, 0, 255) / 255.0, gamma);
        v = ((v - 0.5) * k) + 0.5;
        return Math.Clamp(v * 255, 0, 255);
    }

    private static double HintergrundTon(double grau, Bildeinstellungen einstellungen) => einstellungen.Hintergrund switch
    {
        Hintergrundart.Flaeche => 255 * (1 - (einstellungen.HintergrundWert / 100.0)),
        Hintergrundart.Bild => 255 - ((255 - grau) * einstellungen.HintergrundWert / 100.0),
        _ => 255,
    };

    /// <summary>
    /// Fehlerstreuung nur innerhalb eines Bereichs; Zeilen abwechselnd von links und rechts
    /// (Schlangenlinie), das vermeidet wurmartige Muster.
    /// </summary>
    public static void Streuen(double[] grau, int breite, int hoehe, bool[] bereich, Rasterverfahren verfahren, bool[] schwarz)
    {
        ArgumentNullException.ThrowIfNull(grau);
        ArgumentNullException.ThrowIfNull(bereich);
        ArgumentNullException.ThrowIfNull(schwarz);
        (int Dx, int Dy, double Anteil)[] muster = verfahren == Rasterverfahren.FloydSteinberg
            ? [(1, 0, 7 / 16.0), (-1, 1, 3 / 16.0), (0, 1, 5 / 16.0), (1, 1, 1 / 16.0)]
            : [(1, 0, 1 / 8.0), (2, 0, 1 / 8.0), (-1, 1, 1 / 8.0), (0, 1, 1 / 8.0), (1, 1, 1 / 8.0), (0, 2, 1 / 8.0)];
        var f = (double[])grau.Clone();
        for (var y = 0; y < hoehe; y++)
        {
            var rueckwaerts = (y & 1) == 1;
            for (var s = 0; s < breite; s++)
            {
                var x = rueckwaerts ? breite - 1 - s : s;
                var i = (y * breite) + x;
                if (!bereich[i])
                {
                    continue;
                }

                schwarz[i] = f[i] < 128;
                if (verfahren == Rasterverfahren.Grafik)
                {
                    continue;
                }

                var fehler = f[i] - (schwarz[i] ? 0 : 255);
                foreach (var (dx, dy, anteil) in muster)
                {
                    var xx = rueckwaerts ? x - dx : x + dx;
                    var yy = y + dy;
                    if (xx >= 0 && xx < breite && yy < hoehe && bereich[(yy * breite) + xx])
                    {
                        f[(yy * breite) + xx] += fehler * anteil;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Objektpunkte, die an Hintergrund innerhalb des Bildes grenzen, werden schwarz – aber nur dort,
    /// wo das Objekt innen hell ist (z. B. Gesicht vor hellem Grund). Dunkle Striche und Schrift
    /// brauchen keinen Umriss; er würde sie nur fetter und doppelt aussehen lassen.
    /// </summary>
    private static void UmrissZeichnen(bool[] objekt, bool[] hintergrund, double[] objektGrau, int breite, int hoehe, bool[] schwarz)
    {
        for (var y = 0; y < hoehe; y++)
        {
            for (var x = 0; x < breite; x++)
            {
                var i = (y * breite) + x;
                if (!objekt[i]
                    || !((x > 0 && hintergrund[i - 1]) || (x < breite - 1 && hintergrund[i + 1])
                         || (y > 0 && hintergrund[i - breite]) || (y < hoehe - 1 && hintergrund[i + breite])))
                {
                    continue;
                }

                double summe = 0;
                var anzahl = 0;
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        var xx = x + dx;
                        var yy = y + dy;
                        if (xx >= 0 && yy >= 0 && xx < breite && yy < hoehe && objekt[(yy * breite) + xx])
                        {
                            summe += objektGrau[(yy * breite) + xx];
                            anzahl++;
                        }
                    }
                }

                if (anzahl >= 6 && summe / anzahl > UmrissAbHelligkeit)
                {
                    schwarz[i] = true;
                }
            }
        }
    }

    /// <summary>Umriss nur, wo das Objekt am Rand im Mittel heller als dieser Ton ist.</summary>
    public const double UmrissAbHelligkeit = 140;

    private static int Stufe(double wert) => Math.Clamp((int)wert, 0, 255);
}
