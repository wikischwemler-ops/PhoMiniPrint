using System.IO;

namespace PhoMiniPrint.Core;

/// <summary>Ein Top-Level-Fenster, wie es beim Durchsuchen des Bildschirms gefunden wurde.</summary>
/// <param name="Bildpfad">Programmdatei des Prozesses, falls lesbar.</param>
public sealed record FensterInfo(nint Handle, string Titel, int Breite, int Hoehe, bool Sichtbar, bool HatBesitzer, int ProzessId, string? Bildpfad);

/// <summary>
/// Erkennt das Fenster des gestarteten Setup-Assistenten, damit es ganz nach vorne geholt werden kann.
/// Inno Setup startet aus Setup.exe einen Hilfsprozess (%TEMP%\is-XXXX.tmp\*.tmp), der den Assistenten
/// zeigt; dazu kommen leere Anwendungsfenster der Größe 0, die übersprungen werden.
/// </summary>
public static class Installerfenster
{
    /// <summary>Kleinere Fenster gelten nicht als Assistent (Inno-Anwendungsfenster sind 0 × 0).</summary>
    public const int MindestKante = 50;

    public static bool IstAssistent(FensterInfo fenster, IReadOnlySet<nint> vorherVorhanden, int gestarteterProzess)
    {
        ArgumentNullException.ThrowIfNull(fenster);
        ArgumentNullException.ThrowIfNull(vorherVorhanden);
        if (!fenster.Sichtbar || fenster.HatBesitzer || string.IsNullOrWhiteSpace(fenster.Titel)
            || fenster.Breite < MindestKante || fenster.Hoehe < MindestKante
            || vorherVorhanden.Contains(fenster.Handle))
        {
            return false;
        }

        return fenster.ProzessId == gestarteterProzess || IstInnoHilfsprozess(fenster.Bildpfad);
    }

    /// <summary>Inno-Hilfsprozess: Programmdatei mit Endung .tmp (z. B. %TEMP%\is-AB12C.tmp\Setup.tmp).</summary>
    public static bool IstInnoHilfsprozess(string? bildpfad) =>
        !string.IsNullOrEmpty(bildpfad) && string.Equals(Path.GetExtension(bildpfad), ".tmp", StringComparison.OrdinalIgnoreCase);
}
