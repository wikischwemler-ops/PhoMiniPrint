using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using PhoMiniPrint.Core;

namespace PhoMiniPrint.App;

/// <summary>
/// Hell, Dunkel oder wie Windows und das Farbthema. Ersetzt die Farben aus App.xaml, die überall über
/// DynamicResource benutzt werden. Das Etikett selbst bleibt weiß wie das Papier.
/// </summary>
internal static class Farbwelt
{
    private static bool _folgtWindows;

    public static string Modus { get; private set; } = ThemePalettes.DefaultMode;

    public static string Farbthema { get; private set; } = ThemePalettes.DefaultId;

    private static bool IstDunkel => Modus == ThemePalettes.DarkMode || (Modus == ThemePalettes.SystemMode && WindowsIstDunkel());

    /// <summary>Die Farben haben gewechselt: selbst gezeichnete Teile müssen neu zeichnen.</summary>
    public static event EventHandler? Geaendert;

    public static void Anwenden(string? modus, string? farbthema)
    {
        Modus = ThemePalettes.Mode(modus);
        Farbthema = ThemePalettes.Get(farbthema).Id;
        Setzen();
        if (_folgtWindows)
        {
            return;
        }

        _folgtWindows = true;
        Motion.Attach(() => Farbthema);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && Modus == ThemePalettes.SystemMode)
            {
                Application.Current?.Dispatcher.BeginInvoke(Setzen);
            }
        };
    }

    public static string Name(string id) => id switch
    {
        "graphit" => "Graphit",
        "messgeraet" => "Messgerät",
        "stahlblau" => "Stahlblau",
        "windows11" => "Windows 11",
        "monochrom" => "Monochrom",
        "petrol" => "Petrol",
        "arctic" => "Arktis",
        "harbor" => "Hafen",
        "mint" => "Minze",
        "blue" => "Blau",
        "coral" => "Koralle",
        "plum" => "Pflaume",
        _ => ThemePalettes.Get(id).Name,
    };

    /// <summary>Titelleiste passend zu Hell oder Dunkel; ältere Windows-Versionen lassen sie, wie sie ist.</summary>
    public static void TitelleisteSetzen(Window fenster)
    {
        var griff = new WindowInteropHelper(fenster).Handle;
        if (griff == 0)
        {
            fenster.SourceInitialized += (_, _) => TitelleisteSetzen(fenster);
            return;
        }

        var an = IstDunkel ? 1 : 0;
        _ = DwmSetWindowAttribute(griff, 20, ref an, sizeof(int));
    }

    private static void Setzen()
    {
        var c = ThemePalettes.Get(Farbthema).Colors(IstDunkel);
        Farbe("Akzent", c.Accent);
        Farbe("AufAkzent", c.OnAccent);
        Farbe("Hintergrund", c.Bg);
        Farbe("Flaeche", c.Surface);
        Farbe("FlaecheHell", c.Surface2);
        Farbe("Linie", c.Line);
        Farbe("Text", c.Text);
        Farbe("TextGedimmt", c.Muted);
        Farbe("Fehler", c.Danger);
        Farbe("Erfolg", c.Ok);
        Farbe("Warnung", c.Power);
        foreach (Window fenster in Application.Current.Windows)
        {
            TitelleisteSetzen(fenster);
        }

        Geaendert?.Invoke(null, EventArgs.Empty);
    }

    private static void Farbe(string schluessel, string hex)
    {
        var pinsel = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        pinsel.Freeze();
        Application.Current.Resources[schluessel] = pinsel;
    }

    private static bool WindowsIstDunkel()
    {
        try
        {
            using var schluessel = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return schluessel?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint fenster, int attribut, ref int wert, int groesse);
}
