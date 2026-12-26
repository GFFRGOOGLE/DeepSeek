using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeepSeekDesktop;

public sealed record UpdateInfo(
    string Version,
    string Tag,
    string Title,
    string Notes,
    string ReleaseUrl,
    string? AssetName,
    string? AssetUrl,
    long AssetSize,
    string? Digest);

public sealed record UpdateCheckResult(
    bool Configured,
    bool UpdateAvailable,
    string CurrentVersion,
    UpdateInfo? Latest,
    string Message);

public static class UpdateService
{
    private static string UserAgent => "DeepSeekDesktop/" + CurrentVersion;

    private static readonly HttpClient Http = CreateClient();

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static async Task<UpdateCheckResult> CheckAsync(
        string repository,
        CancellationToken cancellationToken = default)
    {
        var repo = NormalizeRepository(repository);
        if (string.IsNullOrEmpty(repo))
        {
            return new UpdateCheckResult(
                false,
                false,
                CurrentVersion,
                null,
                "Источник обновлений пока не настроен. Укажите GitHub-репозиторий в настройках.");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://api.github.com/repos/{repo}/releases/latest");

        using var response = await Http.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new UpdateCheckResult(
                true,
                false,
                CurrentVersion,
                null,
                "В репозитории пока нет опубликованных релизов.");
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            return new UpdateCheckResult(
                true,
                false,
                CurrentVersion,
                null,
                "GitHub временно ограничил проверку обновлений. Попробуйте позже.");
        }

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement)
            ? tagElement.GetString() ?? string.Empty
            : string.Empty;

        var version = tag.TrimStart('v', 'V');
        var title = root.TryGetProperty("name", out var nameElement)
            ? nameElement.GetString() ?? version
            : version;

        var notes = root.TryGetProperty("body", out var bodyElement)
            ? bodyElement.GetString() ?? string.Empty
            : string.Empty;

        var releaseUrl = root.TryGetProperty("html_url", out var htmlElement)
            ? htmlElement.GetString() ?? string.Empty
            : string.Empty;

        string? assetName = null;
        string? assetUrl = null;
        long assetSize = 0;
        string? digest = null;

        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var assetNameElement)
                    ? assetNameElement.GetString() ?? string.Empty
                    : string.Empty;

                if (!name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                assetName = name;
                assetUrl = asset.TryGetProperty("browser_download_url", out var urlElement)
                    ? urlElement.GetString()
                    : null;
                assetSize = asset.TryGetProperty("size", out var sizeElement) &&
                            sizeElement.TryGetInt64(out var size)
                    ? size
                    : 0;
                digest = asset.TryGetProperty("digest", out var digestElement)
                    ? digestElement.GetString()
                    : null;
                break;
            }
        }

        var latest = new UpdateInfo(
            version,
            tag,
            title,
            notes,
            releaseUrl,
            assetName,
            assetUrl,
            assetSize,
            digest);

        var updateAvailable = CompareVersions(version, CurrentVersion) > 0;
        var message = updateAvailable
            ? $"Доступна новая версия {version}."
            : "Установлена последняя версия.";

        if (updateAvailable && string.IsNullOrEmpty(assetUrl))
        {
            message += " В релизе нет MSI-файла — скачайте вручную с GitHub.";
        }

        return new UpdateCheckResult(
            true,
            updateAvailable,
            CurrentVersion,
            latest,
            message);
    }

    public static async Task<string> DownloadAsync(
        UpdateInfo info,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(info.AssetUrl))
        {
            throw new InvalidOperationException("В релизе нет файла для скачивания.");
        }

        var folder = Path.Combine(AppSettings.DataFolder, "Updates", info.Version);
        Directory.CreateDirectory(folder);

        var fileName = SanitizeFileName(info.AssetName ?? "DeepSeek-Setup.msi");
        var path = Path.Combine(folder, fileName);

        using var response = await Http.GetAsync(
            info.AssetUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? info.AssetSize;

        await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (var output = File.Create(path))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;

            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;

                if (progress is not null && total > 0)
                {
                    progress.Report((double)received / total);
                }
            }
        }

        if (info.AssetSize > 0 && new FileInfo(path).Length != info.AssetSize)
        {
            File.Delete(path);
            throw new InvalidOperationException("Размер скачанного файла не совпадает с ожидаемым.");
        }

        if (!string.IsNullOrEmpty(info.Digest) &&
            info.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var expected = info.Digest[7..].Trim();
            using var sha = SHA256.Create();
            await using var file = File.OpenRead(path);
            var actual = Convert.ToHexString(await sha.ComputeHashAsync(file, cancellationToken));

            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                throw new InvalidOperationException("Контрольная сумма обновления не совпала.");
            }
        }

        return path;
    }

    public static void LaunchInstaller(string path)
    {
        var exe = Environment.ProcessPath ?? string.Empty;
        var msiexec = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "msiexec.exe");

        var scriptPath = Path.Combine(Path.GetTempPath(), "DeepSeekUpdate.cmd");
        var restart = string.IsNullOrEmpty(exe)
            ? string.Empty
            : $"\r\nstart \"\" \"{exe}\"";

        var script =
            "@echo off\r\n" +
            "timeout /t 2 /nobreak >nul\r\n" +
            $"\"{msiexec}\" /i \"{path}\" /qn /norestart" +
            restart +
            "\r\n";

        File.WriteAllText(scriptPath, script, Encoding.Default);

        var info = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            Arguments = $"/c \"\"{scriptPath}\"\""
        };

        Process.Start(info);
    }

    public static string NormalizeRepository(string? value)
    {
        value = (value ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase))
        {
            value = "https://" + value;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length >= 2)
            {
                value = segments[0] + "/" + segments[1];
            }
        }

        value = value.TrimEnd('/');
        if (value.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^4];
        }

        return Regex.IsMatch(value, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")
            ? value
            : string.Empty;
    }

    private static int CompareVersions(string left, string right)
    {
        var a = ParseVersion(left);
        var b = ParseVersion(right);
        var length = Math.Max(a.Length, b.Length);

        for (var i = 0; i < length; i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;

            if (x != y)
            {
                return x.CompareTo(y);
            }
        }

        return 0;
    }

    private static int[] ParseVersion(string value)
    {
        var cleaned = value.Trim().TrimStart('v', 'V');
        var suffix = cleaned.IndexOfAny(new[] { '-', '+' });
        if (suffix >= 0)
        {
            cleaned = cleaned[..suffix];
        }

        return cleaned
            .Split('.')
            .Select(part => int.TryParse(part, out var number) ? number : 0)
            .ToArray();
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "DeepSeek-Setup.msi" : name;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
