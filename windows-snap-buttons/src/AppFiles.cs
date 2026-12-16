namespace SnapButtons;

/// <summary>
/// Files in %LOCALAPPDATA%\SnapButtons: the list of programs whose whole top strip counts as
/// title bar, and the optional diagnostic log.
/// </summary>
internal static class AppFiles
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapButtons");

    public static readonly string TitleStripListPath = Path.Combine(Folder, "programmi-barra-personalizzata.txt");
    public static readonly string LogPath = Path.Combine(Folder, "registro.txt");

    private const string DefaultList =
@"# Programmi che disegnano da soli la barra del titolo e non dicono a Windows dove si trova.
# Per questi programmi il clic centrale sposta la finestra sull'altro monitor quando avviene
# nella striscia in alto della finestra (alta quanto la barra del titolo), qualunque cosa ci sia.
#
# Un nome di eseguibile per riga (lo trovi nel registro diagnostico o in Gestione attività,
# scheda Dettagli). Le righe che iniziano con # sono ignorate. Le modifiche valgono subito.
acad.exe
";

    private static HashSet<string> _list = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _listTime = DateTime.MinValue;

    public static void EnsureFolder()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (!File.Exists(TitleStripListPath))
                File.WriteAllText(TitleStripListPath, DefaultList);
        }
        catch { /* not critical */ }
    }

    /// <summary>The program list, re-read only when the file changes.</summary>
    public static bool IsTitleStripProgram(string exeName)
    {
        try
        {
            DateTime t = File.GetLastWriteTimeUtc(TitleStripListPath);
            if (t != _listTime)
            {
                _listTime = t;
                _list = File.Exists(TitleStripListPath)
                    ? new HashSet<string>(File.ReadAllLines(TitleStripListPath)
                        .Select(l => l.Trim())
                        .Where(l => l.Length > 0 && !l.StartsWith('#')), StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { /* keep the previous list */ }
        return _list.Contains(exeName);
    }

    public static void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > 512 * 1024) info.Delete(); // keep it small
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
        }
        catch { /* not critical */ }
    }
}
