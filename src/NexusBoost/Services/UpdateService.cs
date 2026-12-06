using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NexusBoost.Services;

public sealed class UpdateService
{
    public const string OfficialRepository = "LeonardoVenom1k/NexusBoost";
    public const string ReleasesUrl = "https://github.com/LeonardoVenom1k/NexusBoost/releases";
    private static readonly HttpClient Client = CreateClient();

    public async Task<UpdatePackage?> CheckAndDownloadAsync(string repository)
    {
        var slug = NormalizeRepository(repository);
        if (slug is null) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{slug}/releases/latest");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new HttpRequestException("O repositório ainda não possui uma versão pública.", null, response.StatusCode);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("O GitHub limitou temporariamente as verificações. Aguarde alguns minutos e tente novamente.", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync();
        var release = await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, JsonOptions())
            ?? throw new InvalidOperationException("O GitHub retornou uma versão inválida.");
        if (!TryParseVersion(release.TagName, out var latest) || latest <= CurrentVersion()) return null;
        var asset = release.Assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && a.Name.Contains("NexusBoost", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("A versão nova não possui um executável NexusBoost compatível.");
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusBoost", "Updates", latest.ToString());
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, Path.GetFileName(asset.Name));
        await using (var download = await Client.GetStreamAsync(asset.DownloadUrl))
        await using (var file = File.Create(destination))
            await download.CopyToAsync(file);
        if (!string.IsNullOrWhiteSpace(asset.Digest) && asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var expected = asset.Digest[7..];
            await using var downloadedFile = File.OpenRead(destination);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(downloadedFile));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(destination);
                throw new InvalidOperationException("A atualização baixada não passou na validação de segurança.");
            }
        }
        return new(latest, destination);
    }

    public void BeginInstall(UpdatePackage package)
    {
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("Executável atual não localizado.");
        if (Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A atualização automática só funciona no executável publicado.");
        var helper = Path.Combine(Path.GetTempPath(), $"NexusBoost-Updater-{Guid.NewGuid():N}.exe");
        File.Copy(current, helper, true);
        _ = Process.Start(new ProcessStartInfo(helper, $"--install-update \"{package.DownloadedPath}\" \"{current}\" {Environment.ProcessId}")
        {
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        }) ?? throw new InvalidOperationException("Não foi possível iniciar o instalador da atualização.");
    }

    public static async Task InstallAsHelperAsync(string downloadedPath, string currentPath, int processId)
    {
        await WaitForExitAsync(processId);
        var destination = currentPath;
        var backup = currentPath + ".previous";
        if (File.Exists(backup)) File.Delete(backup);
        if (File.Exists(currentPath)) File.Move(currentPath, backup);
        try
        {
            File.Move(downloadedPath, destination, true);
            File.Delete(backup);
        }
        catch
        {
            if (!File.Exists(currentPath) && File.Exists(backup)) File.Move(backup, currentPath);
            throw;
        }
        var helperPath = Environment.ProcessPath!;
        var helperPid = Environment.ProcessId;
        _ = Process.Start(new ProcessStartInfo(destination, $"--cleanup-updater \"{helperPath}\" {helperPid}") { UseShellExecute = true })
            ?? throw new InvalidOperationException("A nova versão não pôde ser iniciada.");
    }

    public static async Task CleanupHelperAsync(string helperPath, int helperPid)
    {
        await WaitForExitAsync(helperPid);
        try { File.Delete(helperPath); } catch { }
    }

    private static async Task WaitForExitAsync(int processId)
    {
        try { using var process = Process.GetProcessById(processId); await process.WaitForExitAsync(); }
        catch (ArgumentException) { }
    }

    private static Version CurrentVersion() => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);
    private static bool TryParseVersion(string tag, out Version version) => Version.TryParse(tag.Trim().TrimStart('v', 'V').Split('-')[0], out version!);
    private static string? NormalizeRepository(string value)
    {
        value = value.Trim().TrimEnd('/');
        var match = Regex.Match(value, @"(?:https?://github\.com/)?(?<slug>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)$", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["slug"].Value.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? match.Groups["slug"].Value[..^4] : match.Groups["slug"].Value : null;
    }
    private static HttpClient CreateClient() { var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) }; client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NexusBoost", "1.9.1")); client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json")); return client; }
    private static JsonSerializerOptions JsonOptions() => new() { PropertyNameCaseInsensitive = true };
    private sealed record GitHubRelease([property: System.Text.Json.Serialization.JsonPropertyName("tag_name")] string TagName, [property: System.Text.Json.Serialization.JsonPropertyName("assets")] IReadOnlyList<GitHubAsset> Assets);
    private sealed record GitHubAsset([property: System.Text.Json.Serialization.JsonPropertyName("name")] string Name, [property: System.Text.Json.Serialization.JsonPropertyName("browser_download_url")] string DownloadUrl, [property: System.Text.Json.Serialization.JsonPropertyName("digest")] string? Digest);
}

public sealed record UpdatePackage(Version Version, string DownloadedPath);
