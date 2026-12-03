using System.Buffers;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TeleMonocle.Desktop.Platforms;

internal sealed record ReleaseUpdate(Version Version, Uri Download, long Size, byte[] Hash)
{
    public Uri Page => new($"{GitHubUpdates.Repository}/releases/tag/v{Version}");
}

internal static class GitHubUpdates
{
    internal const string Repository = "https://github.com/CWXDEV/TeleMonocle";
    private const string AssetName = "TeleMonocle-win-x64-aot.zip";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };

    internal static async Task<ReleaseUpdate?> CheckAsync(Version current, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/CWXDEV/TeleMonocle/releases?per_page=30");
        request.Headers.UserAgent.ParseAdd("TeleMonocle-UpdateCheck");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Client.SendAsync(request, cancellation);
        response.EnsureSuccessStatusCode();
        using var json = await response.Content.ReadAsStreamAsync(cancellation);
        return await ReadReleasesAsync(json, current, cancellation);
    }

    internal static async Task<ReleaseUpdate?> ReadReleasesAsync(Stream json, Version current, CancellationToken cancellation)
    {
        var releases = await JsonSerializer.DeserializeAsync(json, ReleaseJsonContext.Default.GitHubReleaseArray, cancellation)
            ?? throw new InvalidDataException("GitHub returned an empty release list.");
        ReleaseUpdate? newest = null;
        foreach (var release in releases)
        {
            if (release.Draft || release.Tag is not { } tag || !tag.StartsWith('v') ||
                !Version.TryParse(tag.AsSpan(1), out var version) || version.Build < 0 || version.Revision >= 0 ||
                tag != $"v{version}" || version <= (newest?.Version ?? current)) continue;

            foreach (var asset in release.Assets ?? [])
            {
                var url = $"{Repository}/releases/download/{tag}/{AssetName}";
                if (asset.Name != AssetName || asset.State != "uploaded" || asset.Size is <= 0 or > 512 * 1024 * 1024 ||
                    asset.Url != url || asset.Digest is not { Length: 71 } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal)) continue;
                var hash = new byte[32];
                if (Convert.FromHexString(digest.AsSpan(7), hash, out _, out _) != OperationStatus.Done) continue;
                newest = new(version, new Uri(url), asset.Size, hash);
                break;
            }
        }
        return newest;
    }

    internal static async Task DownloadAsync(ReleaseUpdate update, string path, IProgress<int> progress, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        using var response = await Client.GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await CopyVerifiedAsync(source, destination, update, progress, timeout.Token);
    }

    internal static async Task CopyVerifiedAsync(Stream source, Stream destination, ReleaseUpdate update,
        IProgress<int>? progress, CancellationToken cancellation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        var percent = -1;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(), cancellation)) > 0)
        {
            total += read;
            if (total > update.Size) throw new InvalidDataException("The update download is larger than GitHub listed.");
            hash.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellation);
            var nextPercent = (int)(100 * total / update.Size);
            if (nextPercent != percent)
            {
                percent = nextPercent;
                progress?.Report(percent);
            }
        }
        if (total != update.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), update.Hash))
            throw new InvalidDataException("The update download did not match the SHA-256 checksum from GitHub.");
    }
}

internal sealed record GitHubRelease([property: JsonPropertyName("tag_name")] string? Tag, bool Draft, GitHubAsset[]? Assets);
internal sealed record GitHubAsset(string? Name, string? State, long Size, string? Digest,
    [property: JsonPropertyName("browser_download_url")] string? Url);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GitHubRelease[]))]
internal sealed partial class ReleaseJsonContext : JsonSerializerContext;
