using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace DeepSeekDesktop;

public static class BrowserSession
{
    public static async Task<bool> OpenAsync(string url, IReadOnlyList<CoreWebView2Cookie> cookies)
    {
        if (cookies.Count == 0 ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !uri.Host.EndsWith("deepseek.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var browser = FindDefaultBrowser();
        if (browser is null || !browser.SupportsCdp)
        {
            return false;
        }

        Log.Info("Браузер по умолчанию: " + browser.Executable);

        var origin = uri.GetLeftPart(UriPartial.Authority) + "/";
        var profile = Path.Combine(AppSettings.DataFolder, "BrowserProfile", browser.Name);
        Directory.CreateDirectory(profile);

        var port = GetFreePort();
        Process? process = null;

        try
        {
            process = StartBrowser(browser.Executable, profile, port, "about:blank");
            Log.Info("Запущен браузер с профилем: " + profile);

            var targets = await WaitForTargetsAsync(port, TimeSpan.FromSeconds(20));
            if (targets is null)
            {
                Log.Error("Не удалось открыть отладочный порт браузера");
                Kill(process);
                return false;
            }

            var applied = 0;

            await using (var page = new CdpClient())
            {
                await page.ConnectAsync(targets.Value.Page);
                await page.SendAsync("Network.enable", null);

                foreach (var cookie in cookies)
                {
                    try
                    {
                        await page.SendAsync("Network.setCookie", BuildCookie(cookie, origin));
                        applied++;
                    }
                    catch
                    {
                    }
                }

                Log.Info($"Куки переданы: {applied} из {cookies.Count}");

                if (applied == 0)
                {
                    Log.Error("Не удалось передать куки в браузер");
                    await CloseBrowserAsync(process, targets.Value.Browser);
                    return false;
                }

                await page.SendAsync("Page.navigate", new { url });
                await Task.Delay(600);
            }

            await CloseBrowserAsync(process, targets.Value.Browser);
            StartBrowser(browser.Executable, profile, null, url);
            Log.Info("Браузер открыт с перенесённой сессией");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Не удалось перенести сессию в браузер", ex);
            Kill(process);
            return false;
        }
    }

    private static Dictionary<string, object?> BuildCookie(CoreWebView2Cookie cookie, string origin)
    {
        var expires = cookie.Expires > DateTime.UtcNow
            ? new DateTimeOffset(cookie.Expires.ToUniversalTime()).ToUnixTimeSeconds()
            : DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();

        var result = new Dictionary<string, object?>
        {
            ["name"] = cookie.Name,
            ["value"] = cookie.Value,
            ["url"] = origin,
            ["path"] = string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path,
            ["secure"] = cookie.IsSecure,
            ["httpOnly"] = cookie.IsHttpOnly,
            ["expires"] = expires
        };

        if (!cookie.Name.StartsWith("__Host-", StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(cookie.Domain))
        {
            result["domain"] = cookie.Domain;
        }

        switch (cookie.SameSite)
        {
            case CoreWebView2CookieSameSiteKind.Strict:
                result["sameSite"] = "Strict";
                break;
            case CoreWebView2CookieSameSiteKind.Lax:
                result["sameSite"] = "Lax";
                break;
            case CoreWebView2CookieSameSiteKind.None:
                result["sameSite"] = "None";
                break;
        }

        return result;
    }

    private static BrowserInfo? FindDefaultBrowser()
    {
        string progId;

        using (var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice"))
        {
            progId = key?.GetValue("ProgId") as string ?? string.Empty;
        }

        if (string.IsNullOrEmpty(progId))
        {
            return null;
        }

        var command = ReadOpenCommand(progId);
        if (string.IsNullOrEmpty(command))
        {
            return null;
        }

        var executable = ExtractExecutable(command);
        if (string.IsNullOrEmpty(executable) || !File.Exists(executable))
        {
            return null;
        }

        var file = Path.GetFileName(executable);
        var supportsCdp =
            file.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("browser.exe", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("brave.exe", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("vivaldi.exe", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("opera.exe", StringComparison.OrdinalIgnoreCase);

        var name = file.ToLowerInvariant() switch
        {
            "msedge.exe" => "Edge",
            "chrome.exe" => "Chrome",
            "browser.exe" => "Yandex",
            "brave.exe" => "Brave",
            "vivaldi.exe" => "Vivaldi",
            "opera.exe" => "Opera",
            _ => SanitizeName(Path.GetFileNameWithoutExtension(executable))
        };

        return new BrowserInfo(name, executable, supportsCdp);
    }

    private static string? ReadOpenCommand(string progId)
    {
        using var classes = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command");
        var command = classes?.GetValue(null) as string;
        if (!string.IsNullOrEmpty(command))
        {
            return command;
        }

        using var user = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\shell\open\command");
        return user?.GetValue(null) as string;
    }

    private static string? ExtractExecutable(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());

        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }

        var space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }

    private static string SanitizeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "Browser" : name;
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static Process? StartBrowser(string executable, string profile, int? port, string url)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false
        };

        info.ArgumentList.Add("--user-data-dir=" + profile);

        if (port is int value)
        {
            info.ArgumentList.Add("--remote-debugging-port=" + value);
        }

        info.ArgumentList.Add("--no-first-run");
        info.ArgumentList.Add("--no-default-browser-check");
        info.ArgumentList.Add(url);

        return Process.Start(info);
    }

    private static async Task<(string Page, string Browser)?> WaitForTargetsAsync(int port, TimeSpan timeout)
    {
        using var handler = new HttpClientHandler { UseProxy = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var versionJson = await http.GetStringAsync($"http://127.0.0.1:{port}/json/version");
                string? browserUrl;

                using (var version = JsonDocument.Parse(versionJson))
                {
                    browserUrl = version.RootElement.TryGetProperty("webSocketDebuggerUrl", out var browserWs)
                        ? browserWs.GetString()
                        : null;
                }

                var listJson = await http.GetStringAsync($"http://127.0.0.1:{port}/json/list");

                using (var list = JsonDocument.Parse(listJson))
                {
                    foreach (var target in list.RootElement.EnumerateArray())
                    {
                        if (target.TryGetProperty("type", out var type) &&
                            type.GetString() == "page" &&
                            target.TryGetProperty("webSocketDebuggerUrl", out var pageWs) &&
                            pageWs.GetString() is { Length: > 0 } pageUrl &&
                            !string.IsNullOrEmpty(browserUrl))
                        {
                            return (pageUrl, browserUrl);
                        }
                    }
                }
            }
            catch
            {
            }

            await Task.Delay(250);
        }

        return null;
    }

    private static async Task CloseBrowserAsync(Process? process, string browserUrl)
    {
        try
        {
            await using var browser = new CdpClient();
            await browser.ConnectAsync(browserUrl);

            try
            {
                await browser.SendAsync("Browser.close", null);
            }
            catch
            {
            }
        }
        catch
        {
        }

        try
        {
            if (process is not null && !process.HasExited && !process.WaitForExit(5000))
            {
                process.Kill();
            }
        }
        catch
        {
        }

        await Task.Delay(500);
    }

    private static void Kill(Process? process)
    {
        try
        {
            if (process is not null && !process.HasExited)
            {
                process.Kill();
            }
        }
        catch
        {
        }
    }

    private sealed record BrowserInfo(string Name, string Executable, bool SupportsCdp);

    private sealed class CdpClient : IAsyncDisposable
    {
        private readonly ClientWebSocket _socket = new();
        private int _nextId;

        public async Task ConnectAsync(string url)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _socket.ConnectAsync(new Uri(url), cts.Token);
        }

        public async Task<JsonElement> SendAsync(
            string method,
            object? parameters,
            CancellationToken cancellationToken = default)
        {
            var id = Interlocked.Increment(ref _nextId);
            var message = new Dictionary<string, object?>
            {
                ["id"] = id,
                ["method"] = method
            };

            if (parameters is not null)
            {
                message["params"] = parameters;
            }

            var json = JsonSerializer.Serialize(message);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(15));

            await _socket.SendAsync(
                Encoding.UTF8.GetBytes(json),
                WebSocketMessageType.Text,
                true,
                cts.Token);

            var buffer = new byte[16 * 1024];

            while (true)
            {
                using var stream = new MemoryStream();
                WebSocketReceiveResult result;

                do
                {
                    result = await _socket.ReceiveAsync(
                        new ArraySegment<byte>(buffer), cts.Token);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        throw new WebSocketException("Соединение с браузером закрыто.");
                    }

                    stream.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                using var document = JsonDocument.Parse(stream.ToArray());
                var root = document.RootElement;

                if (!root.TryGetProperty("id", out var idElement) ||
                    idElement.GetInt32() != id)
                {
                    continue;
                }

                if (root.TryGetProperty("error", out var error))
                {
                    throw new InvalidOperationException(error.ToString());
                }

                return root.TryGetProperty("result", out var resultElement)
                    ? resultElement.Clone()
                    : default;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (_socket.State == WebSocketState.Open)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await _socket.CloseAsync(
                        WebSocketCloseStatus.NormalClosure, "done", cts.Token);
                }
            }
            catch
            {
            }

            _socket.Dispose();
        }
    }
}
