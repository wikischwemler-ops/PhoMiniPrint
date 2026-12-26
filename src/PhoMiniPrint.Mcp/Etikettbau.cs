using PhoMiniPrint.Core;

namespace PhoMiniPrint.Mcp;

/// <summary>Was auf das Etikett soll, so wie es eine KI beschreibt.</summary>
public sealed record Etikettwunsch
{
    public string? Text { get; init; }
    public string? Bild { get; init; }

    /// <summary>Null: so lang wie nötig.</summary>
    public double? LaengeMm { get; init; }

    /// <summary>Null: passend zum Etikett.</summary>
    public double? SchriftgroessePt { get; init; }

    public string Schriftart { get; init; } = "Segoe UI";
    public bool Fett { get; init; }
    public Textausrichtung Ausrichtung { get; init; } = Textausrichtung.Mittig;

    /// <summary>Text quer zum Band (Etikett im Hochformat) statt entlang des Bandes.</summary>
    public bool Hochformat { get; init; }

    public Bildeinstellungen Bildvorlage { get; init; } = Bildeinstellungen.Standard;
}

/// <summary>Setzt aus einem Wunsch ein druckbares Etikett zusammen; Regeln wie in der Oberfläche.</summary>
public static class Etikettbau
{
    /// <summary>Längstes Etikett: schützt die Papierrolle vor einem Irrtum der KI.</summary>
    public const double MaxLaengeMm = 500;

    /// <summary>Schriftgröße, wenn weder Größe noch Länge vorgegeben sind.</summary>
    public const double StandardgroessePt = 28;

    /// <summary>Abstand zwischen Bild und Text.</summary>
    private const double AbstandMm = 2;

    public static Etikett Bauen(Etikettwunsch wunsch, Raender raender)
    {
        ArgumentNullException.ThrowIfNull(wunsch);
        var etikett = new Etikett { Raender = raender, Laenge = wunsch.LaengeMm ?? MaxLaengeMm };
        if (wunsch.LaengeMm is not null && etikett.Druckbereich.Breite < Bearbeitung.MindestgroesseMm)
        {
            throw new WerkzeugFehler($"Bei {wunsch.LaengeMm} mm Länge bleibt neben den Rändern kein Platz.");
        }

        var text = string.IsNullOrWhiteSpace(wunsch.Text) ? null : new TextElement
        {
            Text = wunsch.Text.ReplaceLineEndings("\n").Trim('\n'),
            Schriftart = wunsch.Schriftart,
            GroessePt = wunsch.SchriftgroessePt ?? StandardgroessePt,
            Fett = wunsch.Fett,
            Ausrichtung = wunsch.Ausrichtung,
            Drehung = wunsch.Hochformat ? Drehung.Grad270 : Drehung.Grad0,
        };
        var bild = wunsch.Bild is null ? null : new BildElement(Bildlader.Laden(wunsch.Bild)) { Wandlung = wunsch.Bildvorlage };
        switch (bild, text)
        {
            case (null, null):
                throw new WerkzeugFehler("Bitte text oder bild angeben.");
            case ({ }, { }) when wunsch.Hochformat:
                throw new WerkzeugFehler("Hochformat geht nur mit Text oder Bild allein.");
            case ({ }, null) when wunsch.LaengeMm is null:
                Layout.VolleBandbreite(etikett, bild);
                break;
            case ({ }, null):
                bild.Drehung = wunsch.Hochformat ? Drehung.Grad270 : Drehung.Grad0;
                Layout.MaximalEinpassen(etikett, bild);
                break;
            case (null, { }):
                TextSetzen(etikett, text, wunsch, etikett.Raender.Links);
                break;
            case ({ }, { }):
                // Das Bild links in voller Höhe, höchstens die halbe Länge; der Text daneben.
                Layout.MaximalEinpassen(etikett, bild);
                var halb = etikett.Druckbereich.Breite / 2;
                if (wunsch.LaengeMm is not null && bild.Breite > halb)
                {
                    bild.Hoehe = Layout.AufPunktRunden(bild.Hoehe * halb / bild.Breite);
                    bild.Breite = Layout.AufPunktRunden(halb);
                }

                Bearbeitung.Verschieben(bild, 0, (Etikett.BandhoeheMm - bild.Hoehe) / 2, etikett);
                TextSetzen(etikett, text, wunsch, bild.Rechts + AbstandMm);
                break;
        }

        etikett.Elemente.AddRange(new Element?[] { bild, text }.OfType<Element>());
        if (etikett.Laenge > MaxLaengeMm)
        {
            throw new WerkzeugFehler($"Das Etikett würde {etikett.Laenge:0} mm lang, höchstens {MaxLaengeMm:0} mm sind erlaubt. Bitte laenge_mm vorgeben.");
        }

        var fehler = Layout.Pruefen(etikett);
        return fehler.Count == 0 ? etikett : throw new WerkzeugFehler(string.Join(" ", fehler));
    }

    /// <summary>
    /// Setzt den Text mittig in den Platz ab <paramref name="links"/>. Zu großer Text wird verkleinert;
    /// ohne vorgegebene Schriftgröße füllt er den Platz eines Etiketts mit fester Länge.
    /// </summary>
    private static void TextSetzen(Etikett etikett, TextElement text, Etikettwunsch wunsch, double links)
    {
        Renderer.TextBemessen(text);
        var (x, y, breite, hoehe) = etikett.Druckbereich;
        breite -= links - x;
        var faktor = Math.Min(breite / text.Breite, hoehe / text.Hoehe);
        var fuellen = wunsch.SchriftgroessePt is null && wunsch.LaengeMm is not null;
        if (faktor < 1 || fuellen)
        {
            text.Breite = Math.Max(Layout.PunktMm, Math.Floor(text.Breite * faktor / Layout.PunktMm) * Layout.PunktMm);
            text.Hoehe = Math.Max(Layout.PunktMm, Math.Floor(text.Hoehe * faktor / Layout.PunktMm) * Layout.PunktMm);
            Renderer.SchriftgroesseAusKasten(text);
        }

        if (wunsch.LaengeMm is null)
        {
            etikett.Laenge = links + text.Breite + etikett.Raender.Rechts;
            breite = text.Breite;
        }

        text.X = Layout.AufPunktRunden(links + ((breite - text.Breite) / 2));
        text.Y = Layout.AufPunktRunden(y + ((hoehe - text.Hoehe) / 2));
    }
}
