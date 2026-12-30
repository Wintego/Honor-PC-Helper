namespace HonorPCHelper;

/// <summary>
/// Помнит, что производительный режим включил человек, и возвращает его,
/// когда прошивка или само приложение режим сняли: после перезагрузки, сна
/// и отключения зарядки. Без питания от сети и при низком заряде режим
/// недоступен, поэтому возврат откладывается до подходящего события питания.
///
/// Здесь же режим сверяется с прошивкой по событиям, которые сами по себе
/// о нём ничего не говорят.
/// </summary>
internal sealed class PerformanceModeMemoryService : IDisposable
{
    private const int StartupDelayMilliseconds = 5_000;
    // Раньше прошивка ещё заканчивает пробуждение и может сбросить режим снова.
    private const int ResumeDelayMilliseconds = 8_000;
    private const int PowerDelayMilliseconds = 3_000;
    private const int RetryDelayMilliseconds = 10_000;
    private const int RestoreAttempts = 2;
    private const int CheckDelayMilliseconds = 500;
    // Событие о выключении приходит и тогда, когда режим снял не человек.
    // Причина - сон, отключение кабеля - становится известна чуть позже
    // или чуть раньше самого события.
    private const int OffConfirmMilliseconds = 3_000;
    private const int AutomaticOffWindowMilliseconds = 10_000;

    private const int PerformanceMode = 1;
    private const int HunterMode = 3;

    private readonly Func<Task> _disableMode;
    private readonly Action _modeRead;
    private readonly Action<bool> _modeChanged;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _requestVersion;
    private long _lastAutomaticOff = -AutomaticOffWindowMilliseconds;
    private volatile bool _waitingForPower;
    private volatile bool _suspended;
    // Экран гас или ноутбук засыпал. Сообщение о включённом экране приходит
    // и при запуске, и когда экран был лишь притушен - это не пробуждение.
    private volatile bool _wentDark;
    private volatile bool _disposed;

    /// <param name="disableMode">Снимает режим без запроса UAC.</param>
    /// <param name="modeRead">Режим перечитан из прошивки, пора обновить значок.</param>
    /// <param name="modeChanged">Прошивка сменила режим, а событие этого не сообщило.</param>
    internal PerformanceModeMemoryService(Func<Task> disableMode, Action modeRead, Action<bool> modeChanged)
    {
        _disableMode = disableMode;
        _modeRead = modeRead;
        _modeChanged = modeChanged;
    }

    internal void Start() => RequestRestore("startup", StartupDelayMilliseconds);

    internal void OnDisplayOff() => _wentDark = true;

    internal void OnSuspend()
    {
        NoteAutomaticOff();
        _suspended = true;
        _wentDark = true;
    }

    /// <param name="fromSleep">true - Windows сообщила о выходе из сна, а не о включении экрана.</param>
    internal void OnWake(bool fromSleep)
    {
        _suspended = false;
        if (!_wentDark && !fromSleep)
            return;

        _wentDark = false;
        NoteAutomaticOff();
        RequestRestore("resume", ResumeDelayMilliseconds);
    }

    /// <summary>Режим снимает приложение или прошивка, а не человек.</summary>
    internal void NoteAutomaticOff()
        => Interlocked.Exchange(ref _lastAutomaticOff, Environment.TickCount64);

    internal void OnPowerStatusChanged()
    {
        // Без выбора возвращать нечего, а событие приходит на каждый процент заряда.
        if (HardwareSettings.PreferredPerformanceMode != true)
            return;

        if (!PerformanceModePolicy.CanEnable(out _))
        {
            NoteAutomaticOff();
            _waitingForPower = true;
        }
        else if (_waitingForPower)
        {
            RequestRestore("power", PowerDelayMilliseconds);
        }
    }

    /// <summary>
    /// Прошивка сообщила о смене режима: чаще всего это Fn+P или PC Manager.
    /// Смена, найденная через <see cref="CheckModeAsync"/>, сюда не попадает:
    /// она могла быть отказом прошивки, а не выбором.
    /// </summary>
    internal void OnModeReported(bool enabled)
    {
        if (enabled)
        {
            // Включение от батареи приложение тут же отменит - это не выбор.
            if (PerformanceModePolicy.CanEnable(out _))
                HardwareSettings.PreferredPerformanceMode = true;
            return;
        }

        if (HardwareSettings.PreferredPerformanceMode == true)
            _ = ConfirmOffAsync(Environment.TickCount64);
    }

    private async Task ConfirmOffAsync(long reportedAt)
    {
        await Task.Delay(OffConfirmMilliseconds).ConfigureAwait(false);
        if (_disposed || _suspended
            || HardwareSettings.PerformanceModeActive
            || Interlocked.Read(ref _lastAutomaticOff) > reportedAt - AutomaticOffWindowMilliseconds
            || !PerformanceModePolicy.CanEnable(out _))
            return;

        HardwareSettings.PreferredPerformanceMode = false;
        AppLog.Info("Performance mode was turned off by hand and will not be restored");
    }

    private void RequestRestore(string trigger, int delay)
    {
        if (!_disposed && HardwareSettings.PreferredPerformanceMode == true)
            _ = RestoreAsync(trigger, delay, Interlocked.Increment(ref _requestVersion));
    }

    private async Task RestoreAsync(string trigger, int delay, int version)
    {
        for (var attempt = 1; attempt <= RestoreAttempts; attempt++)
        {
            await Task.Delay(delay).ConfigureAwait(false);
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                // Более новый повод начнёт свой отсчёт.
                if (version != Volatile.Read(ref _requestVersion) || await TryRestoreAsync(trigger).ConfigureAwait(false))
                    return;
            }
            catch (Exception exception)
            {
                AppLog.Error($"Could not restore performance mode ({trigger}, attempt {attempt})", exception);
            }
            finally
            {
                _gate.Release();
            }
            delay = RetryDelayMilliseconds;
        }
    }

    private bool ShouldBeOn()
        => !_disposed && !_suspended && HardwareSettings.PreferredPerformanceMode == true;

    /// <summary>false - прошивка не ответила, стоит попробовать ещё раз.</summary>
    private async Task<bool> TryRestoreAsync(string trigger)
    {
        if (!ShouldBeOn())
            return true;
        if (!PerformanceModePolicy.CanEnable(out _))
        {
            _waitingForPower = true;
            return true;
        }

        _waitingForPower = false;
        // Без фоновой задачи режим не вернуть: окно UAC здесь недопустимо.
        if (!PrivilegedHardware.AreTasksAvailable())
            return true;

        // Сохранённое состояние могло остаться от прошлого сеанса.
        var (read, mode) = await ReadModeAsync().ConfigureAwait(false);
        if (!read)
            return false;
        _modeRead();
        if (mode is PerformanceMode or HunterMode || !ShouldBeOn() || !PerformanceModePolicy.CanEnable(out _))
            return true;

        if (!await PrivilegedHardware.TryRunPowerUnlockTaskAsync(true, Elevation.Never).ConfigureAwait(false))
            return false;

        HardwareSettings.PowerUnlock = true;
        HardwareSettings.PerformanceModeActive = true;
        // Пока команда шла, режим могли выключить, а кабель - отсоединить.
        if (!ShouldBeOn() || !PerformanceModePolicy.CanEnable(out _))
        {
            _waitingForPower = true;
            await _disableMode().ConfigureAwait(false);
            return true;
        }

        AppLog.Info($"Performance mode restored ({trigger})");
        _modeRead();
        return true;
    }

    /// <summary>
    /// Прошивка прислала событие, по которому режим не определить. Значок
    /// меняется, только если режим и правда другой.
    /// </summary>
    internal async Task CheckModeAsync()
    {
        try
        {
            var before = HardwareSettings.PerformanceModeActive;
            await Task.Delay(CheckDelayMilliseconds).ConfigureAwait(false);
            if (_disposed)
                return;

            var (read, mode) = await ReadModeAsync().ConfigureAwait(false);
            if (!read || _disposed)
                return;

            AppLog.Info($"Performance mode read after a firmware event: {mode?.ToString() ?? "unknown"}");
            _modeRead();
            var active = HardwareSettings.PerformanceModeActive;
            if (active != before)
                _modeChanged(active);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not check performance mode", exception);
        }
    }

    private static async Task<(bool Read, int? Mode)> ReadModeAsync()
        => await PrivilegedHardware.TryReadSensorsSilentlyAsync().ConfigureAwait(false)
            && HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var snapshot)
                ? (true, snapshot.PerformanceMode)
                : (false, null);

    public void Dispose()
    {
        // Семафор не освобождается: проход, который ещё идёт, вызовет Release.
        _disposed = true;
    }
}
