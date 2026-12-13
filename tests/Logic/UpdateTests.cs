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
