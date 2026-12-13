using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HonorPCHelper;

internal sealed class ApplicationUpdateService
{
    /// <summary>Аргумент запуска новой сборки: подождать выхода прежнего процесса.</summary>
    internal const string RestartArgument = "--restart-after";

    private const string BackupSuffix = ".old";

    private static readonly HttpClient Http = CreateHttpClient();

    private static string UpdateRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorPCHelper", "AppUpdates");

    internal Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);

    /// <summary>
    /// Проверяет последний релиз. Null - GitHub ответил не 2xx (502 прокси,
    /// 403 лимита запросов): проверка ничего не сказала о наличии обновления.
    /// </summary>
    internal async Task<ApplicationUpdateCheck?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        checkCancellation.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await Http.GetAsync(ReleaseChannel.Latest, checkCancellation.Token);
        if (!response.IsSuccessStatusCode)
        {
            AppLog.Info($"Application update check got no answer: {(int)response.StatusCode} ({response.ReasonPhrase})");
            return null;
        }
        await using var stream = await response.Content.ReadAsStreamAsync(checkCancellation.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: checkCancellation.Token);
        return ReleaseChannel.Parse(document.RootElement, CurrentVersion);
    }

    internal async Task DownloadAndRestartAsync(
        ApplicationUpdate update,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var updateDirectory = Path.Combine(UpdateRoot, update.Version.ToString());
        Directory.CreateDirectory(updateDirectory);
        var downloadedPath = Path.Combine(updateDirectory, "HonorPCHelper.exe");

        using (var response = await Http.GetAsync(update.DownloadUrl,
                   HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? update.Size;
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = new FileStream(
                downloadedPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            var buffer = new byte[81920];
            long written = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                written += read;
                if (written > update.Size)
                    throw new InvalidDataException(L.T("Файл превышает размер релиза.",
                        "Download exceeds the release size.", "下载超出发布文件大小。"));
                if (total > 0)
                    progress?.Report((int)Math.Clamp(written * 100 / total, 0, 100));
            }
        }

        await ValidateDownloadedApplicationAsync(downloadedPath, update, cancellationToken);
        PreloadReferencedAssemblies();
        cancellationToken.ThrowIfCancellationRequested();
        await ApplyUpdateAsync(downloadedPath, update.Sha256);
        Application.Exit();
    }

    internal static async Task ValidateDownloadedApplicationAsync(
        string path,
        ApplicationUpdate update,
        CancellationToken cancellationToken)
    {
        if (new FileInfo(path).Length != update.Size)
            throw new InvalidDataException(L.T(
                "Размер загруженного обновления не совпадает с размером файла релиза.",
                "The downloaded update size does not match the release asset.",
                "下载的更新大小与发布文件不匹配。"));

        await using (var stream = File.OpenRead(path))
        {
            if (stream.Length < 1024 * 1024 || stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
                throw new InvalidDataException(L.T(
                    "Загруженный файл обновления повреждён.",
                    "The downloaded update file is invalid.",
                    "下载的更新文件无效。"));
            stream.Position = 0;
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            if (!actualHash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T(
                    "Контрольная сумма обновления приложения не совпадает.",
                    "The application update checksum does not match.",
                    "应用程序更新校验和不匹配。"));
        }

        var fileVersionText = FileVersionInfo.GetVersionInfo(path).FileVersion;
        if (!TryParseVersion(fileVersionText, out var fileVersion)
            || fileVersion.Major != update.Version.Major
            || fileVersion.Minor != update.Version.Minor
            || fileVersion.Build != update.Version.Build)
            throw new InvalidDataException(L.T(
                "Версия загруженного приложения не совпадает с версией релиза.",
                "The downloaded application version does not match the release.",
                "下载的应用程序版本与发布版本不匹配。"));
    }

    /// <summary>
    /// Загружает все сборки, от которых зависит приложение. Single-file exe
    /// подгружает их из своего файла лениво, по пути запуска; после замены
    /// exe по этому пути уже другой файл, и первая же новая сборка - например,
    /// System.Diagnostics.Process для перезапуска - не загрузится.
    /// </summary>
    private static void PreloadReferencedAssemblies()
    {
        var loaded = new HashSet<string>(
            AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetName().Name ?? string.Empty),
            StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<Assembly>(AppDomain.CurrentDomain.GetAssemblies());
        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is null || !loaded.Add(reference.Name))
                    continue;
                try
                {
                    pending.Push(Assembly.Load(reference));
                }
                catch (Exception exception) when (exception is IOException or BadImageFormatException)
                {
                    // Сборки, которых нет в поставке, приложению и не нужны.
                }
            }
        }
    }

    /// <summary>
    /// Ставит новую сборку на место текущей. Переименовать работающий exe
    /// Windows разрешает, поэтому замена идёт прямо из этого процесса: ни
    /// вспомогательного скрипта, ни ожидания выхода приложения не нужно.
    /// Права администратора запрашиваются только там, где каталог приложения
    /// закрыт на запись, - например, если portable-файл лежит в Program Files.
    /// </summary>
    private async Task ApplyUpdateAsync(string downloadedPath, string sha256)
    {
        var targetPath = ResolveTargetPath();
        var backupPath = ChooseBackupPath(targetPath);
        var staged = $"{targetPath}.{Guid.NewGuid():N}.new";
        try
        {
            var elevated = false;
            try
            {
                await using var input = File.OpenRead(downloadedPath);
                await using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 81920, true);
                await input.CopyToAsync(output);
                output.Position = 0;
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(output));
                if (!hash.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Staged application checksum mismatch");
            }
            catch (UnauthorizedAccessException)
            {
                elevated = true;
            }

            if (elevated)
            {
                await ReplaceElevatedAsync(downloadedPath, targetPath, backupPath, staged, sha256);
                try { StartUpdatedApplication(); }
                catch
                {
                    await RunElevatedAsync(RestoreScript(targetPath, backupPath));
                    throw;
                }
            }
            else
            {
                UpdateFiles.ReplaceAndStart(staged, targetPath, backupPath, StartUpdatedApplication);
            }
        }
        finally { TryDeleteFile(staged); }

        HideBackup(backupPath);
        TryDeleteDirectory(Path.GetDirectoryName(downloadedPath));
    }

    /// <summary>
    /// Имя для прежней сборки. Обычно достаточно версии, но если файл прошлого
    /// обновления ещё занят, берём уникальное имя - иначе переименование
    /// сорвётся и приложение зря попросит права администратора.
    /// </summary>
    private string ChooseBackupPath(string targetPath)
    {
        var backupPath = $"{targetPath}.{CurrentVersion.ToString(3)}{BackupSuffix}";
        TryDeleteFile(backupPath);
        return File.Exists(backupPath)
            ? $"{targetPath}.{CurrentVersion.ToString(3)}-{Environment.TickCount64:x}{BackupSuffix}"
            : backupPath;
    }

    private static string ResolveTargetPath()
    {
        var targetPath = Environment.ProcessPath
            ?? throw new InvalidOperationException(L.T(
                "Не удалось определить путь к приложению.",
                "The application path is unavailable.",
                "无法确定应用程序路径。"));
        if (!string.Equals(Path.GetExtension(targetPath), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T(
                "Автообновление доступно только для собранного exe-файла.",
                "Automatic update is available only for the packaged exe.",
                "自动更新仅适用于打包后的 exe 文件。"));
        return targetPath;
    }

    private static string PsLiteral(string value) => "'" + value.Replace("'", "''") + "'";

    private static string RestoreScript(string target, string backup)
        => $"Move-Item -LiteralPath {PsLiteral(backup)} -Destination {PsLiteral(target)} -Force";

    private static Task ReplaceElevatedAsync(
        string downloadedPath, string target, string backup, string staged, string sha256)
    {
        // Copy and check the new file before moving the running exe. A failed
        // final rename must restore the old name in the same elevated process.
        var next = PsLiteral(staged);
        var script = $"Copy-Item -LiteralPath {PsLiteral(downloadedPath)} -Destination {next};"
            + "try {"
            + $"if ((Get-FileHash -LiteralPath {next} -Algorithm SHA256).Hash -ne {PsLiteral(sha256)}) "
            + "{ throw 'Update checksum mismatch' };"
            + $"Move-Item -LiteralPath {PsLiteral(target)} -Destination {PsLiteral(backup)};"
            + $"try {{ Move-Item -LiteralPath {next} -Destination {PsLiteral(target)} }} "
            + $"catch {{ {RestoreScript(target, backup)}; throw }} "
            + $"}} finally {{ Remove-Item -LiteralPath {next} -Force -ErrorAction SilentlyContinue }}";
        return RunElevatedAsync(script);
    }

    private static async Task RunElevatedAsync(string command)
    {
        var script = "$ErrorActionPreference='Stop';" + command;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        Process? started;
        try
        {
            started = Process.Start(startInfo);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            // Пользователь закрыл запрос UAC - это отказ, а не ошибка.
            throw new OperationCanceledException();
        }

        using var process = started
            ?? throw new InvalidOperationException(L.T(
                "Не удалось запустить обновление приложения.",
                "Could not start the application updater.",
                "无法启动应用程序更新程序。"));
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new IOException(L.T(
                "Не удалось заменить файл приложения.",
                "Could not replace the application file.",
                "无法替换应用程序文件。"));
    }

    /// <summary>
    /// Запускает обновлённую сборку. Прежний процесс ещё держит mutex
    /// единственного экземпляра, поэтому новая получает его pid и дожидается
    /// выхода. Запуск идёт из текущего процесса, так что новая копия
    /// наследует обычные права пользователя, а не права установщика.
    /// </summary>
    private static void StartUpdatedApplication()
    {
        var targetPath = ResolveTargetPath();
        var startInfo = new ProcessStartInfo(targetPath)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(targetPath) ?? string.Empty
        };
        startInfo.ArgumentList.Add(RestartArgument);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        _ = Process.Start(startInfo)
            ?? throw new InvalidOperationException(L.T(
                "Не удалось перезапустить приложение.",
                "Could not restart the application.",
                "无法重新启动应用程序。"));
    }

    /// <summary>Убирает следы прошлого обновления: прежний exe и скачанные файлы.</summary>
    internal static void RemoveUpdateLeftovers()
    {
        try
        {
            var targetPath = Environment.ProcessPath;
            var directory = targetPath is null ? null : Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                foreach (var leftover in Directory.EnumerateFiles(
                             directory, $"{Path.GetFileName(targetPath)}.*{BackupSuffix}"))
                    TryDeleteFile(leftover);
            TryDeleteDirectory(UpdateRoot);
        }
        catch (Exception exception)
        {
            AppLog.Error("Application update cleanup failed", exception);
        }
    }

    private static void HideBackup(string path)
    {
        try
        {
            if (File.Exists(path))
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string? path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool TryParseVersion(string? text, out Version version)
    {
        var value = (text ?? string.Empty).Trim().TrimStart('v', 'V');
        var suffix = value.IndexOfAny(['-', '+', ' ']);
        if (suffix >= 0)
            value = value[..suffix];
        return Version.TryParse(value, out version!);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HonorPCHelper/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
