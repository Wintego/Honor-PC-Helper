namespace HonorPCHelper;

/// <summary>Чем закончилось нажатие Fn+R.</summary>
internal enum RefreshRateCycleOutcome
{
    /// <summary>Частота переключена, и менять её приложение само не станет.</summary>
    Switched,
    /// <summary>Переключена до следующей смены источника питания: дальше решает режим из меню.</summary>
    SwitchedUntilPowerChange,
    /// <summary>Экранов несколько: какой из них переключать, неизвестно.</summary>
    NoSingleDisplay,
    /// <summary>У панели одна частота.</summary>
    SingleRate,
    Failed
}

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

    /// <summary>Частота, выбранная клавишами, и источник питания, при котором её выбрали.</summary>
    private sealed record ManualRate(uint Hertz, bool OnBattery);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _lastApply = -DebounceMilliseconds;

    // Меняется только под _gate. StatusChange приходит и на каждый процент
    // заряда, поэтому без этой памяти выбор клавишами отменялся бы через минуту.
    private ManualRate? _manual;

    /// <summary>
    /// Один проход: сравнить текущий режим с желаемым и переключить, если они
    /// разошлись. Вызывается из обработчиков событий, поэтому исключения
    /// наружу не выпускает.
    /// </summary>
    internal async Task ApplyAsync(string trigger)
    {
        if (!HardwareSettings.RefreshRateSwitch)
            return;

        if (!await _gate.WaitAsync(0))
            return;

        try
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastApply) < DebounceMilliseconds)
                return;
            Interlocked.Exchange(ref _lastApply, now);

            if (RefreshRatePolicy.Target() is not { } target)
                return;

            if (_manual is { } manual)
            {
                if (manual.OnBattery == RefreshRatePolicy.OnBattery())
                    target = manual.Hertz;
                else
                    _manual = null;
            }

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
            if (mode.Hertz != hertz)
                await SwitchAsync(mode, hertz, trigger);
        }
        catch (Exception exception)
        {
            AppLog.Error("Refresh rate switching failed", exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Режим выбран в меню: он важнее того, что раньше нажали клавишами.</summary>
    internal async Task ApplyMenuChoiceAsync()
    {
        await _gate.WaitAsync();
        _manual = null;
        _gate.Release();

        await ApplyAsync("menu");
    }

    /// <summary>
    /// Fn+R: следующая частота панели по кругу. Нажатие - прямая просьба
    /// человека, поэтому полноэкранное приложение ему не помеха.
    /// </summary>
    internal async Task<(RefreshRateCycleOutcome Outcome, uint Hertz)> CycleAsync()
    {
        // Ждём, а не выходим: нажатие, совпавшее с проверкой, терять нельзя.
        await _gate.WaitAsync();
        try
        {
            if (RefreshRateController.Query() is not { } mode)
                return (RefreshRateCycleOutcome.NoSingleDisplay, 0);

            var available = RefreshRateController.AvailableRates(mode);
            if (RefreshRateController.Next(available, mode.Hertz) is not { } hertz)
                return (RefreshRateCycleOutcome.SingleRate, mode.Hertz);

            if (!await SwitchAsync(mode, hertz, "Fn+R"))
                return (RefreshRateCycleOutcome.Failed, mode.Hertz);

            return (RememberChoice(hertz), hertz);
        }
        catch (Exception exception)
        {
            AppLog.Error("Refresh rate switching by Fn+R failed", exception);
            return (RefreshRateCycleOutcome.Failed, 0);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Согласует выбор клавишами с режимом из меню. "Всегда N Гц" становится
    /// "Всегда M Гц": иначе ближайшее событие питания вернуло бы прежнюю частоту.
    /// Разные частоты для батареи и сети остаются как были, а нажатие действует
    /// до смены источника питания. Вызывается только под _gate.
    /// </summary>
    private RefreshRateCycleOutcome RememberChoice(uint hertz)
    {
        _manual = null;
        if (!HardwareSettings.RefreshRateSwitch)
            return RefreshRateCycleOutcome.Switched;

        if (HardwareSettings.BatteryRefreshRate == HardwareSettings.AcRefreshRate)
        {
            HardwareSettings.BatteryRefreshRate = hertz;
            HardwareSettings.AcRefreshRate = hertz;
            return RefreshRateCycleOutcome.Switched;
        }

        _manual = new ManualRate(hertz, RefreshRatePolicy.OnBattery());
        return RefreshRateCycleOutcome.SwitchedUntilPowerChange;
    }

    private static async Task<bool> SwitchAsync(RefreshRateController.DisplayMode mode, uint hertz, string trigger)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (await Task.Run(() => RefreshRateController.TrySet(mode, hertz)))
            {
                AppLog.Info($"Refresh rate {mode.Hertz} -> {hertz} Hz at {mode.Width}x{mode.Height} ({trigger})");
                return true;
            }

            AppLog.Info($"Refresh rate switch to {hertz} Hz failed, attempt {attempt} ({trigger})");
            if (attempt == Attempts)
                return false;
            await Task.Delay(RetryDelayMilliseconds);
        }
    }
}
