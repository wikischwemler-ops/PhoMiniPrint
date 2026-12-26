using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using PhoMiniPrint.Core;
using PhoMiniPrint.Printer;

namespace PhoMiniPrint.Mcp;

/// <summary>Der echte T02 über Bluetooth. Die Verbindung wird nur für den Aufruf geöffnet.</summary>
public sealed class T02Drucker : IDrucker
{
    private const byte KennungAkku = 0x04;
    private const byte KennungPapier = 0x06;
    private const byte WertKeinPapier = 0x88;
    private static readonly TimeSpan Antwortfrist = TimeSpan.FromSeconds(2);

    public JsonObject Status(string? bevorzugteAdresse)
    {
        if (Druckdienst.DruckerSuchen(bevorzugteAdresse) is not { ComPort: { } port } gefunden)
        {
            return new JsonObject { ["bereit"] = false, ["meldung"] = "Kein gekoppelter T02 gefunden. Bitte den Drucker einschalten und in Windows koppeln." };
        }

        using var verbindung = new SppVerbindung(port);
        try
        {
            verbindung.Oeffnen(versuche: 2);
            Thread.Sleep(300);
            var akku = verbindung.AbfrageMitAntwort(T02Befehle.AbfrageAkku(), KennungAkku, Antwortfrist).Antwort;
            var papier = verbindung.AbfrageMitAntwort(T02Befehle.AbfragePapier(), KennungPapier, Antwortfrist).Antwort;
            var papierDa = papier is { } p ? p.Wert != WertKeinPapier : (bool?)null;
            return new JsonObject
            {
                ["bereit"] = papierDa == true,
                ["drucker"] = gefunden.Name,
                ["anschluss"] = port,
                ["akku_prozent"] = akku is { Wert: <= 100 } a ? (int)a.Wert : null,
                ["papier"] = papierDa,
                ["meldung"] = papierDa switch
                {
                    true => "Bereit.",
                    false => "Kein Papier oder Deckel offen.",
                    null => "Der Drucker antwortet nicht. Ist er eingeschaltet und in Reichweite?",
                },
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException)
        {
            return new JsonObject
            {
                ["bereit"] = false,
                ["drucker"] = gefunden.Name,
                ["anschluss"] = port,
                ["meldung"] = "Keine Verbindung. Ist der Drucker eingeschaltet?" + Belegt(),
            };
        }
    }

    public Druckergebnis Drucken(Druckdaten daten, string? bevorzugteAdresse)
    {
        var ergebnis = Druckdienst.Drucken(daten, fortschritt: null, bevorzugteAdresse);
        return ergebnis.Erfolgreich ? ergebnis : ergebnis with { Meldung = ergebnis.Meldung + Belegt() };
    }

    /// <summary>Der COM-Port gehört immer nur einem Programm; das geöffnete PhoMiniPrint hält ihn dauerhaft.</summary>
    private static string Belegt()
    {
        var laufend = Process.GetProcessesByName("PhoMiniPrint");
        Array.ForEach(laufend, p => p.Dispose());
        return laufend.Length > 0 ? " PhoMiniPrint ist geöffnet und belegt den Drucker; bitte das Programm schließen." : string.Empty;
    }
}
