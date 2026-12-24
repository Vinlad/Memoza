using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Memoza.App.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string? DownloadUrl,
    string? ReleasePageUrl,
    string StatusMessage);

public sealed class UpdateService
{
    // Replace with your actual GitHub username and repository name
    public const string GitHubOwner = "YOUR_GITHUB_USERNAME";
    public const string GitHubRepo = "Memoza";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Memoza", GetCurrentVersionString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static string GetCurrentVersionString()
    {
        var ver = Assembly.GetEntryAssembly()?.GetName().Version;
        return ver is null ? "2.0.0" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        var current = GetCurrentVersionString();
        if (GitHubOwner == "YOUR_GITHUB_USERNAME")
        {
            return new UpdateCheckResult(
                false, current, current, null, null,
                "Укажите репозиторий GitHub в UpdateService.cs");
        }

        try
        {
            var url = $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    false, current, current, null, null,
                    $"Не удалось проверить ({(int)resp.StatusCode})");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
            var cleanTag = tag.TrimStart('v', 'V').Trim();
            var htmlUrl = root.TryGetProperty("html_url", out var htmlEl) ? htmlEl.GetString() : null;

            string? setupUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                        asset.TryGetProperty("browser_download_url", out var dEl))
                    {
                        setupUrl = dEl.GetString();
                        break;
                    }
                }
            }

            if (Version.TryParse(cleanTag, out var latestVer) &&
                Version.TryParse(current, out var currentVer) &&
                latestVer > currentVer)
            {
                return new UpdateCheckResult(
                    true, current, cleanTag, setupUrl, htmlUrl,
                    $"Доступна v{cleanTag}");
            }

            return new UpdateCheckResult(
                false, current, string.IsNullOrWhiteSpace(cleanTag) ? current : cleanTag,
                null, htmlUrl, "Актуальная версия");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                false, current, current, null, null,
                $"Ошибка сети: {ex.Message}");
        }
    }

    public async Task<bool> DownloadAndRunInstallerAsync(
        string downloadUrl,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        try
        {
            var tempFile = Path.Combine(Path.GetTempPath(), $"MemozaSetup_{Guid.NewGuid():N}.exe");
            using var resp = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength ?? -1L;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(tempFile);

            var buffer = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                readTotal += read;
                if (total > 0)
                    progress?.Report((int)Math.Clamp(readTotal * 100 / total, 0, 100));
            }
            dst.Close();

            Process.Start(new ProcessStartInfo
            {
                FileName = tempFile,
                Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
