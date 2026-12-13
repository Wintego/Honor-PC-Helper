using System.Net;
using System.Text.Json;

namespace HonorPCHelper;

internal sealed record ApplicationUpdate(
    Version Version, Uri DownloadUrl, Uri ReleasePageUrl, long Size, string Sha256);

internal sealed record ApplicationUpdateCheck(Version? LatestVersion, ApplicationUpdate? Update)
{
    // A repository with only prereleases has no /releases/latest entry.
    internal static readonly ApplicationUpdateCheck NoStableRelease = new(null, null);
}

/// <summary>Accept stable Windows assets from the project's release feed.</summary>
internal static class ReleaseChannel
{
    internal const string Repository = "Wintego/Honor-PC-Helper";
    private const string AssetName = "HonorPCHelper.exe";
    internal static readonly Uri Latest = new($"https://api.github.com/repos/{Repository}/releases/latest");

    internal static async Task<ApplicationUpdateCheck?> ReadAsync(
        HttpResponseMessage response, Version current, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (response.StatusCode == HttpStatusCode.NotFound)
            return ApplicationUpdateCheck.NoStableRelease;
        if (!response.IsSuccessStatusCode)
        {
            AppLog.Info($"Application update check got no answer: {(int)response.StatusCode} ({response.ReasonPhrase})");
            return null;
        }
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return Parse(document.RootElement, current);
    }

    internal static ApplicationUpdateCheck? Parse(JsonElement release, Version current)
    {
        if (!release.TryGetProperty("tag_name", out var tagElement)
            || tagElement.GetString() is not { Length: > 1 } tag
            || tag[0] != 'v' || !Version.TryParse(tag.AsSpan(1), out var version)
            || version.Build < 0 || version.Revision >= 0 || tag != $"v{version}"
            || IsSet(release, "prerelease") || IsSet(release, "draft"))
            return null;

        if (version <= current)
            return new ApplicationUpdateCheck(version, null);

        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        var expectedUrl = $"https://github.com/{Repository}/releases/download/{tag}/{AssetName}";
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var name) || name.GetString() != AssetName
                || !asset.TryGetProperty("browser_download_url", out var url)
                || !string.Equals(url.GetString(), expectedUrl, StringComparison.OrdinalIgnoreCase)
                || !asset.TryGetProperty("size", out var size) || !size.TryGetInt64(out var bytes) || bytes <= 0
                || !asset.TryGetProperty("digest", out var digest)
                || digest.GetString() is not { Length: 71 } hash
                || !hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                || !hash[7..].All(Uri.IsHexDigit))
                continue;

            var page = new Uri($"https://github.com/{Repository}/releases/tag/{tag}");
            return new(version, new(version, new Uri(expectedUrl), page, bytes, hash[7..]));
        }

        // The asset may still be uploading. Keep the previous successful check.
        return null;
    }

    private static bool IsSet(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
}

internal static class UpdateFiles
{
    // The old binary is still running. Windows lets us rename it. First stage
    // the complete new file on the target volume so a failed copy is harmless.
    internal static void ReplaceAndStart(string staged, string target, string backup, Action start)
    {
        File.Move(target, backup);
        var installed = false;
        try
        {
            File.Move(staged, target);
            installed = true;
            start();
        }
        catch
        {
            if (installed)
                File.Move(target, staged);
            File.Move(backup, target);
            throw;
        }
    }
}
