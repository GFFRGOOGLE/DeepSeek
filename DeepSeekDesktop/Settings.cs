using System.IO;
using System.Text.Json;

namespace DeepSeekDesktop;

public sealed class AppSettings
{
    public double Zoom { get; set; } = 1.0;
    public bool HardwareAcceleration { get; set; } = true;
    public bool Autostart { get; set; }
    public bool ExternalLinksInBrowser { get; set; } = false;
    public bool AutoCollapseReasoning { get; set; } = true;
    public bool PerformanceMode { get; set; } = true;
    public string Theme { get; set; } = "system";
    public string Language { get; set; } = "system";
    public bool SingleInstance { get; set; } = true;
    public bool Topmost { get; set; }
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public string UpdateRepository { get; set; } = "GFFRGOOGLE/DeepSeek";
    public DateTime? LastUpdateCheckUtc { get; set; }
    public double WindowWidth { get; set; } = 1200;
    public double WindowHeight { get; set; } = 840;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    public static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeepSeekDesktop");

    public static string FilePath => Path.Combine(DataFolder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(
                FilePath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    public void ResetToDefaults()
    {
        Zoom = 1.0;
        HardwareAcceleration = true;
        Autostart = false;
        ExternalLinksInBrowser = false;
        SingleInstance = true;
        AutoCollapseReasoning = true;
        PerformanceMode = true;
        Theme = "system";
        Language = "system";
        Topmost = false;
        CheckUpdatesOnStartup = true;
        UpdateRepository = "GFFRGOOGLE/DeepSeek";
        LastUpdateCheckUtc = null;
    }
}

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DeepSeekDesktop";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                {
                    key.SetValue(ValueName, "\"" + exe + "\"");
                }
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }
        }
        catch
        {
        }
    }
}
