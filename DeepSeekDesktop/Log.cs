using System.Diagnostics;
using System.IO;
using System.Text;

namespace DeepSeekDesktop;

public static class Log
{
    private static readonly object Sync = new();

    public static string Folder => Path.Combine(AppSettings.DataFolder, "logs");
    public static string FilePath => Path.Combine(Folder, "app.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null ? message : message + " :: " + exception);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Folder);

                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > 1_000_000)
                {
                    file.Delete();
                }

                File.AppendAllText(
                    FilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch
        {
        }
    }

    public static void OpenLog()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (!File.Exists(FilePath))
            {
                File.WriteAllText(FilePath, string.Empty);
            }

            Process.Start(new ProcessStartInfo(FilePath) { UseShellExecute = true });
        }
        catch
        {
        }
    }
}
