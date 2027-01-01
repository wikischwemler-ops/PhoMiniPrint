using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;
using PhoMiniPrint.Core;

namespace PhoMiniPrint.App;

/// <summary>
/// Info-Fenster mit Version (MAJOR.MINOR.PATCH), Build-Datum, Lizenzhinweisen (F-11, FR-018)
/// und der Update-Prüfung auf Knopfdruck.
/// </summary>
public partial class InfoFenster : Window
{
    private readonly string _version;
    private string? _neuesTag;

    /// <param name="updateSuchen">true: beim Öffnen sofort nach Updates suchen (Menü „Nach Updates suchen …“).</param>
    public InfoFenster(bool updateSuchen = false)
    {
        InitializeComponent();
        Farbwelt.TitelleisteSetzen(this);
        Bildschirmpassung.Dialog(this, MainWindow.Entwurf);
        var assembly = typeof(InfoFenster).Assembly;
        var version = Programmversion.Von(assembly);
        _version = version;
        if (updateSuchen) Loaded += (_, _) => Pruefen_Click(this, new RoutedEventArgs());
        VersionText.Text = $"Version {version}";
        VersionWert.Text = version;
        DatumWert.Text = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BuildDatum")?.Value is { } datum && DateTime.TryParse(datum, out var d)
            ? d.ToString("d. MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))
            : "–";
        EinstellungenWert.Text = Einstellungsspeicher.StandardPfad;

        var notice = Path.Combine(AppContext.BaseDirectory, "NOTICE.txt");
        HinweisText.Text = File.Exists(notice)
            ? File.ReadAllText(notice)
            : "Druckprotokoll abgeleitet aus TiMini-Print (Apache License 2.0), https://github.com/Dejniel/TiMini-Print";
    }

    private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private async void Pruefen_Click(object sender, RoutedEventArgs e)
    {
        PruefenKnopf.IsEnabled = false;
        InstallierenKnopf.Visibility = Visibility.Collapsed;
        StatusSetzen("Suche nach Updates …", null);
        try
        {
            using var pruefer = Updatepruefer.Erzeugen();
            var ergebnis = await pruefer.PruefenAsync(_version);
            _neuesTag = ergebnis.Tag;
            var neu = ergebnis.Art == PruefErgebnisArt.NeuereVersion;
            StatusSetzen(ergebnis.Meldung, ergebnis.Art switch
            {
                PruefErgebnisArt.Aktuell => "Erfolg",
                PruefErgebnisArt.NeuereVersion => "Akzent",
                PruefErgebnisArt.Fehler => "Fehler",
                _ => null,
            });
            InstallierenKnopf.Visibility = neu ? Visibility.Visible : Visibility.Collapsed;
            PruefenKnopf.Visibility = neu ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex)
        {
            StatusSetzen($"Update-Prüfung fehlgeschlagen: {ex.Message}", "Fehler");
        }
        finally
        {
            PruefenKnopf.IsEnabled = true;
        }
    }

    private async void Installieren_Click(object sender, RoutedEventArgs e)
    {
        if (_neuesTag is null) return;
        InstallierenKnopf.IsEnabled = false;
        DownloadBalken.Value = 0;
        DownloadBalken.Visibility = Visibility.Visible;
        StatusSetzen("Lade Installer herunter …", null);
        try
        {
            using var pruefer = Updatepruefer.Erzeugen();
            var fortschritt = new Progress<double>(anteil =>
            {
                DownloadBalken.Value = anteil;
                AktualisierungText.Text = $"Lade Installer herunter … {anteil * 100:0} %";
            });
            var installer = await pruefer.HerunterladenAsync(_neuesTag, fortschritt);

            StatusSetzen("Prüfsumme stimmt. Installer wird gestartet …", "Erfolg");
            DownloadBalken.Visibility = Visibility.Collapsed;
            // Normal starten: Assistent sichtbar, der Nutzer klickt selbst durch (nie still installieren).
            // Sein Fenster wird ganz nach vorne geholt; erst danach beendet sich PhoMiniPrint.
            await InstallerStart.StartenUndNachVorneAsync(installer, TimeSpan.FromSeconds(20));
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            DownloadBalken.Visibility = Visibility.Collapsed;
            StatusSetzen(ex is AktualisierungsFehler ? ex.Message : $"Update fehlgeschlagen: {ex.Message}", "Fehler");
            InstallierenKnopf.IsEnabled = true;
            PruefenKnopf.Visibility = Visibility.Visible;
        }
    }

    private void StatusSetzen(string text, string? farbe)
    {
        AktualisierungText.Text = text;
        AktualisierungText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, farbe ?? "TextGedimmt");
    }
}
