using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HonorPCHelper;

internal sealed record ApplicationUpdate(
    Version Version,
    Uri DownloadUrl,
    Uri ReleasePageUrl,
    long Size,
    string? Sha256);

internal sealed record ApplicationUpdateCheck(
    Version? LatestVersion,
    ApplicationUpdate? Update);

internal sealed class ApplicationUpdateService
{
    /// <summary>Аргумент запуска новой сборки: подождать выхода прежнего процесса.</summary>
    internal const string RestartArgument = "--restart-after";

    private const string BackupSuffix = ".old";

    private const string Repository = "Wintego/Honor-PC-Helper";
    private const string AssetName = "HonorPCHelper.exe";

    private static readonly Uri LatestReleaseApi =
        new($"https://api.github.com/repos/{Repository}/releases/latest");

    private static readonly Uri LatestReleasePage =
        new($"https://github.com/{Repository}/releases/latest");

    // Через туннель, который включают как системный прокси, GitHub доступен и
    // там, где напрямую не открывается. Каталог драйверов HONOR, наоборот,
    // всегда читается напрямую: см. DriverUpdateService.
    private static readonly HttpClient DirectHttp = CreateHttpClient(useProxy: false);
    private static readonly HttpClient ProxyHttp = CreateHttpClient(useProxy: true);

    // Прокси, который принял соединение и молчит, не должен съесть всё время
    // проверки: остаток нужен прямой попытке.
    private static readonly TimeSpan ProxyAttemptTimeout = TimeSpan.FromSeconds(12);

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
        using var response = await GetAsync(LatestReleaseApi, checkCancellation.Token);
        if (!response.IsSuccessStatusCode)
        {
            AppLog.Info($"Application update check got no answer: {(int)response.StatusCode} ({response.ReasonPhrase})");
            return null;
        }
        await using var stream = await response.Content.ReadAsStreamAsync(checkCancellation.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: checkCancellation.Token);
        var root = document.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        if (!TryParseVersion(tag, out var latestVersion))
            return new ApplicationUpdateCheck(null, null);
        if (latestVersion <= CurrentVersion)
            return new ApplicationUpdateCheck(latestVersion, null);

        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True
            || root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
            return new ApplicationUpdateCheck(latestVersion, null);

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return new ApplicationUpdateCheck(latestVersion, null);
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var name)
                || !string.Equals(name.GetString(), AssetName, StringComparison.OrdinalIgnoreCase))
                continue;

            // Ответ API - единственный источник адреса, размера и хеша, поэтому
            // принимается только ассет этого репозитория по точному адресу
            // и только с размером и SHA-256: без них проверять загрузку нечем.
            var expectedUrl = $"https://github.com/{Repository}/releases/download/{tag}/{AssetName}";
            var downloadText = asset.TryGetProperty("browser_download_url", out var downloadElement)
                ? downloadElement.GetString()
                : null;
            var size = asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var value)
                ? value
                : 0;
            var digest = asset.TryGetProperty("digest", out var digestElement)
                ? digestElement.GetString()
                : null;
            var sha256 = digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true
                ? digest[7..]
                : null;
            if (!string.Equals(downloadText, expectedUrl, StringComparison.OrdinalIgnoreCase)
                || size <= 0
                || sha256 is not { Length: 64 } || !sha256.All(char.IsAsciiHexDigit))
            {
                AppLog.Info($"Application update {tag} ignored: unexpected asset metadata ({downloadText}, size {size}, digest {digest ?? "none"})");
                return new ApplicationUpdateCheck(latestVersion, null);
            }

            var pageText = root.TryGetProperty("html_url", out var page) ? page.GetString() : null;
            var releasePage = Uri.TryCreate(pageText, UriKind.Absolute, out var pageUrl)
                && pageUrl.Scheme == Uri.UriSchemeHttps
                && pageUrl.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                    ? pageUrl
                    : LatestReleasePage;
            return new ApplicationUpdateCheck(latestVersion,
                new ApplicationUpdate(latestVersion, new Uri(expectedUrl), releasePage, size, sha256));
        }
        return new ApplicationUpdateCheck(latestVersion, null);
    }

    internal async Task DownloadAndRestartAsync(
        ApplicationUpdate update,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var updateDirectory = Path.Combine(UpdateRoot, update.Version.ToString());
        Directory.CreateDirectory(updateDirectory);
        var downloadedPath = Path.Combine(updateDirectory, "HonorPCHelper.exe");

        using (var response = await GetAsync(update.DownloadUrl, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            var total = update.Size;
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = new FileStream(
                downloadedPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            var buffer = new byte[81920];
            long written = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                written += read;
                // Файл больше заявленного - это не тот ассет; дальше качать незачем.
                if (written > update.Size)
                    throw new InvalidDataException(L.T(
                        "Размер загруженного обновления не совпадает с размером файла релиза.",
                        "The downloaded update size does not match the release asset.",
                        "下载的更新大小与发布文件不匹配。"));
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                if (total > 0)
                    progress?.Report((int)Math.Clamp(written * 100 / total, 0, 100));
            }
        }

        await ValidateDownloadedApplicationAsync(downloadedPath, update, cancellationToken);
        PreloadReferencedAssemblies();
        await ApplyUpdateAsync(downloadedPath, update.Sha256!, cancellationToken);
        StartUpdatedApplication();
        Application.Exit();
    }

    /// <summary>
    /// Запрос идёт через системный прокси Windows (или из HTTPS_PROXY, если
    /// переменная задана: таков порядок в .NET), а если тот не настроен,
    /// не отвечает или не пустил к GitHub - напрямую. Маршрут на доверие
    /// к файлу не влияет: размер и SHA-256 проверяются в обоих случаях.
    /// </summary>
    private static async Task<HttpResponseMessage> GetAsync(Uri url, CancellationToken cancellationToken)
    {
        // Не в UI-потоке: ради PAC-скрипта Windows может обратиться к сети.
        // Дальше тоже: HttpClient спрашивает прокси ещё раз, уже сам.
        var proxy = await Task.Run(() => FindSystemProxy(url), cancellationToken).ConfigureAwait(false);
        if (proxy is not null)
        {
            try
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(ProxyAttemptTimeout);
                var response = await ProxyHttp.GetAsync(
                    url, HttpCompletionOption.ResponseHeadersRead, attempt.Token).ConfigureAwait(false);
                // Лимит запросов GitHub считает по адресу, а у выхода из туннеля
                // он общий с другими людьми. Свой адрес может быть ещё свободен.
                if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
                    return response;

                AppLog.Info($"{url.Host} answered {(int)response.StatusCode} through the system proxy, connecting directly");
                response.Dispose();
            }
            catch (Exception exception) when (
                exception is HttpRequestException or OperationCanceledException
                && !cancellationToken.IsCancellationRequested)
            {
                AppLog.Info($"The system proxy {proxy.Authority} did not reach {url.Host} ({exception.Message}), connecting directly");
            }
        }

        return await DirectHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
    }

    private static Uri? FindSystemProxy(Uri url)
    {
        try
        {
            var proxy = HttpClient.DefaultProxy;
            return proxy.IsBypassed(url) || proxy.GetProxy(url) is not { } address || address == url
                ? null
                : address;
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not read the system proxy settings: {exception.Message}");
            return null;
        }
    }

    private static async Task ValidateDownloadedApplicationAsync(
        string path,
        ApplicationUpdate update,
        CancellationToken cancellationToken)
    {
        if (new FileInfo(path).Length != update.Size)
            throw new InvalidDataException(L.T(
                "Размер загруженного обновления не совпадает с размером файла релиза.",
                "The downloaded update size does not match the release asset.",
                "下载的更新大小与发布文件不匹配。"));

        using (var stream = File.OpenRead(path))
        {
            if (stream.Length < 1024 * 1024 || stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
                throw new InvalidDataException(L.T(
                    "Загруженный файл обновления повреждён.",
                    "The downloaded update file is invalid.",
                    "下载的更新文件无效。"));
        }

        await using (var stream = File.OpenRead(path))
        {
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
    private async Task ApplyUpdateAsync(string downloadedPath, string sha256, CancellationToken cancellationToken)
    {
        var targetPath = ResolveTargetPath();
        var backupPath = ChooseBackupPath(targetPath);

        if (!TryReplaceInPlace(downloadedPath, targetPath, backupPath))
            await ReplaceElevatedAsync(downloadedPath, targetPath, backupPath, sha256, cancellationToken);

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

    /// <summary>
    /// Возвращает false, если каталог приложения защищён и замена возможна
    /// только с повышением прав. При сбое копирования прежняя сборка
    /// возвращается на место, иначе приложение исчезло бы из своего каталога.
    /// </summary>
    private static bool TryReplaceInPlace(string downloadedPath, string targetPath, string backupPath)
    {
        try
        {
            File.Move(targetPath, backupPath);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            AppLog.Info($"In-place application update is unavailable: {exception.Message}");
            return false;
        }

        try
        {
            File.Move(downloadedPath, targetPath);
            return true;
        }
        catch
        {
            TryRestore(backupPath, targetPath);
            throw;
        }
    }

    /// <summary>
    /// Замена с правами администратора. Скачанный файл лежит в профиле
    /// пользователя, и между проверкой и копированием его мог подменить любой
    /// процесс этого пользователя. Поэтому хеш проверяется ещё раз уже
    /// в защищённом каталоге, тем же процессом с правами администратора:
    /// иначе подмена попала бы в Program Files, а оттуда - в привилегированную
    /// задачу. При несовпадении прежняя сборка возвращается на место.
    /// </summary>
    private static async Task ReplaceElevatedAsync(
        string downloadedPath,
        string targetPath,
        string backupPath,
        string sha256,
        CancellationToken cancellationToken)
    {
        static string PsLiteral(string value) => "'" + value.Replace("'", "''") + "'";
        var target = PsLiteral(targetPath);
        var backup = PsLiteral(backupPath);
        var script = "$ErrorActionPreference='Stop';"
            + $"Move-Item -LiteralPath {target} -Destination {backup} -Force;"
            + "try{"
            + $"Copy-Item -LiteralPath {PsLiteral(downloadedPath)} -Destination {target} -Force;"
            + $"if((Get-FileHash -LiteralPath {target} -Algorithm SHA256).Hash -ne {PsLiteral(sha256.ToUpperInvariant())}){{throw 'hash'}}"
            + "}catch{"
            + $"Remove-Item -LiteralPath {target} -Force -ErrorAction SilentlyContinue;"
            + $"Move-Item -LiteralPath {backup} -Destination {target} -Force;"
            + "exit 3}";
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
            throw new OperationCanceledException(cancellationToken);
        }

        using var process = started
            ?? throw new InvalidOperationException(L.T(
                "Не удалось запустить обновление приложения.",
                "Could not start the application updater.",
                "无法启动应用程序更新程序。"));
        await process.WaitForExitAsync(cancellationToken);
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

    private static void TryRestore(string backupPath, string targetPath)
    {
        try
        {
            if (File.Exists(backupPath) && !File.Exists(targetPath))
                File.Move(backupPath, targetPath);
        }
        catch (Exception exception)
        {
            AppLog.Error("Rolling back the application update failed", exception);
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

    private static HttpClient CreateHttpClient(bool useProxy)
    {
        var client = new HttpClient(new SocketsHttpHandler { UseProxy = useProxy })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HonorPCHelper/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
