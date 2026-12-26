using System.IO;
using System.Text;
using PhoMiniPrint.Core;

namespace PhoMiniPrint.Mcp;

/// <summary>PhoMiniPrint für KI-Assistenten: MCP-Server, den der KI-Client selbst startet.</summary>
public static class Program
{
    /// <summary>WPF-Grafik braucht einen STA-Thread.</summary>
    [STAThread]
    public static void Main()
    {
        var speicher = new Einstellungsspeicher(Einstellungsspeicher.StandardPfad);
        var werkzeuge = new Werkzeuge(new T02Drucker(), () => speicher.Laden().Einstellungen);
        var version = typeof(Program).Assembly.GetName().Version!.ToString(3);

        // UTF-8 ohne BOM, unabhängig von der Codepage der Konsole.
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var eingabe = new StreamReader(Console.OpenStandardInput(), utf8);
        using var ausgabe = new StreamWriter(Console.OpenStandardOutput(), utf8);
        new McpServer(version, Werkzeuge.Anleitung, werkzeuge.Alle()).Bedienen(eingabe, ausgabe);
    }
}
