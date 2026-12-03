using System.Buffers;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace TeleMonocle.Desktop.Platforms;

internal sealed record ReleaseUpdate(Version Version, Uri Download, long Size, byte[] Hash)
{
    public Uri Page => new($"{GitHubUpdates.Repository}/releases/tag/v{Version}");
}

internal static class GitHubUpdates
{
    internal const string Repository = "https://github.com/CWXDEV/TeleMonocle";
    private const string AssetName = "TeleMonocle-win-x64-aot.zip";
    private const string TagUrl = Repository + "/releases/tag/v";
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    internal static Task<ReleaseUpdate?> CheckAsync(Version current, CancellationToken cancellation) =>
        CheckAsync(Client, current, cancellation);

    internal static async Task<ReleaseUpdate?> CheckAsync(HttpClient client, Version current, CancellationToken cancellation)
    {
        using var feed = await client.GetAsync($"{Repository}/releases.atom", cancellation);
        feed.EnsureSuccessStatusCode();
        using var stream = await feed.Content.ReadAsStreamAsync(cancellation);
        foreach (var version in await ReadVersionsAsync(stream, current, cancellation))
        {
            var download = new Uri($"{Repository}/releases/download/v{version}/{AssetName}");
            using var response = await client.GetAsync(download.AbsoluteUri + ".update.json", cancellation);
            // A tag can appear in the feed before its downloadable release is public.
            if (response.StatusCode == HttpStatusCode.NotFound) continue;
            response.EnsureSuccessStatusCode();
            using var json = await response.Content.ReadAsStreamAsync(cancellation);
            var metadata = await JsonSerializer.DeserializeAsync(json, ReleaseJsonContext.Default.UpdateAsset, cancellation);
            if (metadata is not { Size: > 0 and <= 512 * 1024 * 1024, Sha256: { Length: 64 } digest })
                throw new InvalidDataException("The release is missing valid update metadata.");
            var hash = new byte[32];
            if (Convert.FromHexString(digest, hash, out _, out _) != OperationStatus.Done)
                throw new InvalidDataException("The release has an invalid SHA-256 checksum.");
            return new(version, download, metadata.Size, hash);
        }
        return null;
    }

    private static async Task<IEnumerable<Version>> ReadVersionsAsync(Stream stream, Version current, CancellationToken cancellation)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 2 * 1024 * 1024
        });
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellation);
        XNamespace atom = "http://www.w3.org/2005/Atom";
        if (document.Root is not { } root || root.Name != atom + "feed")
            throw new InvalidDataException("GitHub returned an invalid release feed.");

        var versions = new HashSet<Version>();
        foreach (var link in root.Elements(atom + "entry").Elements(atom + "link"))
            if ((string?)link.Attribute("href") is { } url && url.StartsWith(TagUrl, StringComparison.Ordinal) &&
                Version.TryParse(url.AsSpan(TagUrl.Length), out var version) && version.Build >= 0 && version.Revision < 0 &&
                url == TagUrl + version && version > current)
                versions.Add(version);
        return versions.OrderDescending();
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
            if (total > update.Size) throw new InvalidDataException("The update download is larger than the release metadata lists.");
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
            throw new InvalidDataException("The update download did not match the release size or SHA-256 checksum.");
    }
}

internal sealed record UpdateAsset(long Size, string? Sha256);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UpdateAsset))]
internal sealed partial class ReleaseJsonContext : JsonSerializerContext;
