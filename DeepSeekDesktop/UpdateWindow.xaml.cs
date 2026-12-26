using System.Diagnostics;
using System.Windows;

namespace DeepSeekDesktop;

public partial class UpdateWindow : Window
{
    private readonly UpdateCheckResult _result;

    public UpdateWindow(UpdateCheckResult result)
    {
        InitializeComponent();
        _result = result;

        var latest = result.Latest;

        VersionText.Text = result.UpdateAvailable && latest is not null
            ? $"Установлена версия {result.CurrentVersion} · Доступна {latest.Version}"
            : $"Установлена версия {result.CurrentVersion}";

        MessageText.Text = result.Message;

        var hasNotes = latest is not null && !string.IsNullOrWhiteSpace(latest.Notes);
        NotesLabel.Visibility = hasNotes ? Visibility.Visible : Visibility.Collapsed;
        NotesBox.Visibility = hasNotes ? Visibility.Visible : Visibility.Collapsed;
        NotesBox.Text = hasNotes ? latest!.Notes : string.Empty;

        DownloadButton.Visibility = result.UpdateAvailable &&
                                    latest is not null &&
                                    !string.IsNullOrEmpty(latest.AssetUrl)
            ? Visibility.Visible
            : Visibility.Collapsed;

        GitHubButton.Visibility = latest is not null && !string.IsNullOrEmpty(latest.ReleaseUrl)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (!result.Configured)
        {
            MessageText.Text += "\n\nОткройте «Настройки» и укажите репозиторий в поле «Репозиторий обновлений GitHub».";
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Theme.ApplyTitleBar(this);
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        var latest = _result.Latest;
        if (latest is null)
        {
            return;
        }

        DownloadButton.IsEnabled = false;
        GitHubButton.IsEnabled = false;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.IsIndeterminate = true;
        ProgressText.Text = "Скачивание…";

        try
        {
            var progress = new Progress<double>(value =>
            {
                UpdateProgress.IsIndeterminate = false;
                UpdateProgress.Value = Math.Round(value * 100);
                ProgressText.Text = $"Скачано {value:P0}";
            });

            var path = await UpdateService.DownloadAsync(latest, progress);

            UpdateProgress.Visibility = Visibility.Collapsed;
            ProgressText.Text = "Файл сохранён: " + path;

            var answer = MessageBox.Show(this,
                "Обновление скачано. Закрыть приложение и установить сейчас?",
                "DeepSeek", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.Yes);

            if (answer == MessageBoxResult.Yes)
            {
                UpdateService.LaunchInstaller(path);
                Application.Current.Shutdown();
                return;
            }

            DownloadButton.IsEnabled = true;
            GitHubButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            UpdateProgress.Visibility = Visibility.Collapsed;
            ProgressText.Text = string.Empty;
            DownloadButton.IsEnabled = true;
            GitHubButton.IsEnabled = true;

            MessageBox.Show(this, "Не удалось скачать обновление:\n" + ex.Message,
                "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void GitHub_Click(object sender, RoutedEventArgs e)
    {
        var url = _result.Latest?.ReleaseUrl;
        if (string.IsNullOrEmpty(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
