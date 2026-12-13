using System.Net;
using System.Text.Json;

namespace HonorPCHelper;

public sealed class UpdateTests
{
    private static ApplicationUpdateCheck? Parse(string repo = "Wintego/Honor-PC-Helper",
        string tag = "v1.19.0", int hashLength = 64, bool prerelease = false)
    {
        var release = JsonSerializer.SerializeToElement(new
        {
            tag_name = tag,
            prerelease,
            assets = new[]
            {
                new
                {
                    name = "HonorPCHelper.exe",
                    browser_download_url = $"https://github.com/{repo}/releases/download/{tag}/HonorPCHelper.exe",
                    size = 31457280,
                    digest = "sha256:" + new string('f', hashLength)
                }
            }
        });
        return ReleaseChannel.Parse(release, new Version(1, 18, 0, 0));
    }

    [Fact]
    public void OnlyCompleteStableAssetsFromTheProjectAreOffered()
    {
        Assert.Equal(new Version(1, 19, 0), Parse()?.Update?.Version);
        Assert.Null(Parse(repo: "AnotherOwner/Honor-PC-Helper"));
        Assert.Null(Parse(hashLength: 0));
        Assert.Null(Parse(prerelease: true));
        Assert.Null(Parse(tag: "v1.20"));
        Assert.Null(Parse(tag: "v2.0.0-rc1"));
        Assert.Null(Parse(tag: "v1.18.0")!.Update);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, true)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(HttpStatusCode.BadGateway, false)]
    public async Task MissingStableReleaseIsDistinctFromFailedChecks(HttpStatusCode status, bool noStableRelease)
    {
        using var response = new HttpResponseMessage(status) { Content = new StringContent("not a release") };
        var check = await ReleaseChannel.ReadAsync(response, new Version(1, 18, 1), CancellationToken.None);
        if (noStableRelease)
            Assert.Same(ApplicationUpdateCheck.NoStableRelease, check);
        else
            Assert.Null(check);
    }

    [Fact]
    public async Task SuccessfulVersionCheckStillUsesTheStableChannel()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"tag_name":"v1.18.0","prerelease":false}""")
        };
        var check = await ReleaseChannel.ReadAsync(response, new Version(1, 18, 1), CancellationToken.None);
        Assert.Equal(new Version(1, 18, 0), check?.LatestVersion);
        Assert.Null(check?.Update);
    }

    [Fact]
    public void InconclusiveChecksKeepTheLastVerifiedUpdate()
    {
        var newer = Parse()!;
        var current = Parse(tag: "v1.18.0")!;
        try
        {
            ApplicationUpdateWatcher.Publish(newer);
            ApplicationUpdateWatcher.Publish(null);
            ApplicationUpdateWatcher.Publish(ApplicationUpdateCheck.NoStableRelease);
            Assert.NotNull(newer.Update);
            Assert.Equal(newer.Update, ApplicationUpdateWatcher.Available);
        }
        finally
        {
            ApplicationUpdateWatcher.Publish(current);
        }
        Assert.Null(ApplicationUpdateWatcher.Available);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedInstallOrRestartRestoresExecutable(bool stagedExists)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var exe = Path.Combine(folder.FullName, "test.exe");
            var staged = exe + ".new";
            var backup = exe + ".old";
            File.WriteAllText(exe, "old");
            if (stagedExists)
                File.WriteAllText(staged, "new");
            Assert.ThrowsAny<IOException>(() => UpdateFiles.ReplaceAndStart(staged, exe, backup,
                () => throw new IOException("Simulated launch failure")));
            Assert.Equal("old", File.ReadAllText(exe));
            Assert.False(File.Exists(backup));
        }
        finally { folder.Delete(true); }
    }
}
