using System.Net.Http;
using System.Security.Cryptography;

namespace ChaosLens;

internal sealed record ReleaseInfo(Version Version, string Url, long Size, string Digest);

internal static class AppUpdates
{
    const string Repo = "psiu7217/ChaosLens";
    const string Asset = "ChaosLens-Setup.exe";
    static readonly HttpClient Http = new(new HttpClientHandler { UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1_000_000
    };
    public static readonly Version Current = Version.Parse(typeof(AppUpdates).Assembly.GetName().Version!.ToString(3));
    public static readonly string Folder = Path.Combine(Home, "updates");

    static AppUpdates()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("ChaosLens/" + Current);
    }

    public static async Task<ReleaseInfo?> Check(Version installed, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token), installed);
    }

    internal static ReleaseInfo? Parse(string json, Version installed)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;
        string? tag = root.GetProperty("tag_name").GetString();
        if (tag == null || !Regex.IsMatch(tag, @"^v\d{1,5}\.\d{1,5}\.\d{1,5}\z") ||
            !Version.TryParse(tag[1..], out var version) || version <= installed) return null;
        string url = $"https://github.com/{Repo}/releases/download/{tag}/{Asset}";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != Asset || asset.GetProperty("state").GetString() != "uploaded" ||
                asset.GetProperty("browser_download_url").GetString() != url) continue;
            var digest = asset.GetProperty("digest").GetString();
            long size = asset.GetProperty("size").GetInt64();
            if (size is > 0 and <= 400_000_000 && digest != null && Regex.IsMatch(digest, @"^sha256:[a-fA-F0-9]{64}\z"))
                return new(version, url, size, digest[7..]);
        }
        throw new InvalidDataException("Нет проверенного установщика для этой версии.");
    }

    public static async Task<string> Download(ReleaseInfo release, IProgress<int> progress, CancellationToken token)
    {
        using var response = await Http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != release.Size) throw new InvalidDataException();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await SaveVerified(stream, Folder, release, progress, token);
    }

    internal static async Task<string> SaveVerified(Stream source, string folder, ReleaseInfo release, IProgress<int> progress, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"ChaosLens-{Guid.NewGuid():N}.exe");
        string temp = file + ".part";
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                long total = 0;
                int percent = -1;
                int count;
                while ((count = await source.ReadAsync(buffer, token)) != 0)
                {
                    total += count;
                    if (total > release.Size) throw new InvalidDataException();
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    int next = (int)(100 * total / release.Size);
                    if (percent != next) progress.Report(percent = next);
                }
                if (total != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, file);
            return file;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var path in Directory.EnumerateFiles(Folder, "ChaosLens-*"))
                if (Regex.IsMatch(Path.GetFileName(path), @"^ChaosLens-[0-9a-f]{32}\.exe(\.part)?\z"))
                    try { File.Delete(path); } catch (IOException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
