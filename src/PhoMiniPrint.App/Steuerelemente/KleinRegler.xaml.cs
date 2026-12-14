using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace PhoMiniPrint.App.Steuerelemente;

/// <summary>Kompakter Regler 0–100 % mit Titel und Zahl (Bildkonverter).</summary>
public partial class KleinRegler : UserControl
{
    private bool _intern;

    public KleinRegler()
    {
        InitializeComponent();
    }

    /// <summary>Wert wurde vom Benutzer geändert.</summary>
    public event EventHandler? WertGeaendert;

    public string Titel
    {
        get => TitelText.Text;
        set => TitelText.Text = value;
    }

    /// <summary>Setzt den Wert ohne <see cref="WertGeaendert"/> auszulösen.</summary>
    public int Wert
    {
        get => (int)Math.Round(Regler.Value);
        set
        {
            _intern = true;
            Regler.Value = Math.Clamp(value, 0, 100);
            _intern = false;
            ZahlAnzeigen();
        }
    }

    private void Regler_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        ZahlAnzeigen();
        if (!_intern)
        {
            WertGeaendert?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ZahlAnzeigen()
    {
        if (ZahlText is not null)
        {
            ZahlText.Text = Wert.ToString(CultureInfo.CurrentCulture) + " %";
        }
    }
}
