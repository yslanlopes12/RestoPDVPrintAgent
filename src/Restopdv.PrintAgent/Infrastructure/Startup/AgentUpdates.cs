using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Restopdv.PrintAgent.Infrastructure.Startup;

internal sealed record AgentRelease(string Version, long AssetId, long Size, string Sha256);

internal static class AgentUpdates
{
    private const string Api = "https://api.github.com/repos/yslanlopes12/RestoPDVPrintAgent/releases";
    internal const string AssetName = "Restopdv.PrintAgent-win-x64.exe";
    private const long MaxBytes = 256 * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });
    internal static string InstalledPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Restopdv.PrintAgent", "Aplicativo", "Restopdv.PrintAgent.exe");
    internal static string CurrentVersion => typeof(AgentUpdates).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    internal static bool IsInstaller(string path) => Regex.IsMatch(Path.GetFileName(path),
        @"^Restopdv\.PrintAgent-win-x64(?: \(\d+\))?\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static async Task<AgentRelease?> CheckAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var request = Request(new Uri(Api + "/latest"), "application/vnd.github+json");
        using var response = await Http.SendAsync(request, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        return ReadRelease(json.RootElement, CurrentVersion);
    }

    internal static AgentRelease? ReadRelease(JsonElement release, string currentVersion)
    {
        var tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            tag is null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var offered) ||
            offered.Build < 0 || offered.Revision >= 0 ||
            !Version.TryParse(currentVersion.Split('-')[0], out var current) ||
            offered < current || (offered == current && !currentVersion.Contains('-'))) return null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != AssetName) continue;
            var id = asset.GetProperty("id").GetInt64();
            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            if (id > 0 && size > 0 && size <= MaxBytes && digest is { Length: 71 } &&
                digest.StartsWith("sha256:", StringComparison.Ordinal) && digest[7..].All(Uri.IsHexDigit))
                return new AgentRelease(tag[1..], id, size, digest[7..]);
        }
        throw new InvalidDataException("A versão publicada está sem um executável verificável.");
    }

    internal static async Task<string> DownloadAsync(AgentRelease release, IProgress<int> progress)
    {
        var folder = Path.Combine(Path.GetDirectoryName(InstalledPath)!, "Atualizacoes");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".exe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            using var request = Request(new Uri($"{Api}/assets/{release.AssetId}"), "application/octet-stream");
            using var initial = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var target = initial.Headers.Location;
            using var redirected = (int)initial.StatusCode is >= 300 and < 400 && target is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true } &&
                target.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com"
                ? await Http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, timeout.Token) : null;
            var response = redirected ?? initial;
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long count = 0;
                var reported = -1;
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    count += read;
                    if (count > release.Size) throw new InvalidDataException("Tamanho do pacote inválido.");
                    await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    var percent = (int)(count * 100 / release.Size);
                    if (percent != reported) progress.Report(reported = percent);
                }
            }
            await VerifyAsync(path, release, timeout.Token);
            return path;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    internal static async Task VerifyAsync(string path, AgentRelease release, CancellationToken cancellationToken = default)
    {
        await using var file = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
        if (file.Length != release.Size || !hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase) ||
            FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+')[0] != release.Version)
            throw new InvalidDataException("O executável não corresponde à versão publicada.");
    }

    private static HttpRequestMessage Request(Uri uri, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("Restopdv-PrintAgent/1.0");
        request.Headers.Accept.ParseAdd(accept);
        return request;
    }

    internal static Process Start(string executable, params string[] args)
    {
        var options = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (var arg in args) options.ArgumentList.Add(arg);
        return Process.Start(options) ?? throw new IOException("Não foi possível iniciar o Print Agent.");
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
