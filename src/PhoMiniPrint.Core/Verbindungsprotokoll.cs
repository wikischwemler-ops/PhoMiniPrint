using System.IO;

namespace PhoMiniPrint.Core;

/// <summary>
/// Schreibt Verbindungsabbrüche mit technischer Ursache nach %APPDATA%\PhoMiniPrint\verbindung.log.
/// Enthält weder Seriennummer noch Druckinhalt. Fehler beim Schreiben stören den Betrieb nicht.
/// </summary>
public static class Verbindungsprotokoll
{
    private const long MaxGroesse = 256 * 1024;
    private static readonly Lock Sperre = new();

    public static string Datei { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhoMiniPrint", "verbindung.log");

    public static void Schreiben(string text)
    {
        try
        {
            lock (Sperre)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Datei)!);
                if (File.Exists(Datei) && new FileInfo(Datei).Length > MaxGroesse)
                {
                    File.Move(Datei, Datei + ".alt", overwrite: true);
                }

                File.AppendAllText(Datei, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {text}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Protokoll ist nur eine Hilfe zur Fehlersuche.
        }
    }

    public static string Beschreiben(Exception ex) => $"{ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}";
}
