using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Vyperia.Optimizer;

[DataContract]
internal sealed class ReleaseInfo
{
    [DataMember(Name = "tag_name")] public string Tag { get; private set; } = "";
    [DataMember(Name = "name")] public string? Name { get; private set; }
    [DataMember(Name = "assets")] public ReleaseAssets? Assets { get; private set; }
    internal string PlatformVersion { get; set; } = "";
    internal string? ChecksumUrl { get; set; }
}

[DataContract]
internal sealed class ReleaseAssets
{
    [DataMember(Name = "links")] public ReleaseLink[]? Links { get; private set; }
}

[DataContract]
internal sealed class ReleaseLink
{
    [DataMember(Name = "name")] public string Name { get; private set; } = "";
    [DataMember(Name = "url")] public string Url { get; private set; } = "";
}

internal static class UpdateCheck
{
    internal const string ProjectUrl = "https://gitlab.com/ltseverydayyou/vyperia-optimizer";
    internal const string ReleasesUrl = ProjectUrl + "/-/releases";
    private const string Endpoint = "https://gitlab.com/api/v4/projects/ltseverydayyou%2Fvyperia-optimizer/releases?per_page=20";
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 524288 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VyperiaOptimizer/" + DesktopIntegration.Version);
        return client;
    }

    internal static async Task<ReleaseInfo?> Latest()
    {
        ReleaseInfo? best = null;
        Version? highest = null;
        for (int page = 1; page <= 10; page++)
        {
            using var response = await Client.GetAsync(Endpoint + "&page=" + page).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) break;
            response.EnsureSuccessStatusCode();
            using Stream content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var releases = WindowsTools.ReadJson<ReleaseInfo[]>(content);
            foreach (var release in releases)
            {
                foreach (var link in release.Assets?.Links ?? Array.Empty<ReleaseLink>())
                {
                    if (!TryWindowsAsset(link.Name, link.Url, out var ver, out var checksum)) continue;
                    var parsed = ParseVersion(ver);
                    if (parsed is null || highest is not null && parsed <= highest) continue;
                    if (string.IsNullOrWhiteSpace(release.Tag)) continue;
                    release.PlatformVersion = ver;
                    release.ChecksumUrl = checksum;
                    best = release;
                    highest = parsed;
                }
            }
            if (releases.Length < 20) break;
        }
        return best;
    }

    internal static bool TryWindowsAsset(string name, string url, out string version, out string checksum)
    {
        version = checksum = "";
        if (!string.Equals(name, "Vyperia-Optimizer.exe", StringComparison.OrdinalIgnoreCase)) return false;
        var match = Regex.Match(url,
            @"^https://gitlab\.com/api/v4/projects/88913030/packages/generic/(?:vyperia-optimizer-windows|vyperia-optimizer)/(?<version>[0-9]+\.[0-9]+\.[0-9]+)(?:-r[0-9]+(?:-[a-zA-Z0-9]+)?)?/Vyperia-Optimizer\.exe$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        if (!match.Success) return false;
        version = match.Groups["version"].Value;
        checksum = url.Substring(0, url.LastIndexOf('/') + 1) + "SHA256SUMS.txt";
        return ParseVersion(version) is not null;
    }

    internal static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string clean = tag!.Trim();
        if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase)) clean = clean.Substring(1);
        int meta = clean.IndexOf('+');
        if (meta >= 0) clean = clean.Substring(0, meta);
        if (!Version.TryParse(clean, out var value)) return null;
        return new Version(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision));
    }

    internal static async Task<bool> HasSameVersionRebuild(ReleaseInfo release)
    {
        if (release.ChecksumUrl is null) return false;
        using var response = await Client.GetAsync(release.ChecksumUrl).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        response.EnsureSuccessStatusCode();
        string content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        var expected = Regex.Match(content, @"(?im)^([0-9a-f]{64})[ \t]+\*?Vyperia-Optimizer\.exe[ \t]*\r?$");
        if (!expected.Success) return false;
        using var sha = SHA256.Create();
        using var exe = File.OpenRead(DesktopIntegration.Executable);
        string current = BitConverter.ToString(sha.ComputeHash(exe)).Replace("-", "");
        return !string.Equals(current, expected.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
    }

    internal static string Page(ReleaseInfo release) => ReleasesUrl + "/" + Uri.EscapeDataString(release.Tag);
}
