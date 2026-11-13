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
}

internal static class UpdateCheck
{
    internal const string ProjectUrl = "https://gitlab.com/ltseverydayyou/vyperia-optimizer";
    internal const string ReleasesUrl = ProjectUrl + "/-/releases";
    private const string Endpoint = "https://gitlab.com/api/v4/projects/ltseverydayyou%2Fvyperia-optimizer/releases/permalink/latest";
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 524288 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VyperiaOptimizer/" + DesktopIntegration.Version);
        return client;
    }

    internal static async Task<ReleaseInfo?> Latest()
    {
        using var response = await Client.GetAsync(Endpoint).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using Stream content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        var release = WindowsTools.ReadJson<ReleaseInfo>(content);
        if (ParseVersion(release.Tag) is null)
            throw new InvalidOperationException("GitLab returned a release tag Vyperia could not compare.");
        return release;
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
        using var response = await Client.GetAsync(Page(release) + "/downloads/SHA256SUMS.txt").ConfigureAwait(false);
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
