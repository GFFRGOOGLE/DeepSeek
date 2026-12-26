using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace DeepSeekDesktop;

public static class PinHelper
{
    public static void UpdateExistingPin()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                return;
            }

            var data = AppSettings.DataFolder;
            Directory.CreateDirectory(data);

            var icon = Path.Combine(data, "DeepSeek.ico");
            if (!File.Exists(icon))
            {
                var resource = Application.GetResourceStream(new Uri("app.ico", UriKind.Relative));
                if (resource is not null)
                {
                    using var stream = resource.Stream;
                    using var file = File.Create(icon);
                    stream.CopyTo(file);
                }
            }

            var pinDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

            var pins = Directory.GetFiles(pinDir, "DeepSeek*.lnk")
                .Where(path => !Path.GetFileName(path).Contains("Harness", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (pins.Count == 0)
            {
                return;
            }

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            var expectedIcon = icon + ",0";
            var expectedFolder = Path.GetDirectoryName(exe) ?? string.Empty;
            var changed = false;

            foreach (var pinPath in pins)
            {
                dynamic shortcut = shell.CreateShortcut(pinPath);
                var target = (string)shortcut.TargetPath;
                var iconLocation = (string)shortcut.IconLocation;

                if (string.Equals(target, exe, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(iconLocation, expectedIcon, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)shortcut.WorkingDirectory, expectedFolder, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = expectedFolder;
                shortcut.IconLocation = expectedIcon;
                shortcut.Description = "DeepSeek";
                shortcut.Save();
                changed = true;
            }

            if (changed)
            {
                SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
            }
        }
        catch
        {
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
}
