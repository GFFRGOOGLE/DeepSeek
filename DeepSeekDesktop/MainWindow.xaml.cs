using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace DeepSeekDesktop;

public partial class MainWindow : Window
{
    private const string HomeUrl = "https://chat.deepseek.com/";

    private const string PerformanceScript = """
(function () {
  var off = false;
  try { off = localStorage.getItem('ds-perf-off') === '1'; } catch (e) { }

  var existing = document.getElementById('ds-perf');
  if (off) {
    if (existing) { existing.remove(); }
    return;
  }

  function apply() {
    if (document.getElementById('ds-perf')) { return; }
    var style = document.createElement('style');
    style.id = 'ds-perf';
    style.textContent = [
      'html, body { scroll-behavior: auto !important; }',
      '*, *::before, *::after {',
      '  animation-duration: 0.001ms !important;',
      '  animation-iteration-count: 1 !important;',
      '  transition-duration: 0.001ms !important;',
      '  backdrop-filter: none !important;',
      '}',
      '.ds-think-content { contain: layout style paint; }'
    ].join('\n');
    (document.head || document.documentElement).appendChild(style);
  }

  if (document.head) { apply(); }
  else { document.addEventListener('DOMContentLoaded', apply); }
})();
""";

    private const string ReasoningAutoCollapseScript = """
(function () {
  var off = false;
  try { off = localStorage.getItem('ds-think-off') === '1'; } catch (e) { }
  if (off) { return; }

  if (window.__dsThinkCollapse) { return; }
  window.__dsThinkCollapse = true;

  var sizes = new WeakMap();
  var cooldown = new WeakMap();
  var hidden = new Map();
  var scheduled = false;

  function visible(el) {
    var r = el.getBoundingClientRect();
    return r.height > 0 && r.width > 0;
  }

  function headerOf(body) {
    var parent = body.parentElement;
    if (!parent) { return null; }
    var fallback = null;
    for (var i = 0; i < parent.children.length; i++) {
      var child = parent.children[i];
      if (child === body) { continue; }
      if (getComputedStyle(child).cursor !== 'pointer') { continue; }
      var text = (child.innerText || '').trim();
      if (text.length > 80) { continue; }
      if (/^(Думает|Думаю|Размышля|Рассужд|Thought|Thinking|Reasoning|思考)/i.test(text)) {
        return child;
      }
      if (!fallback) { fallback = child; }
    }
    return fallback;
  }

  function restoreHidden(now) {
    hidden.forEach(function (state, body) {
      var length = (body.textContent || '').length;
      if (length !== state.length) {
        state.length = length;
        state.time = now;
        return;
      }
      if (now - state.time > 2500) {
        body.style.display = '';
        hidden.delete(body);
      }
    });
  }

  function tick() {
    if (window.__dsThinkDisabled) { return; }

    var bodies = document.querySelectorAll('.ds-think-content');
    var now = Date.now();
    restoreHidden(now);

    for (var i = 0; i < bodies.length; i++) {
      var body = bodies[i];
      if (!visible(body)) { continue; }

      var length = (body.innerText || '').length;
      var previous = sizes.get(body);
      sizes.set(body, length);

      if (previous === undefined || length <= previous) { continue; }
      if (cooldown.has(body) && now - cooldown.get(body) < 1500) { continue; }

      var header = headerOf(body);
      if (header) {
        body.style.display = 'none';
        hidden.set(body, { length: (body.textContent || '').length, time: now });
        header.click();
        cooldown.set(body, now);
      }
    }
  }

  function schedule() {
    if (scheduled) { return; }
    scheduled = true;
    window.setTimeout(function () {
      scheduled = false;
      tick();
    }, 250);
  }

  function start() {
    if (window.__dsThinkStarted) { return; }
    window.__dsThinkStarted = true;

  new MutationObserver(schedule).observe(document.documentElement, {
    childList: true,
    subtree: true
  });

  window.setInterval(tick, 600);
  }

  if (document.documentElement) {
    start();
  } else {
    document.addEventListener('DOMContentLoaded', start);
  }
})();
""";

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly DispatcherTimer _zoomTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _isFullscreen;
    private bool _settingsSynced;
    private bool _devPanelVisible;
    private double _lastZoom = 1.0;
    private Rect _fullscreenBounds;

    public MainWindow()
    {
        InitializeComponent();
        Theme.Changed += OnThemeChanged;
        RestoreWindowBounds();
        Loaded += OnLoaded;
        Closing += (_, _) => SaveWindowBounds();
    }

    public AppSettings Settings => _settings;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Log.Info("Запуск приложения");

        if (!EnsureRuntime())
        {
            Close();
            return;
        }

        Autostart.Apply(_settings.Autostart);

        Topmost = _settings.Topmost;
        TopmostItem.IsChecked = _settings.Topmost;

        var dataFolder = Path.Combine(AppSettings.DataFolder, "WebView2");
        Directory.CreateDirectory(dataFolder);

        try
        {
            Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 15, 17, 23);

            var options = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = BuildBrowserArguments()
            };

            if (!string.Equals(_settings.Language, "system", StringComparison.OrdinalIgnoreCase))
            {
                options.Language = _settings.Language switch
                {
                    "ru" => "ru-RU",
                    "en" => "en-US",
                    "zh" => "zh-CN",
                    "ja" => "ja-JP",
                    "ko" => "ko-KR",
                    "es" => "es-ES",
                    "fr" => "fr-FR",
                    "de" => "de-DE",
                    "pt" => "pt-BR",
                    _ => _settings.Language
                };
            }

            var env = await CoreWebView2Environment.CreateAsync(null, dataFolder, options);
            await Web.EnsureCoreWebView2Async(env);
            Log.Info("WebView2 инициализирован");
        }
        catch (Exception ex)
        {
            Log.Error("Не удалось инициализировать WebView2", ex);
            MessageBox.Show(this,
                "Не удалось запустить движок браузера.\n\n" + ex.Message,
                "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
            return;
        }

        var core = Web.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = true;
        core.Settings.IsZoomControlEnabled = true;
        core.Settings.AreBrowserAcceleratorKeysEnabled = true;

        Web.ZoomFactor = _settings.Zoom;

        core.NavigationStarting += (_, _) => StatusText.Text = "Загрузка…";        core.NavigationCompleted += async (_, args) =>
        {
            StatusText.Text = args.IsSuccess ? string.Empty : "Не удалось загрузить страницу";
            Log.Info($"Навигация: {core.Source} (успех: {args.IsSuccess})");
            UpdateNavigation();

            if (!_settingsSynced)
            {
                _settingsSynced = true;
                await SyncPageSettingsAsync();
            }
        };
        core.SourceChanged += (_, _) => UpdateNavigation();
        core.HistoryChanged += (_, _) => UpdateNavigation();
        UpdateZoomText(_settings.Zoom);
        _lastZoom = _settings.Zoom;
        _zoomTimer.Tick += (_, _) => CheckZoom();
        _zoomTimer.Start();
        core.DocumentTitleChanged += (_, _) =>
        {
            var title = core.DocumentTitle;
            Title = string.IsNullOrWhiteSpace(title) ? "DeepSeek" : title;
        };
        core.NewWindowRequested += OnNewWindowRequested;
        core.PermissionRequested += OnPermissionRequested;

        try
        {
            await core.AddScriptToExecuteOnDocumentCreatedAsync(ReasoningAutoCollapseScript);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PerformanceScript);
            Log.Info("Скрипты страницы зарегистрированы");
        }
        catch (Exception ex)
        {
            Log.Error("Не удалось зарегистрировать скрипты страницы", ex);
        }

        core.Navigate(HomeUrl);

        if (_settings.CheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesOnStartupAsync();
        }
    }

    private string BuildBrowserArguments()
    {
        var args = new List<string>
        {
            "--disable-features=CalculateNativeWinOcclusion",
            "--disable-background-timer-throttling",
            "--disable-renderer-backgrounding",
            "--disable-backgrounding-occluded-windows",
            "--disable-smooth-scrolling",
            "--enable-gpu-rasterization",
            "--enable-zero-copy"
        };

        if (!_settings.HardwareAcceleration)
        {
            args.Add("--disable-gpu");
            args.Add("--disable-gpu-compositing");
        }

        var debugPort = Environment.GetEnvironmentVariable("DEEPSEEK_DEBUG_PORT");
        if (!string.IsNullOrWhiteSpace(debugPort))
        {
            args.Add("--remote-debugging-port=" + debugPort);
            args.Add("--remote-allow-origins=*");
        }

        return string.Join(' ', args);
    }

    private void RestoreWindowBounds()
    {
        if (_settings.WindowWidth >= MinWidth && _settings.WindowHeight >= MinHeight)
        {
            Width = _settings.WindowWidth;
            Height = _settings.WindowHeight;
        }

        if (_settings.WindowLeft is double left && _settings.WindowTop is double top)
        {
            var virtualLeft = SystemParameters.VirtualScreenLeft;
            var virtualTop = SystemParameters.VirtualScreenTop;
            var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
            var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

            if (left + 100 > virtualLeft && top + 60 > virtualTop &&
                left < virtualRight - 100 && top < virtualBottom - 60)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
            }
        }

        if (_settings.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SaveWindowBounds()
    {
        try
        {
            var bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            if (bounds.Width > 0 && bounds.Height > 0)
            {
                _settings.WindowWidth = bounds.Width;
                _settings.WindowHeight = bounds.Height;
                _settings.WindowLeft = bounds.Left;
                _settings.WindowTop = bounds.Top;
            }

            _settings.WindowMaximized = WindowState == WindowState.Maximized;
            _settings.Save();
        }
        catch
        {
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitleBarTheme();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyTitleBarTheme();

    private void ApplyTitleBarTheme()
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var value = Theme.IsDark ? 1 : 0;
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

    public void ApplyZoom(double zoom)
    {
        if (Web.CoreWebView2 is null)
        {
            return;
        }

        Web.ZoomFactor = zoom;
        _lastZoom = zoom;
        UpdateZoomText(zoom);
    }

    public void ApplyTopmost(bool value)
    {
        Topmost = value;
        TopmostItem.IsChecked = value;
    }

    public void ApplyReasoningSetting(bool enabled)
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        if (enabled)
        {
            _ = core.ExecuteScriptAsync(
                "try{localStorage.setItem('ds-think-off','0');}catch(e){};window.__dsThinkDisabled=false;" +
                ReasoningAutoCollapseScript);
        }
        else
        {
            _ = core.ExecuteScriptAsync(
                "try{localStorage.setItem('ds-think-off','1');}catch(e){};window.__dsThinkDisabled=true;");
        }
    }

    public void ApplyPerformanceSetting(bool enabled)
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        _ = core.ExecuteScriptAsync(enabled
            ? "try{localStorage.setItem('ds-perf-off','0');}catch(e){};" + PerformanceScript
            : "try{localStorage.setItem('ds-perf-off','1');}catch(e){};var e=document.getElementById('ds-perf'); if(e){e.remove();}");
    }

    private async Task SyncPageSettingsAsync()
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        try
        {
            var perf = _settings.PerformanceMode ? "0" : "1";
            var think = _settings.AutoCollapseReasoning ? "0" : "1";
            await core.ExecuteScriptAsync(
                $"try{{localStorage.setItem('ds-perf-off','{perf}');localStorage.setItem('ds-think-off','{think}');}}catch(e){{}}");
        }
        catch (Exception ex)
        {
            Log.Error("Не удалось синхронизировать настройки страницы", ex);
        }

        ApplyPerformanceSetting(_settings.PerformanceMode);
        ApplyReasoningSetting(_settings.AutoCollapseReasoning);
    }

    public async Task ClearDataAsync()
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
        core.Navigate(HomeUrl);
    }

    private bool EnsureRuntime()
    {
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (!string.IsNullOrEmpty(version))
            {
                return true;
            }
        }
        catch (WebView2RuntimeNotFoundException)
        {
        }
        catch (Exception)
        {
        }

        var answer = MessageBox.Show(this,
            "Для работы приложения нужен компонент Microsoft Edge WebView2 Runtime.\n" +
            "На Windows 10/11 он обычно уже установлен вместе с браузером Edge.\n\n" +
            "Открыть страницу загрузки компонента?",
            "DeepSeek", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (answer == MessageBoxResult.Yes)
        {
            OpenExternal("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
        }

        return false;
    }

    private void UpdateNavigation()
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        BackButton.IsEnabled = core.CanGoBack;
        ForwardButton.IsEnabled = core.CanGoForward;
        BackNavButton.IsEnabled = core.CanGoBack;
        ForwardNavButton.IsEnabled = core.CanGoForward;
    }

    private void CheckZoom()
    {
        var zoom = Web.ZoomFactor;
        if (Math.Abs(zoom - _lastZoom) < 0.001)
        {
            return;
        }

        _lastZoom = zoom;
        _settings.Zoom = zoom;
        _settings.Save();
        UpdateZoomText(zoom);
    }

    private void UpdateZoomText(double zoom) =>
        ZoomText.Text = $"{Math.Round(zoom * 100)}%";

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri))
        {
            return;
        }

        if (uri.Host.EndsWith("deepseek.com", StringComparison.OrdinalIgnoreCase))
        {
            e.Handled = true;
            Web.CoreWebView2.Navigate(uri.AbsoluteUri);
            return;
        }

        if (IsAuthHost(uri.Host))
        {
            return;
        }

        e.Handled = true;

        if (_settings.ExternalLinksInBrowser)
        {
            OpenExternal(uri.AbsoluteUri);
        }
        else
        {
            Web.CoreWebView2.Navigate(uri.AbsoluteUri);
        }
    }

    private static bool IsAuthHost(string host) =>
        host.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase) ||
        host.Contains("appleid.apple.com", StringComparison.OrdinalIgnoreCase) ||
        host.Contains("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase) ||
        host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase) ||
        host.Contains("github.com", StringComparison.OrdinalIgnoreCase);

    private static void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        switch (e.PermissionKind)
        {
            case CoreWebView2PermissionKind.ClipboardRead:
            case CoreWebView2PermissionKind.Microphone:
            case CoreWebView2PermissionKind.Notifications:
                e.State = CoreWebView2PermissionState.Allow;
                break;
        }
    }

    private async Task ExecuteInPageAsync(string script)
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        try
        {
            await core.ExecuteScriptAsync(script);
        }
        catch
        {
        }
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        Web.Focus();
        await ExecuteInPageAsync("document.execCommand('undo')");
    }

    private async void Redo_Click(object sender, RoutedEventArgs e)
    {
        Web.Focus();
        await ExecuteInPageAsync("document.execCommand('redo')");
    }

    private async void Cut_Click(object sender, RoutedEventArgs e)
    {
        Web.Focus();
        await ExecuteInPageAsync("document.execCommand('cut')");
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        try
        {
            var raw = await core.ExecuteScriptAsync("window.getSelection().toString()");
            var text = JsonSerializer.Deserialize<string>(raw);
            if (!string.IsNullOrEmpty(text))
            {
                Clipboard.SetText(text);
            }
        }
        catch
        {
        }
    }

    private async void Paste_Click(object sender, RoutedEventArgs e)
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        try
        {
            if (!Clipboard.ContainsText())
            {
                return;
            }

            var text = Clipboard.GetText();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            Web.Focus();
            var json = JsonSerializer.Serialize(text);
            await core.ExecuteScriptAsync($"document.execCommand('insertText', false, {json})");
        }
        catch
        {
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        Web.Focus();
        await ExecuteInPageAsync("document.execCommand('delete')");
    }

    private async void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        Web.Focus();
        await ExecuteInPageAsync("document.execCommand('selectAll')");
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ChangeZoom(0.1);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ChangeZoom(-0.1);

    private void ZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(1.0);

    private void ChangeZoom(double delta)
    {
        var current = Web.CoreWebView2 is null ? _settings.Zoom : Web.ZoomFactor;
        SetZoom(Math.Round(current + delta, 2));
    }

    private void SetZoom(double zoom)
    {
        zoom = Math.Clamp(zoom, 0.5, 2.0);
        _settings.Zoom = zoom;
        _settings.Save();
        ApplyZoom(zoom);
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        if (!_isFullscreen)
        {
            _fullscreenBounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            FullscreenItem.Header = "Выйти из полноэкранного режима";
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            Left = _fullscreenBounds.Left;
            Top = _fullscreenBounds.Top;
            Width = _fullscreenBounds.Width;
            Height = _fullscreenBounds.Height;
            FullscreenItem.Header = "Во весь экран";
        }

        _isFullscreen = !_isFullscreen;
    }

    private void Topmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        _settings.Topmost = Topmost;
        _settings.Save();
        TopmostItem.IsChecked = Topmost;
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly()
            .GetName().Version?.ToString(3) ?? "1.0.0";

        MessageBox.Show(this,
            $"DeepSeek {version}\n\n" +
            "Неофициальный настольный клиент чата DeepSeek.\n" +
            "Данные и настройки: " + AppSettings.DataFolder,
            "О программе", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        await CheckForUpdatesAsync(true);
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.UpdateRepository))
        {
            return;
        }

        if (_settings.LastUpdateCheckUtc is DateTime last &&
            DateTime.UtcNow - last < TimeSpan.FromHours(24))
        {
            return;
        }

        await Task.Delay(2500);
        await CheckForUpdatesAsync(false);
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        UpdateCheckResult result;

        try
        {
            result = await UpdateService.CheckAsync(_settings.UpdateRepository);
            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            _settings.Save();
        }
        catch (Exception ex)
        {
            Log.Error("Не удалось проверить обновления", ex);

            if (manual)
            {
                MessageBox.Show(this, "Не удалось проверить обновления:\n" + ex.Message,
                    "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            return;
        }

        if (!manual)
        {
            if (!result.UpdateAvailable)
            {
                return;
            }

            var answer = MessageBox.Show(this,
                result.Message + "\n\nОткрыть окно обновления?",
                "DeepSeek", MessageBoxButton.YesNo,
                MessageBoxImage.Information, MessageBoxResult.Yes);

            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        var window = new UpdateWindow(result) { Owner = this };
        window.ShowDialog();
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

    private void OpenLog_Click(object sender, RoutedEventArgs e) => Log.OpenLog();

    private void OpenSettingsFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings.Save();
            Process.Start(new ProcessStartInfo(AppSettings.FilePath) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void DevTools_Click(object sender, RoutedEventArgs e) => ToggleDevPanel();

    private void CloseDevPanel_Click(object sender, RoutedEventArgs e)
    {
        if (_devPanelVisible)
        {
            ToggleDevPanel();
        }
    }

    private void ToggleDevPanel()
    {
        _devPanelVisible = !_devPanelVisible;
        DevPanel.Visibility = _devPanelVisible ? Visibility.Visible : Visibility.Collapsed;
        DevSplitter.Visibility = _devPanelVisible ? Visibility.Visible : Visibility.Collapsed;
        DevPanelColumn.Width = _devPanelVisible ? new GridLength(480) : new GridLength(0);
        DevToolsMenuItem.Header = _devPanelVisible
            ? "Закрыть панель разработчика"
            : "Инструменты разработчика";

        if (_devPanelVisible)
        {
            RefreshLog();
            RefreshSettingsView();
            ConsoleInput.Focus();
        }
    }

    private async void FullDevTools_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Web.CoreWebView2?.OpenDevToolsWindow();
            Log.Info("Открыты полные DevTools");
            await PositionDevToolsWindowAsync();
        }
        catch
        {
        }
    }

    private async void RunConsole_Click(object sender, RoutedEventArgs e) => await RunConsoleAsync();

    private async Task RunConsoleAsync()
    {
        var core = Web.CoreWebView2;
        var code = ConsoleInput.Text;
        if (core is null || string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        ConsoleOutput.AppendText("> " + code + Environment.NewLine);
        try
        {
            var result = await core.ExecuteScriptAsync(code);
            ConsoleOutput.AppendText(result + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception ex)
        {
            ConsoleOutput.AppendText("Ошибка: " + ex.Message + Environment.NewLine + Environment.NewLine);
        }

        ConsoleOutput.ScrollToEnd();
        ConsoleInput.Clear();
    }

    private void ConsoleInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            _ = RunConsoleAsync();
        }
    }

    private void ClearConsole_Click(object sender, RoutedEventArgs e) => ConsoleOutput.Clear();

    private void RefreshLog_Click(object sender, RoutedEventArgs e) => RefreshLog();

    private void RefreshSettings_Click(object sender, RoutedEventArgs e) => RefreshSettingsView();

    private void RefreshLog()
    {
        try
        {
            if (!File.Exists(Log.FilePath))
            {
                LogOutput.Text = "Журнал пока пуст.";
                return;
            }

            var lines = File.ReadAllLines(Log.FilePath);
            var tail = lines.Skip(Math.Max(0, lines.Length - 200));
            LogOutput.Text = string.Join(Environment.NewLine, tail);
            LogOutput.ScrollToEnd();
        }
        catch (Exception ex)
        {
            LogOutput.Text = "Ошибка чтения журнала: " + ex.Message;
        }
    }

    private void RefreshSettingsView()
    {
        try
        {
            _settings.Save();
            SettingsOutput.Text = File.ReadAllText(AppSettings.FilePath);
        }
        catch (Exception ex)
        {
            SettingsOutput.Text = ex.Message;
        }
    }

    private async Task PositionDevToolsWindowAsync()
    {
        var main = new WindowInteropHelper(this).Handle;
        if (main == IntPtr.Zero)
        {
            return;
        }

        for (var attempt = 0; attempt < 12; attempt++)
        {
            await Task.Delay(400);

            var devTools = FindDevToolsWindow();
            if (devTools == IntPtr.Zero)
            {
                continue;
            }

            if (!GetWindowRect(main, out var rect))
            {
                return;
            }

            var width = Math.Max(480, (rect.Right - rect.Left) / 2);
            var height = rect.Bottom - rect.Top;
            SetWindowPos(devTools, IntPtr.Zero, rect.Right, rect.Top, width, height,
                SwpNoZOrder | SwpNoActivate);
            return;
        }
    }

    private static IntPtr FindDevToolsWindow()
    {
        var found = IntPtr.Zero;

        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle))
            {
                return true;
            }

            GetWindowThreadProcessId(handle, out var pid);

            string processName;
            try
            {
                processName = Process.GetProcessById((int)pid).ProcessName;
            }
            catch
            {
                return true;
            }

            if (!processName.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var buffer = new StringBuilder(256);
            GetWindowText(handle, buffer, buffer.Capacity);
            var title = buffer.ToString();

            if (title.Contains("DevTools", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("Developer Tools", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("Инструменты разработчика", StringComparison.OrdinalIgnoreCase))
            {
                found = handle;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Web.CoreWebView2?.CanGoBack == true)
        {
            Web.CoreWebView2.GoBack();
        }
    }

    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (Web.CoreWebView2?.CanGoForward == true)
        {
            Web.CoreWebView2.GoForward();
        }
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        if (core.Source is null)
        {
            core.Navigate(HomeUrl);
        }
        else
        {
            core.Reload();
        }
    }

    private void Home_Click(object sender, RoutedEventArgs e) => Web.CoreWebView2?.Navigate(HomeUrl);

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(this) { Owner = this };
        window.ShowDialog();
    }

    private async void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        var core = Web.CoreWebView2;
        var url = core?.Source ?? HomeUrl;

        if (core is not null &&
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Host.Equals("deepseek.com", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.EndsWith(".deepseek.com", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var origin = uri.GetLeftPart(UriPartial.Authority) + "/";
                var cookies = await core.CookieManager.GetCookiesAsync(origin);

                if (cookies.Count > 0 && await BrowserSession.OpenAsync(url, cookies))
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Не удалось перенести сессию в браузер", ex);
            }
        }

        OpenExternal(url);
    }

    private void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var url = Web.CoreWebView2?.Source;
            if (!string.IsNullOrEmpty(url))
            {
                Clipboard.SetText(url);
                StatusText.Text = "Ссылка скопирована";
            }
        }
        catch
        {
        }
    }

    private void ExportChat_Click(object sender, RoutedEventArgs e) => _ = ExportChatAsync();

    private async Task ExportChatAsync()
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        try
        {
            var raw = await core.ExecuteScriptAsync(
                "(function(){var items=Array.from(document.querySelectorAll('.ds-message'));" +
                "return items.map(function(el){return (el.innerText||'').trim();})" +
                ".filter(Boolean).join('\\n\\n---\\n\\n');})()");

            var text = JsonSerializer.Deserialize<string>(raw) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                MessageBox.Show(this, "В текущем чате не найдено сообщений.",
                    "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var title = core.DocumentTitle;
            var choice = MessageBox.Show(this,
                "Сохранить чат в папку «Дипсик чаты» в «Документах»?\n\n" +
                "«Да» — создать папку «Дипсик чаты» и сохранить туда.\n" +
                "«Нет» — выбрать другое место.\n" +
                "«Отмена» — отменить экспорт.",
                "Экспорт чата", MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question, MessageBoxResult.Yes);

            if (choice == MessageBoxResult.Cancel)
            {
                return;
            }

            string path;

            if (choice == MessageBoxResult.Yes)
            {
                var folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Дипсик чаты");
                Directory.CreateDirectory(folder);
                path = BuildUniquePath(folder, title);
            }
            else
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = SanitizeFileName(title) + ".md",
                    Filter = "Markdown (*.md)|*.md|Текст (*.txt)|*.txt",
                    DefaultExt = ".md"
                };

                if (dialog.ShowDialog(this) != true)
                {
                    return;
                }

                path = dialog.FileName;
            }

            var content = $"# {title}\n\nURL: {core.Source}\nДата: {DateTime.Now:yyyy-MM-dd HH:mm}\n\n{text}";
            File.WriteAllText(path, content, Encoding.UTF8);

            MessageBox.Show(this, "Чат сохранён:\n" + path,
                "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось экспортировать чат:\n" + ex.Message,
                "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        name = name.Trim();
        return string.IsNullOrWhiteSpace(name) ? "DeepSeek chat" : name;
    }

    private async void ExportAllChats_Click(object sender, RoutedEventArgs e)
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return;
        }

        try
        {
            var listRaw = await core.ExecuteScriptAsync(
                "(function(){var seen={};var out=[];" +
                "document.querySelectorAll('a[href*=\"/a/chat/s/\"]').forEach(function(a){" +
                "var h=a.href;if(seen[h])return;seen[h]=1;" +
                "var t=(a.innerText||'').trim();if(!t)t='Chat';" +
                "out.push({url:h,title:t});});return out;})()");

            var chats = JsonSerializer.Deserialize<List<ChatItem>>(listRaw) ?? new List<ChatItem>();
            if (chats.Count == 0)
            {
                MessageBox.Show(this, "В списке не найдено чатов.",
                    "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var selection = new ChatSelectionWindow(chats) { Owner = this };
            if (selection.ShowDialog() != true)
            {
                return;
            }

            var selectedChats = selection.SelectedChats;
            if (selectedChats.Count == 0)
            {
                MessageBox.Show(this, "Не выбрано ни одного чата.",
                    "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var choice = MessageBox.Show(this,
                "Создать папку «Дипсик чаты» в «Документах» и экспортировать туда?\n\n" +
                "«Да» — создать папку «Дипсик чаты» в Документах.\n" +
                "«Нет» — выбрать другую папку.\n" +
                "«Отмена» — отменить экспорт.",
                "Экспорт чатов", MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question, MessageBoxResult.Yes);

            if (choice == MessageBoxResult.Cancel)
            {
                return;
            }

            string folder;

            if (choice == MessageBoxResult.Yes)
            {
                folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Дипсик чаты");
            }
            else
            {
                var folderDialog = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = "Выберите папку для экспорта чатов"
                };

                if (folderDialog.ShowDialog(this) != true)
                {
                    return;
                }

                folder = folderDialog.FolderName;
            }

            if (string.IsNullOrWhiteSpace(folder))
            {
                return;
            }

            Directory.CreateDirectory(folder);

            var original = core.Source;
            var exported = 0;

            for (var i = 0; i < selectedChats.Count; i++)
            {
                var chat = selectedChats[i];
                if (string.IsNullOrWhiteSpace(chat.url))
                {
                    continue;
                }

                StatusText.Text = $"Экспорт {i + 1}/{selectedChats.Count}: {chat.title}";
                Log.Info($"Экспорт чата: {chat.url}");

                if (!string.Equals(core.Source, chat.url, StringComparison.OrdinalIgnoreCase))
                {
                    if (!await NavigateAndWaitAsync(chat.url, 15000))
                    {
                        Log.Error($"Не удалось открыть чат: {chat.url}");
                        continue;
                    }

                    await Task.Delay(700);
                }

                for (var attempt = 0; attempt < 8; attempt++)
                {
                    var countRaw = await core.ExecuteScriptAsync(
                        "document.querySelectorAll('.ds-message').length");
                    if (countRaw != "0")
                    {
                        break;
                    }

                    await Task.Delay(400);
                }

                var textRaw = await core.ExecuteScriptAsync(
                    "(function(){var items=Array.from(document.querySelectorAll('.ds-message'));" +
                    "return items.map(function(el){return (el.innerText||'').trim();})" +
                    ".filter(Boolean).join('\\n\\n---\\n\\n');})()");

                var text = JsonSerializer.Deserialize<string>(textRaw) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var path = BuildUniquePath(folder, chat.title);
                var header = $"# {chat.title}\n\nURL: {chat.url}\nДата: {DateTime.Now:yyyy-MM-dd HH:mm}\n\n";
                File.WriteAllText(path, header + text, Encoding.UTF8);
                exported++;
                await Task.Delay(250);
            }

            if (!string.IsNullOrEmpty(original))
            {
                try
                {
                    core.Navigate(original);
                }
                catch
                {
                }
            }

            StatusText.Text = string.Empty;
            MessageBox.Show(this,
                $"Экспортировано чатов: {exported} из {selectedChats.Count}.\n\nПапка:\n{folder}",
                "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Empty;
            MessageBox.Show(this, "Не удалось экспортировать чаты:\n" + ex.Message,
                "DeepSeek", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task<bool> NavigateAndWaitAsync(string url, int timeoutMs)
    {
        var core = Web.CoreWebView2;
        if (core is null)
        {
            return false;
        }

        var completion = new TaskCompletionSource<bool>();

        void Handler(object? sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            core.NavigationCompleted -= Handler;
            completion.TrySetResult(args.IsSuccess);
        }

        core.NavigationCompleted += Handler;
        core.Navigate(url);

        var finished = await Task.WhenAny(completion.Task, Task.Delay(timeoutMs));
        if (finished != completion.Task)
        {
            core.NavigationCompleted -= Handler;
            return false;
        }

        return await completion.Task;
    }

    private static string BuildUniquePath(string folder, string title)
    {
        var name = SanitizeFileName(title);
        if (name.Length > 100)
        {
            name = name[..100];
        }

        var path = Path.Combine(folder, name + ".md");
        var index = 2;

        while (File.Exists(path))
        {
            path = Path.Combine(folder, $"{name} ({index}).md");
            index++;
        }

        return path;
    }

    private static void OpenExternal(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _zoomTimer.Stop();
        Theme.Changed -= OnThemeChanged;
        Web.Dispose();
        base.OnClosed(e);
    }
}
