namespace HarrowStudio.Desktop;

/// <summary>Preferencias de sí o no de este equipo, cada una en su archivo junto al perfil. En la demo no se leen ni se guardan.</summary>
public static class Preferences
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarrowStudio");

    public static bool Read(string name, bool fallback)
    {
        if (Demo.IsEnabled) return fallback;
        try
        {
            var path = Path.Combine(Folder, name + ".txt");
            return File.Exists(path) ? File.ReadAllText(path).Trim() == "on" : fallback;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return fallback; }
    }

    public static void Write(string name, bool value)
    {
        if (Demo.IsEnabled) return;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, name + ".txt"), value ? "on" : "off");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { ErrorLog.Write("Preferencia " + name, exception); }
    }
}
