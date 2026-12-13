using HonorPCHelper;

internal static partial class Program
{
    private static async Task VerifyPackageAsync(string path)
    {
        var file = new FileInfo(path);
        var checksum = (await File.ReadAllTextAsync(file.FullName + ".sha256")).Split(' ')[0];
        var current = new ApplicationUpdateService().CurrentVersion;
        var version = new Version(current.ToString(3));
        var release = new ApplicationUpdate(version, ReleaseChannel.Latest, ReleaseChannel.Latest, file.Length, checksum);

        Task Validate(ApplicationUpdate metadata)
            => ApplicationUpdateService.ValidateDownloadedApplicationAsync(file.FullName, metadata, CancellationToken.None);
        async Task RequireFailure(ApplicationUpdate metadata)
        {
            try { await Validate(metadata); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Mismatched release metadata was accepted");
        }

        await Validate(release);
        await RequireFailure(release with { Size = file.Length + 1 });
        await RequireFailure(release with { Sha256 = new string('0', 64) });
        await RequireFailure(release with { Version = new Version(version.Major + 1, 0, 0) });
        Console.WriteLine($"Release v{version}: {file.Length} bytes, SHA-256 and Windows file version verified.");
        Console.WriteLine("Incorrect hash, size and version rejected.");
    }
}
