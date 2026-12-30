namespace HonorPCHelper;

internal sealed class BacklightScheduleService : IDisposable
{
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly System.Threading.Timer _timer;
    // Смена уровня перед самым гашением экрана - скорее прошивка,
    // которая засыпает, чем человек.
    private const int SleepNoiseMilliseconds = 5_000;

    /// <summary>
    /// Уровень, выбранный вручную поверх расписания, и время, до которого он
    /// действует. Previous - что действовало до него. FromFirmware - выбор
    /// сделан не в меню, а значит, событие могло быть и ложным.
    /// </summary>
    private sealed record ManualOverride(
        KeyboardBacklightLevel Level, DateTime Until, long SetAt, bool FromFirmware, ManualOverride? Previous)
    {
        internal bool MayBeSleepNoise
            => FromFirmware && Environment.TickCount64 - SetAt < SleepNoiseMilliseconds;
    }

    private volatile ManualOverride? _manualOverride;
    // Ручной выбор на момент гашения экрана. Просыпаясь, прошивка присылает
    // ложные события о подсветке, и отличить их от нажатия нельзя.
    private volatile ManualOverride? _overrideBeforeSleep;
    // Экран гас после прошлого восстановления. Без этого возвращать нечего:
    // то же сообщение приходит и когда экран был лишь притушен.
    private volatile bool _displayWentOff;
    private int _restoring;
    private bool _disposed;

    internal BacklightScheduleService()
    {
        _timer = new System.Threading.Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
    }

    internal void Start() => _ = ApplyIfNeededAsync();

    /// <summary>
    /// Экран гаснет или ноутбук засыпает: ручной выбор запоминается, чтобы
    /// вернуть после пробуждения его, а не то, что прислала прошивка.
    /// </summary>
    internal void NoteDisplayOff()
    {
        var current = _manualOverride;
        _overrideBeforeSleep = current is { MayBeSleepNoise: true } ? current.Previous : current;
        _displayWentOff = true;
    }

    internal async Task RestoreAfterResumeAsync()
    {
        if (_disposed)
            return;

        Interlocked.Increment(ref _restoring);
        try
        {
            await RestoreAfterResumeCoreAsync();
        }
        finally
        {
            Interlocked.Decrement(ref _restoring);
        }
        await ApplyIfNeededAsync(force: true);
    }

    private async Task RestoreAfterResumeCoreAsync()
    {
        // Resume events from the firmware must not count as a manual override,
        // so only the choice made before the display went off survives.
        if (_displayWentOff)
        {
            _displayWentOff = false;
            _manualOverride = _overrideBeforeSleep;
        }
        var unscheduledLevel = HardwareSettings.KeyboardBacklight ?? KeyboardBacklightLevel.Off;

        // The firmware may reset the backlight a few times while the machine
        // finishes waking, so re-apply the target level several times.
        // Level and timeout travel as one privileged command: every separate
        // command would start one more privileged instance of the app.
        KeyboardBacklightLevel? restored = null;
        for (var attempt = 0; attempt < 3 && !_disposed; attempt++)
        {
            await Task.Delay(2000);
            if (_disposed)
                return;

            try
            {
                // Уровень вычисляется каждый раз: за эти секунды в меню могли
                // выбрать другой или поменять расписание.
                var level = DesiredLevel(DateTime.Now, unscheduledLevel);
                if (await PrivilegedHardware.TryRunBacklightStateTaskSilentlyAsync(
                        level, HardwareSettings.KeyboardBacklightTimeout))
                    restored = level;
            }
            catch (Exception exception)
            {
                AppLog.Error("Backlight restore after resume failed", exception);
            }
        }

        // Уровень, который за это время сменили в меню, уже записан.
        if (restored is { } applied && applied == DesiredLevel(DateTime.Now, unscheduledLevel))
            HardwareSettings.KeyboardBacklight = applied;
    }

    private KeyboardBacklightLevel DesiredLevel(DateTime now, KeyboardBacklightLevel unscheduledLevel)
    {
        if (!HardwareSettings.BacklightScheduleEnabled)
            return unscheduledLevel;

        if (_manualOverride is { } manual && now < manual.Until)
            return manual.Level;

        return ShouldBeOn(now)
            ? HardwareSettings.BacklightScheduleLevel
            : KeyboardBacklightLevel.Off;
    }

    /// <summary>Настройки расписания изменены из меню - запрос UAC здесь уместен.</summary>
    internal async Task SettingsChangedAsync()
    {
        _manualOverride = null;
        _overrideBeforeSleep = null;
        await ApplyIfNeededAsync(force: true, Elevation.Interactive);
    }

    /// <param name="fromFirmware">
    /// true - уровень сообщила прошивка. Пока идёт восстановление после сна,
    /// такие события ручным выбором не считаются.
    /// </param>
    internal void SetManualOverride(KeyboardBacklightLevel level, bool fromFirmware = false)
    {
        if (!HardwareSettings.BacklightScheduleEnabled
            || fromFirmware && Volatile.Read(ref _restoring) > 0)
            return;

        // Выбор в меню новее того, что запомнили при гашении экрана.
        if (!fromFirmware)
            _displayWentOff = false;

        var now = DateTime.Now;
        var previous = _manualOverride is { } current && now < current.Until ? current : null;
        // Прошивка может прислать несколько событий подряд, а помнить нужно
        // то, что действовало до всей пачки.
        previous = previous is { MayBeSleepNoise: true } ? previous.Previous : previous;
        _manualOverride = new ManualOverride(level, GetNextBoundary(now), Environment.TickCount64,
            fromFirmware, previous is null ? null : previous with { Previous = null });
        ScheduleNextCheck(now);
    }

    /// <summary>
    /// Приводит подсветку к расписанию. По таймеру, при запуске и после
    /// пробуждения это происходит без участия человека, поэтому по умолчанию
    /// команда идёт только через фоновую задачу, без запроса UAC.
    /// </summary>
    internal async Task ApplyIfNeededAsync(bool force = false, Elevation elevation = Elevation.Never)
    {
        if (_disposed || !await _applyLock.WaitAsync(0))
            return;

        try
        {
            if (!HardwareSettings.BacklightScheduleEnabled)
            {
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }

            var now = DateTime.Now;
            if (_manualOverride is { } manual && now < manual.Until)
            {
                ScheduleNextCheck(now);
                return;
            }

            _manualOverride = null;
            var level = ShouldBeOn(now)
                ? HardwareSettings.BacklightScheduleLevel
                : KeyboardBacklightLevel.Off;

            try
            {
                if ((force || HardwareSettings.KeyboardBacklight != level)
                    && await PrivilegedHardware.TryRunBacklightTaskAsync(level, elevation))
                {
                    HardwareSettings.KeyboardBacklight = level;
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("Backlight schedule hardware command failed", exception);
            }

            ScheduleNextCheck(now);
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }

    private async void OnTimer(object? state)
    {
        try
        {
            await ApplyIfNeededAsync(force: true);
        }
        catch (Exception exception)
        {
            AppLog.Error("Backlight schedule failed", exception);
        }
        finally
        {
            if (!_disposed && HardwareSettings.BacklightScheduleEnabled)
                ScheduleNextCheck(DateTime.Now);
        }
    }

    private void ScheduleNextCheck(DateTime now)
    {
        if (_disposed || !HardwareSettings.BacklightScheduleEnabled)
            return;

        var next = _manualOverride is { } manual && manual.Until > now
            ? manual.Until
            : GetNextBoundary(now);
        var due = next - now;
        _timer.Change(due < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : due, Timeout.InfiniteTimeSpan);
    }

    private static bool ShouldBeOn(DateTime now)
    {
        var onHour = HardwareSettings.BacklightOnHour;
        var offHour = HardwareSettings.BacklightOffHour;
        return onHour < offHour
            ? now.Hour >= onHour && now.Hour < offHour
            : now.Hour >= onHour || now.Hour < offHour;
    }

    private static DateTime GetNextBoundary(DateTime now)
    {
        var on = now.Date.AddHours(HardwareSettings.BacklightOnHour);
        var off = now.Date.AddHours(HardwareSettings.BacklightOffHour);
        if (on <= now)
            on = on.AddDays(1);
        if (off <= now)
            off = off.AddDays(1);
        return on < off ? on : off;
    }
}
