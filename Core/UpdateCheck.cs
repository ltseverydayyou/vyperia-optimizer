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
    [DataMember(Name = "assets")] public ReleaseLink[]? Assets { get; private set; }
    internal string PlatformVersion { get; set; } = "";
    [DataMember(Name = "prerelease")] public bool Prerelease { get; private set; }
    [DataMember(Name = "draft")] public bool Draft { get; private set; }
    internal string Digest { get; set; } = "";
}

[DataContract]
internal sealed class ReleaseLink
{
    [DataMember(Name = "name")] public string Name { get; private set; } = "";
    [DataMember(Name = "state")] public string State { get; private set; } = "";
    [DataMember(Name = "digest")] public string? Digest { get; private set; }
    [DataMember(Name = "browser_download_url")] public string Url { get; private set; } = "";
}

internal static class UpdateCheck
{
    internal const string ProjectUrl = "https://github.com/ltseverydayyou/vyperia-optimizer";
    internal const string ReleasesUrl = ProjectUrl + "/releases";
    private const string Endpoint = "https://api.github.com/repos/ltseverydayyou/vyperia-optimizer/releases?per_page=20";
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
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
                if (release.Draft || release.Prerelease || string.IsNullOrEmpty(release.Tag)) continue;
                var match = Regex.Match(release.Tag, @"\Av?(\d+\.\d+\.\d+)(-windows)?\z");
                if (!match.Success) continue;
                var ver = match.Groups[1].Value;
                var parsed = ParseVersion(ver);
                if (parsed is null || highest is not null && (parsed < highest ||
                    parsed == highest && (!match.Groups[2].Success || best!.Tag.EndsWith("-windows", StringComparison.Ordinal)))) continue;
                foreach (var link in release.Assets ?? Array.Empty<ReleaseLink>())
                {
                    if (link.Name != "Vyperia-Optimizer.exe" || link.State != "uploaded" ||
                        link.Url != ReleasesUrl + "/download/" + release.Tag + "/" + link.Name ||
                        link.Digest is null || !Regex.IsMatch(link.Digest, @"\Asha256:[a-f0-9]{64}\z")) continue;
                    release.PlatformVersion = ver;
                    release.Digest = link.Digest.Substring(7);
                    best = release;
                    highest = parsed;
                    break;
                }
            }
            if (releases.Length < 20) break;
        }
        return best;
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

    internal static Task<bool> HasSameVersionRebuild(ReleaseInfo release) => Task.Run(() =>
    {
        if (string.IsNullOrEmpty(release.Digest)) return false;
        using var sha = SHA256.Create();
        using var exe = File.OpenRead(DesktopIntegration.Executable);
        string current = BitConverter.ToString(sha.ComputeHash(exe)).Replace("-", "");
        return !string.Equals(current, release.Digest, StringComparison.OrdinalIgnoreCase);
    });

    internal static string Page(ReleaseInfo release) => ReleasesUrl + "/tag/" + Uri.EscapeDataString(release.Tag);
}
