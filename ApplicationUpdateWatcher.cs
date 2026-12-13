namespace HonorPCHelper;

/// <summary>
/// Фоновая проверка новой версии приложения. Окно драйверов узнаёт об
/// обновлении только пока открыто, а значок в трее должен показывать точку
/// и без него, поэтому найденное обновление хранится здесь: и значок, и меню,
/// и окно берут его из одного места.
/// </summary>
internal sealed class ApplicationUpdateWatcher : IDisposable
{
    // Первая проверка отложена: при запуске сеть занята автозагрузкой,
    // а сама точка в трее ничего не ждёт от первых секунд работы.
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private static readonly Lock Gate = new();
    private static ApplicationUpdate? _available;

    /// <summary>Сообщает, что найденное обновление появилось или сменилось.</summary>
    internal static event Action? Changed;

    /// <summary>Доступное обновление приложения или null, если его нет.</summary>
    internal static ApplicationUpdate? Available
    {
        get { lock (Gate) return _available; }
    }

    /// <summary>
    /// Запоминает результат проверки. Вызывается и отсюда, и из окна драйверов:
    /// проверка там свежее фоновой, поэтому её результат тоже гасит или
    /// зажигает точку на значке.
    /// </summary>
    internal static void Publish(ApplicationUpdateCheck? check)
    {
        // Keep the last verified result until GitHub supplies a version to compare.
        if (check?.LatestVersion is null)
            return;
        var update = check.Update;
        lock (Gate)
        {
            if (_available == update)
                return;
            _available = update;
        }
        Changed?.Invoke();
    }

    private readonly CancellationTokenSource _cancellation = new();

    internal void Start() => _ = RunAsync(_cancellation.Token);

    private Task RunAsync(CancellationToken token) =>
        WatchAsync(new ApplicationUpdateService().CheckAsync, FirstDelay, Interval, token);

    internal static async Task WatchAsync(
        Func<CancellationToken, Task<ApplicationUpdateCheck?>> checkForUpdates,
        TimeSpan delay, TimeSpan interval, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, cancellationToken);
                Publish(await checkForUpdates(cancellationToken));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                // У запроса свой таймаут. Фоновая служба продолжает работу.
                AppLog.Info("Application update check timed out");
            }
            catch (Exception exception)
            {
                // Сеть недоступна или GitHub ответил ошибкой - к следующей
                // проверке это пройдёт само, поэтому только запись в журнал.
                AppLog.Error("Background application update check failed", exception);
            }
            delay = interval;
        }
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
    }
}
