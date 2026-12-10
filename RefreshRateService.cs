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
    private const int DebounceMilliseconds = 1_500;
    private const int RetryDelayMilliseconds = 500;
    private const int Attempts = 2;

    private int _inProgress;
    private long _lastApply = -DebounceMilliseconds;

    /// <summary>
    /// Один проход: сравнить текущий режим с желаемым и переключить, если они
    /// разошлись. Вызывается из обработчиков событий, поэтому исключения
    /// наружу не выпускает.
    /// </summary>
    internal async Task ApplyAsync(string trigger)
    {
        if (!HardwareSettings.RefreshRateSwitch)
            return;

        if (Interlocked.Exchange(ref _inProgress, 1) != 0)
            return;

        try
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastApply) < DebounceMilliseconds)
                return;
            Interlocked.Exchange(ref _lastApply, now);

            if (RefreshRatePolicy.Target() is not { } target)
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
                if (await Task.Run(() => RefreshRateController.TrySet(mode, hertz)))
                {
                    AppLog.Info($"Refresh rate {mode.Hertz} -> {hertz} Hz at {mode.Width}x{mode.Height} ({trigger})");
                    return;
                }

                AppLog.Info($"Refresh rate switch to {hertz} Hz failed, attempt {attempt} ({trigger})");
                await Task.Delay(RetryDelayMilliseconds);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Refresh rate switching failed", exception);
        }
        finally
        {
            Interlocked.Exchange(ref _inProgress, 0);
        }
    }
}
