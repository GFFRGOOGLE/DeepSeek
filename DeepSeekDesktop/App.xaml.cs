using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace DeepSeekDesktop;

public partial class App : Application
{
    private const string MutexName = "Local\\DeepSeek.SingleInstance";

    private Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        var settings = AppSettings.Load();
        Theme.Apply(settings.Theme);
        PinHelper.UpdateExistingPin();

        if (settings.SingleInstance)
        {
            _mutex = new Mutex(true, MutexName, out var createdNew);

            if (!createdNew)
            {
                ActivateExistingInstance();
                MessageBox.Show(
                    "DeepSeek уже открыт.\n\nОдновременно можно открыть только одно окно. " +
                    "Это ограничение отключается в настройках приложения.",
                    "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
        }

        base.OnStartup(e);
    }

    public void ApplySingleInstanceSetting(bool enabled)
    {
        try
        {
            if (enabled)
            {
                if (_mutex is null)
                {
                    _mutex = new Mutex(true, MutexName, out var createdNew);
                    if (!createdNew)
                    {
                        _mutex.Dispose();
                        _mutex = null;
                    }
                }
            }
            else
            {
                try
                {
                    _mutex?.ReleaseMutex();
                }
                catch
                {
                }

                _mutex?.Dispose();
                _mutex = null;
            }
        }
        catch
        {
        }
    }

    public void ReleaseSingleInstance()
    {
        try
        {
            _mutex?.ReleaseMutex();
        }
        catch
        {
        }

        _mutex?.Dispose();
        _mutex = null;
    }

    private static void ActivateExistingInstance()
    {
        try
        {
            var current = Process.GetCurrentProcess();
            foreach (var process in Process.GetProcessesByName(current.ProcessName))
            {
                if (process.Id == current.Id)
                {
                    continue;
                }

                var handle = process.MainWindowHandle;
                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                ShowWindowAsync(handle, 9);
                SetForegroundWindow(handle);
                break;
            }
        }
        catch
        {
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
