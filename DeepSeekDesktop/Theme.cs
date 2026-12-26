using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeepSeekDesktop;

public static class Theme
{
    public static event EventHandler? Changed;

    public static bool IsDark { get; private set; } = true;

    public static void Apply(string? mode)
    {
        mode = string.IsNullOrWhiteSpace(mode) ? "system" : mode.ToLowerInvariant();

        var dark = mode switch
        {
            "dark" => true,
            "light" => false,
            _ => IsSystemDark()
        };

        IsDark = dark;
        var palette = dark ? Dark : Light;
        var resources = Application.Current.Resources;

        foreach (var pair in palette)
        {
            resources[pair.Key] = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(pair.Value));
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
        }

        return true;
    }

    public static void ApplyTitleBar(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var value = IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, 20, ref value, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, 19, ref value, sizeof(int));
            }
        }
        catch
        {
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static readonly Dictionary<string, string> Dark = new()
    {
        ["WindowBg"] = "#0F1117",
        ["ToolbarBg"] = "#141821",
        ["ToolbarBorder"] = "#212838",
        ["TextPrimary"] = "#C9D1DE",
        ["TextSecondary"] = "#7C8798",
        ["Hover"] = "#242B3A",
        ["Pressed"] = "#2E3748",
        ["MenuPopupBg"] = "#1B2130",
        ["MenuPopupBorder"] = "#2A3244",
        ["MenuHover"] = "#2A3346",
        ["Separator"] = "#2A3244",
        ["SettingsBg"] = "#141821",
        ["ButtonBg"] = "#1B2130",
        ["ButtonBorder"] = "#2A3244"
    };

    private static readonly Dictionary<string, string> Light = new()
    {
        ["WindowBg"] = "#FFFFFF",
        ["ToolbarBg"] = "#F5F6FA",
        ["ToolbarBorder"] = "#E1E5EE",
        ["TextPrimary"] = "#1F2430",
        ["TextSecondary"] = "#6B7484",
        ["Hover"] = "#E8ECF5",
        ["Pressed"] = "#DCE2EF",
        ["MenuPopupBg"] = "#FFFFFF",
        ["MenuPopupBorder"] = "#D5DBE8",
        ["MenuHover"] = "#EDF1F8",
        ["Separator"] = "#E4E8F1",
        ["SettingsBg"] = "#F7F8FC",
        ["ButtonBg"] = "#FFFFFF",
        ["ButtonBorder"] = "#D5DAE6"
    };
}
