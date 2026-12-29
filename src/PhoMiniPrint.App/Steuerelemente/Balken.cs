using System.Windows;
using System.Windows.Media;

namespace PhoMiniPrint.App.Steuerelemente;

/// <summary>Kleine Balkenanzeige 0–100 % für Akku und Verbindungsqualität (FR-020, FR-021).</summary>
public sealed class Balken : FrameworkElement
{
    public static readonly DependencyProperty ProzentProperty = DependencyProperty.Register(
        nameof(Prozent), typeof(int?), typeof(Balken),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Balken()
    {
        Width = 46;
        Height = 8;
        SnapsToDevicePixels = true;
        Farbwelt.Geaendert += (_, _) => InvalidateVisual();
    }

    /// <summary>Wert 0–100; null = unbekannt (leere Spur).</summary>
    public int? Prozent
    {
        get => (int?)GetValue(ProzentProperty);
        set => SetValue(ProzentProperty, value);
    }

    /// <summary>Farbe nach Wert: ab 50 % grün, ab 20 % orange, darunter rot.</summary>
    private Brush FarbeFuer(int prozent) => (Brush)FindResource(prozent >= 50 ? "Erfolg" : prozent >= 20 ? "Warnung" : "Fehler");

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var r = new Rect(RenderSize);
        var radius = r.Height / 2;
        drawingContext.DrawRoundedRectangle((Brush)FindResource("Linie"), null, r, radius, radius);
        if (Prozent is { } p && p > 0)
        {
            var breite = Math.Max(r.Height, r.Width * Math.Clamp(p, 0, 100) / 100.0);
            drawingContext.DrawRoundedRectangle(FarbeFuer(p), null, new Rect(0, 0, breite, r.Height), radius, radius);
        }
    }
}
