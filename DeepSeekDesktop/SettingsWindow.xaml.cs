using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace DeepSeekDesktop;

public partial class SettingsWindow : Window
{
    private readonly MainWindow _main;
    private readonly AppSettings _settings;
    private bool _loading = true;

    public SettingsWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        _settings = main.Settings;
        Theme.Changed += OnThemeChanged;

        ThemeBox.SelectedItem = FindByTag(ThemeBox, _settings.Theme) ?? ThemeBox.Items[0];
        LangBox.SelectedItem = FindByTag(LangBox, _settings.Language) ?? LangBox.Items[0];

        var bestIndex = 2;
        var bestDiff = double.MaxValue;
        for (var i = 0; i < ZoomBox.Items.Count; i++)
        {
            if (ZoomBox.Items[i] is ComboBoxItem item &&
                double.TryParse(item.Tag as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                var diff = Math.Abs(value - _settings.Zoom);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIndex = i;
                }
            }
        }

        ZoomBox.SelectedIndex = bestIndex;

        GpuBox.IsChecked = _settings.HardwareAcceleration;
        AutostartBox.IsChecked = _settings.Autostart;
        ExternalLinksBox.IsChecked = _settings.ExternalLinksInBrowser;
        SingleInstanceBox.IsChecked = _settings.SingleInstance;
        ReasoningBox.IsChecked = _settings.AutoCollapseReasoning;
        PerformanceBox.IsChecked = _settings.PerformanceMode;
        UpdatesBox.IsChecked = _settings.CheckUpdatesOnStartup;
        RepoBox.Text = _settings.UpdateRepository;

        _loading = false;
    }

    private static ComboBoxItem? FindByTag(ComboBox box, string tag)
    {
        foreach (var entry in box.Items)
        {
            if (entry is ComboBoxItem item &&
                string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Theme.ApplyTitleBar(this);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Theme.ApplyTitleBar(this);

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        _settings.Theme = item.Tag as string ?? "system";
        _settings.Save();
        Theme.Apply(_settings.Theme);
    }

    private void LangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LangBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        _settings.Language = item.Tag as string ?? "system";
        _settings.Save();
    }

    private void ZoomBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ZoomBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        if (!double.TryParse(item.Tag as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var zoom))
        {
            return;
        }

        _settings.Zoom = zoom;
        _settings.Save();
        _main.ApplyZoom(zoom);
    }

    private void GpuBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.HardwareAcceleration = GpuBox.IsChecked == true;
        _settings.Save();
        RestartHint.Visibility = Visibility.Visible;
    }

    private void AutostartBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.Autostart = AutostartBox.IsChecked == true;
        _settings.Save();
        Autostart.Apply(_settings.Autostart);
    }

    private void ExternalLinksBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.ExternalLinksInBrowser = ExternalLinksBox.IsChecked == true;
        _settings.Save();
    }

    private void SingleInstanceBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.SingleInstance = SingleInstanceBox.IsChecked == true;
        _settings.Save();
        ((App)Application.Current).ApplySingleInstanceSetting(_settings.SingleInstance);
    }

    private void ReasoningBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.AutoCollapseReasoning = ReasoningBox.IsChecked == true;
        _settings.Save();
        _main.ApplyReasoningSetting(_settings.AutoCollapseReasoning);
    }

    private void PerformanceBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.PerformanceMode = PerformanceBox.IsChecked == true;
        _settings.Save();
        _main.ApplyPerformanceSetting(_settings.PerformanceMode);
    }

    private void UpdatesBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.CheckUpdatesOnStartup = UpdatesBox.IsChecked == true;
        _settings.Save();
    }

    private void RepoBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.UpdateRepository = RepoBox.Text.Trim();
        _settings.Save();
    }

    private async void ClearData_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Удалить файлы профиля DeepSeek (куки, кэш, историю)?\n\n" +
            "Потребуется снова войти в аккаунт. Это действие нельзя отменить.",
            "DeepSeek", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        await _main.ClearDataAsync();
        MessageBox.Show(this, "Файлы профиля очищены.", "DeepSeek",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataFolder);
            Process.Start(new ProcessStartInfo(AppSettings.DataFolder) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Сбросить все настройки до оптимальных значений по умолчанию?",
            "DeepSeek", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _settings.ResetToDefaults();
        _settings.Save();

        _loading = true;
        ThemeBox.SelectedItem = FindByTag(ThemeBox, _settings.Theme) ?? ThemeBox.Items[0];
        LangBox.SelectedItem = FindByTag(LangBox, _settings.Language) ?? LangBox.Items[0];
        ZoomBox.SelectedIndex = 2;
        GpuBox.IsChecked = _settings.HardwareAcceleration;
        AutostartBox.IsChecked = _settings.Autostart;
        ExternalLinksBox.IsChecked = _settings.ExternalLinksInBrowser;
        SingleInstanceBox.IsChecked = _settings.SingleInstance;
        ReasoningBox.IsChecked = _settings.AutoCollapseReasoning;
        PerformanceBox.IsChecked = _settings.PerformanceMode;
        UpdatesBox.IsChecked = _settings.CheckUpdatesOnStartup;
        RepoBox.Text = _settings.UpdateRepository;
        _loading = false;

        Theme.Apply(_settings.Theme);
        Autostart.Apply(_settings.Autostart);
        ((App)Application.Current).ApplySingleInstanceSetting(_settings.SingleInstance);
        _main.ApplyZoom(_settings.Zoom);
        _main.ApplyTopmost(_settings.Topmost);
        _main.ApplyReasoningSetting(_settings.AutoCollapseReasoning);
        _main.ApplyPerformanceSetting(_settings.PerformanceMode);
        RestartHint.Visibility = Visibility.Visible;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        Theme.Changed -= OnThemeChanged;
        base.OnClosed(e);
    }
}
