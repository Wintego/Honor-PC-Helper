namespace HonorPCHelper;

/// <summary>
/// Держит частоту обновления в соответствии с источником питания.
///
/// Поводом служат события питания и включение экрана - отдельного таймера нет:
/// между событиями источник питания не меняется, а режим экрана человек может
/// поменять сам, и навязывать ему выбор приложения не нужно.
/// </summary>
internal sealed class RefreshRateService
{
    // Драйвер применяет режим не мгновенно, а оболочка присылает StatusChange
    // очередью: отключение зарядки даёт два-три события подряд.
    private readonly int _debounceMilliseconds;
    private const int RetryDelayMilliseconds = 500;
    private const int Attempts = 2;

    private readonly SemaphoreSlim _apply = new(1, 1);
    private int _revision;
    private long _lastApply;
    internal uint ProfileRate { get; set; }

    internal RefreshRateService(int debounceMilliseconds = 1_500)
    {
        _debounceMilliseconds = debounceMilliseconds;
        _lastApply = -debounceMilliseconds;
    }

    internal void Cancel() => Interlocked.Increment(ref _revision);

    /// <summary>
    /// Один проход: сравнить текущий режим с желаемым и переключить, если они
    /// разошлись. Вызывается из обработчиков событий, поэтому исключения
    /// наружу не выпускает.
    /// </summary>
    internal async Task ApplyAsync(string trigger)
    {
        var revision = Interlocked.Increment(ref _revision);
        if (!HardwareSettings.RefreshRateSwitch && ProfileRate == 0)
            return;

        // Сразу обрабатываем первое событие, а после пачки сверяем последнее.
        // События, пришедшие во время TrySet, тоже участвуют в этой сверке.
        await _apply.WaitAsync();
        try
        {
            if (revision != Volatile.Read(ref _revision))
                return;
            var remaining = _debounceMilliseconds - (Environment.TickCount64 - _lastApply);
            if (remaining > 0)
                await Task.Delay((int)remaining);
            if (revision != Volatile.Read(ref _revision) || !HardwareSettings.RefreshRateSwitch && ProfileRate == 0)
                return;
            _lastApply = Environment.TickCount64;

            if (RefreshRatePolicy.Target(ProfileRate) is not { } target)
                return;

            if (RefreshRateController.Query() is not { } mode)
            {
                AppLog.Info($"Refresh rate: no single display to switch ({trigger})");
                return;
            }

            var available = RefreshRateController.AvailableRates(mode);
            if (available.Count == 0)
            {
                AppLog.Info($"Refresh rate: no modes reported for {mode.Width}x{mode.Height} ({trigger})");
                return;
            }

            var hertz = RefreshRateController.Nearest(available, target);
            if (mode.Hertz == hertz)
                return;

            for (var attempt = 1; attempt <= Attempts; attempt++)
            {
                if (revision != Volatile.Read(ref _revision) || RefreshRatePolicy.Target(ProfileRate) != target)
                    return;
                if (await Task.Run(() => RefreshRateController.TrySet(mode, hertz)))
                {
                    AppLog.Info($"Refresh rate {mode.Hertz} -> {hertz} Hz at {mode.Width}x{mode.Height} ({trigger})");
                    return;
                }

                AppLog.Info($"Refresh rate switch to {hertz} Hz failed, attempt {attempt} ({trigger})");
                if (attempt != Attempts)
                    await Task.Delay(RetryDelayMilliseconds);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Refresh rate switching failed", exception);
        }
        finally
        {
            _apply.Release();
        }
    }
}
