using System.Diagnostics;
using System.Runtime.InteropServices;
using PhoMiniPrint.Core;

namespace PhoMiniPrint.App;

/// <summary>
/// Startet den Installer sichtbar und holt sein Fenster ganz nach vorne – sonst liegt der Assistent
/// oft hinter anderen Fenstern und wird übersehen.
/// </summary>
internal static partial class InstallerStart
{
    private const uint AsfwAny = 0xFFFFFFFF;
    private const uint GwOwner = 4;
    private const int SwShow = 5;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private static readonly nint HwndTopmost = -1;
    private static readonly nint HwndNoTopmost = -2;

    /// <summary>
    /// Startet den Installer und wartet bis <paramref name="hoechstens"/> auf sein Fenster.
    /// </summary>
    /// <returns>true, wenn das Setup-Fenster gefunden und nach vorne geholt wurde.</returns>
    public static async Task<bool> StartenUndNachVorneAsync(string installer, TimeSpan hoechstens)
    {
        // Solange das eigene Fenster noch vorne ist: jedem Prozess erlauben, sich nach vorne zu holen.
        AllowSetForegroundWindow(AsfwAny);
        var vorher = Fenster().Where(f => f.Sichtbar).Select(f => f.Handle).ToHashSet();

        // UseShellExecute, damit Windows bei Bedarf nach Administratorrechten fragen kann.
        using var prozess = Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true });
        var pid = prozess?.Id ?? -1;

        var uhr = Stopwatch.StartNew();
        while (uhr.Elapsed < hoechstens)
        {
            await Task.Delay(100).ConfigureAwait(true);
            var assistent = Fenster().FirstOrDefault(f => Installerfenster.IstAssistent(f, vorher, pid));
            if (assistent is not null)
            {
                NachVorne(assistent.Handle);
                return true;
            }
        }

        return false;
    }

    private static void NachVorne(nint fenster)
    {
        ShowWindow(fenster, SwShow);
        // Kurz „immer oben“ und zurück: hebt das Fenster sicher über alle anderen, ohne es dort festzuhalten.
        SetWindowPos(fenster, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        SetWindowPos(fenster, HwndNoTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        BringWindowToTop(fenster);
        SetForegroundWindow(fenster);
    }

    private static List<FensterInfo> Fenster()
    {
        var liste = new List<FensterInfo>();
        EnumWindows((fenster, _) =>
        {
            liste.Add(Lesen(fenster));
            return true;
        }, 0);
        return liste;
    }

    private static FensterInfo Lesen(nint fenster)
    {
        var laenge = GetWindowTextLengthW(fenster);
        var titel = string.Empty;
        if (laenge > 0)
        {
            var puffer = new char[laenge + 1];
            int n;
            unsafe
            {
                fixed (char* zeiger = puffer)
                {
                    n = GetWindowTextW(fenster, zeiger, puffer.Length);
                }
            }

            titel = new string(puffer, 0, Math.Max(0, n));
        }

        GetWindowRect(fenster, out var r);
        GetWindowThreadProcessId(fenster, out var pid);
        return new FensterInfo(fenster, titel, r.Rechts - r.Links, r.Unten - r.Oben, IsWindowVisible(fenster),
            GetWindow(fenster, GwOwner) != 0, (int)pid, Bildpfad(pid));
    }

    private static string? Bildpfad(uint pid)
    {
        var prozess = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (prozess == 0)
        {
            return null;
        }

        try
        {
            var puffer = new char[1024];
            var groesse = (uint)puffer.Length;
            bool ok;
            unsafe
            {
                fixed (char* zeiger = puffer)
                {
                    ok = QueryFullProcessImageNameW(prozess, 0, zeiger, ref groesse);
                }
            }

            return ok ? new string(puffer, 0, (int)groesse) : null;
        }
        finally
        {
            CloseHandle(prozess);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rechteck
    {
        public int Links;
        public int Oben;
        public int Rechts;
        public int Unten;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool FensterRueckruf(nint fenster, nint daten);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint prozessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(FensterRueckruf rueckruf, nint daten);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint fenster);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint fenster, uint art);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextLengthW(nint fenster);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint fenster, char* text, int laenge);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint fenster, out Rechteck rechteck);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint fenster, out uint prozessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint fenster, int art);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint fenster, nint danach, int x, int y, int b, int h, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BringWindowToTop(nint fenster);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint fenster);

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint zugriff, [MarshalAs(UnmanagedType.Bool)] bool erben, uint prozessId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(nint prozess, uint flags, char* name, ref uint groesse);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
