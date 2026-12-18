namespace HarrowStudio.Desktop;

/// <summary>Registro de errores en %LOCALAPPDATA%\HarrowStudio\error.log. Nunca lanza.</summary>
public static class ErrorLog
{
    private static readonly object Gate = new();

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarrowStudio", "error.log");

    public static void Write(string origin, Exception? exception)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{origin}] {exception}{Environment.NewLine}");
            }
        }
        catch
        {
            // Si ni siquiera se puede escribir el registro, no hay nada más que hacer.
        }
    }
}
