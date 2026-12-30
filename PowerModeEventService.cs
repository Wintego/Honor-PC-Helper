using System.Collections.Concurrent;
using System.Management;

namespace HonorPCHelper;

internal sealed class PowerModeEventService : IDisposable
{
    // Клавиша микрофона; код совпадает с KEY_MICMUTE из huawei-wmi.
    private const uint MicMuteKeyCode = 0x287;

    // Клавиша камеры. Код снят с MagicBook Pro 14: huawei-wmi отдаёт его
    // как KEY_WLAN, но на этой клавиатуре F8 - именно камера.
    private const uint CameraKeyCode = 0x288;

    // Клавиша скриншота на F12. Код снят с MagicBook Pro 14. Вместе с событием
    // прошивка шлёт скан-код E0_78 без виртуальной клавиши, поэтому ни Windows,
    // ни PC Manager назначить на неё действие не могут. Скан-код у моделей
    // разный (встречался и E0_77), а событие идёт по общей схеме с F7 и F8.
    private const uint ScreenshotKeyCode = 0x28E;

    // Fn+R. Прошивка сообщает только о нажатии, частоту меняет приложение.
    // 0x2A7 проверен по DSDT у ZQC-P, 0x2C0 шлют старые модели на платформе Huawei.
    private const uint RefreshRateKeyCode = 0x2A7;
    private const uint LegacyRefreshRateKeyCode = 0x2C0;

    // Прошивка сочла зарядное устройство слабым или нестандартным.
    private const uint WeakChargerCode = 0x296;

    // Ошибка питания через USB-C, у порта Thunderbolt код свой. DSDT у ZQC-P
    // их не содержит, коды известны по другим моделям.
    private const uint UsbPowerErrorCode = 0x293;
    private const uint ThunderboltPowerErrorCode = 0x2C2;

    // Прошивка не смогла сменить режим или сменила его не так, как просили.
    // У ZQC-P она шлёт 0x2A5 и 0x2A6 вместо 0x2A0 и 0x2A1, когда EC выставил
    // признак отказа, так что переключением их считать нельзя.
    private const uint ModeRefusedCode = 0x2A5;
    private const uint ModeNoticeCode = 0x2A6;

    // HUNTER на игровых моделях (issue #7). На других моделях тем же кодом
    // прошивка сообщает о питании вообще, поэтому режим тоже перечитывается.
    private const uint HunterModeCode = 0x2A8;

    // Клавиша переключает состояние, поэтому лишнее событие обошлось бы дорого.
    // На проверенной машине одно нажатие даёт ровно одно событие, но у другой
    // прошивки это не гарантировано. Порог подавляющий - отсчёт продлевается
    // и погашенным событием, - поэтому пачка любой длины даёт ровно одно
    // переключение, по первому событию и без задержки.
    private const int HotkeyDebounceMilliseconds = 400;

    private readonly Action<bool> _onModeChanged;
    private readonly Action _onModeUnclear;
    private readonly Action<KeyboardBacklightLevel> _onBacklightChanged;
    private readonly Action _onMicMuteKey;
    private readonly Action _onCameraKey;
    private readonly Action _onScreenshotKey;
    private readonly Action _onRefreshRateKey;
    private readonly Action _onWeakCharger;
    private readonly Action _onUsbPowerError;
    private readonly Func<bool>? _shouldIgnoreBacklightEvent;
    // Паузы перед повторной подпиской, если служба WMI оборвала текущую или
    // ещё не готова сразу после входа в систему: без подписки все клавиши,
    // идущие через OemWMIEvent, молча не работают.
    private static readonly int[] RestartDelaysMilliseconds = [2_000, 5_000, 15_000, 30_000];
    // На ноутбуке без этого интерфейса подписка не появится никогда. Пока она
    // ни разу не продержалась, попытки заканчиваются примерно через 10 минут.
    private const int MaxInitialAttempts = 23;
    private const int StableRunMilliseconds = 60_000;

    private readonly object _watcherLock = new();
    private ManagementEventWatcher? _watcher;
    private int _restartAttempt;
    private long _subscribedAt;
    private bool _wasStable;
    private volatile bool _disposed;
    private long _lastEventTime;
    // Отрицательные значения, чтобы вскоре после загрузки системы, когда
    // TickCount64 ещё мал, первое нажатие не попадало под собственный порог.
    private long _lastMicMuteKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastCameraKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastScreenshotKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastRefreshRateKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastUsbPowerErrorTime = -HotkeyDebounceMilliseconds;
    private long _lastModeUnclearTime = -HotkeyDebounceMilliseconds;
    // Коды без обработчика попадают в журнал по одному разу за запуск: по ним
    // можно разобраться с клавишей, которая на чужой модели ничего не делает.
    private readonly ConcurrentDictionary<uint, bool> _reportedCodes = new();

    internal PowerModeEventService(
        Action<bool> onModeChanged,
        Action onModeUnclear,
        Action<KeyboardBacklightLevel> onBacklightChanged,
        Action onMicMuteKey,
        Action onCameraKey,
        Action onScreenshotKey,
        Action onRefreshRateKey,
        Action onWeakCharger,
        Action onUsbPowerError,
        Func<bool>? shouldIgnoreBacklightEvent = null)
    {
        _onModeChanged = onModeChanged;
        _onModeUnclear = onModeUnclear;
        _onBacklightChanged = onBacklightChanged;
        _onMicMuteKey = onMicMuteKey;
        _onCameraKey = onCameraKey;
        _onScreenshotKey = onScreenshotKey;
        _onRefreshRateKey = onRefreshRateKey;
        _onWeakCharger = onWeakCharger;
        _onUsbPowerError = onUsbPowerError;
        _shouldIgnoreBacklightEvent = shouldIgnoreBacklightEvent;
    }

    /// <summary>
    /// Подписывается на события. Неудача не окончательная: попытки
    /// продолжаются в фоне, поэтому исключений отсюда не бывает.
    /// </summary>
    internal void Start()
    {
        try
        {
            Subscribe();
        }
        catch (Exception exception)
        {
            ScheduleRestart("Could not subscribe to HONOR WMI events", exception);
        }
    }

    private void Subscribe()
    {
        lock (_watcherLock)
        {
            if (_disposed)
                return;

            var scope = new ManagementScope(@"\\.\root\wmi");
            scope.Connect();
            var watcher = new ManagementEventWatcher(scope, new WqlEventQuery("SELECT * FROM OemWMIEvent"));
            watcher.EventArrived += OnEventArrived;
            watcher.Stopped += OnStopped;
            try
            {
                watcher.Start();
            }
            catch
            {
                Detach(watcher);
                throw;
            }
            _watcher = watcher;
            _subscribedAt = Environment.TickCount64;
        }
    }

    public void Dispose()
    {
        lock (_watcherLock)
        {
            _disposed = true;
            if (_watcher is null)
                return;

            var watcher = _watcher;
            _watcher = null;
            Detach(watcher);
        }
    }

    /// <summary>Отписывается до Stop: своя остановка - не обрыв.</summary>
    private void Detach(ManagementEventWatcher watcher)
    {
        watcher.EventArrived -= OnEventArrived;
        watcher.Stopped -= OnStopped;
        try
        {
            watcher.Stop();
        }
        catch (ManagementException)
        {
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
        watcher.Dispose();
    }

    private void OnStopped(object sender, StoppedEventArgs eventArgs)
    {
        lock (_watcherLock)
        {
            if (_disposed || !ReferenceEquals(sender, _watcher))
                return;

            _watcher = null;
            // Освобождение останавливает watcher, а останавливать его из его же
            // обработчика Stopped небезопасно - поэтому в другом потоке.
            var watcher = (ManagementEventWatcher)sender;
            watcher.EventArrived -= OnEventArrived;
            watcher.Stopped -= OnStopped;
            _ = Task.Run(() => Detach(watcher));
            // Паузы начинаются заново, только если подписка успела поработать:
            // иначе обрыв сразу после подключения повторялся бы каждые две секунды.
            if (Environment.TickCount64 - _subscribedAt >= StableRunMilliseconds)
            {
                _wasStable = true;
                _restartAttempt = 0;
            }
        }

        ScheduleRestart($"HONOR WMI event subscription stopped ({eventArgs.Status})");
    }

    private void ScheduleRestart(string reason, Exception? exception = null)
    {
        int delay;
        bool first;
        lock (_watcherLock)
        {
            if (_disposed)
                return;

            if (!_wasStable && _restartAttempt >= MaxInitialAttempts)
            {
                AppLog.Error($"{reason}; giving up, function keys will not work until the app is restarted", exception);
                return;
            }
            delay = RestartDelaysMilliseconds[Math.Min(_restartAttempt, RestartDelaysMilliseconds.Length - 1)];
            first = _restartAttempt++ == 0;
        }

        // Стек вызовов нужен один раз, дальше ошибка повторяется.
        if (first || exception is null)
            AppLog.Error($"{reason}, retrying in {delay / 1000} s", exception);
        else
            AppLog.Error($"{reason}, retrying in {delay / 1000} s: {exception.Message}");
        _ = RestartAfterAsync(delay);
    }

    private async Task RestartAfterAsync(int delay)
    {
        await Task.Delay(delay).ConfigureAwait(false);
        if (_disposed)
            return;

        try
        {
            Subscribe();
            AppLog.Info("HONOR WMI event subscription restored");
        }
        catch (Exception exception)
        {
            ScheduleRestart("Could not restore HONOR WMI event subscription", exception);
        }
    }

    private void OnEventArrived(object sender, EventArrivedEventArgs eventArgs)
    {
        try
        {
            ProcessEvent(eventArgs);
        }
        catch (Exception exception)
        {
            AppLog.Error("HONOR WMI event processing failed", exception);
        }
    }

    private void ProcessEvent(EventArrivedEventArgs eventArgs)
    {
        using var newEvent = eventArgs.NewEvent;
        var value = newEvent.Properties["Force"]?.Value;
        if (value is null)
            return;

        var code = Convert.ToUInt32(value) & 0xFFFF;
        if (code == MicMuteKeyCode)
        {
            if (Accept(ref _lastMicMuteKeyTime))
                _onMicMuteKey();
            return;
        }

        if (code == CameraKeyCode)
        {
            if (Accept(ref _lastCameraKeyTime))
                _onCameraKey();
            return;
        }

        if (code == ScreenshotKeyCode)
        {
            if (Accept(ref _lastScreenshotKeyTime))
                _onScreenshotKey();
            return;
        }

        if (code is RefreshRateKeyCode or LegacyRefreshRateKeyCode)
        {
            if (Accept(ref _lastRefreshRateKeyTime))
                _onRefreshRateKey();
            return;
        }

        if (code == WeakChargerCode)
        {
            // Повторы гасит получатель: одно предупреждение на подключение.
            _onWeakCharger();
            return;
        }

        if (code is UsbPowerErrorCode or ThunderboltPowerErrorCode)
        {
            if (Accept(ref _lastUsbPowerErrorTime))
                _onUsbPowerError();
            return;
        }

        if (code is 0x2B1 or 0x2B2 or 0x2B3)
        {
            // Right after wake the firmware re-initializes the backlight and emits
            // a spurious level event; ignoring it prevents a false manual override.
            if (_shouldIgnoreBacklightEvent?.Invoke() == true)
                return;

            var level = code switch
            {
                0x2B1 => KeyboardBacklightLevel.Off,
                0x2B2 => KeyboardBacklightLevel.Low,
                _ => KeyboardBacklightLevel.High
            };
            HardwareSettings.KeyboardBacklight = level;
            _onBacklightChanged(level);
            return;
        }

        if (code is ModeRefusedCode or ModeNoticeCode or HunterModeCode)
        {
            if (Accept(ref _lastModeUnclearTime))
            {
                AppLog.Info($"HONOR WMI event 0x{code:X}, reading the performance mode from the firmware");
                _onModeUnclear();
            }
            return;
        }

        if (code is not (0x2A0 or 0x2A1))
        {
            if (_reportedCodes.TryAdd(code, true))
                AppLog.Info($"Unhandled HONOR WMI event 0x{code:X}");
            return;
        }

        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastEventTime) < 500)
            return;

        Interlocked.Exchange(ref _lastEventTime, now);
        var active = code == 0x2A1;
        HardwareSettings.HunterModeActive = false;
        HardwareSettings.PerformanceModeActive = active;
        _onModeChanged(active);
    }

    /// <summary>
    /// Пропускает первое событие пачки и гасит остальные. Отсчёт сдвигается
    /// и погашенным событием: пока прошивка повторяет нажатие, порог не истекает.
    /// </summary>
    private static bool Accept(ref long lastTime)
    {
        var now = Environment.TickCount64;
        var previous = Interlocked.Exchange(ref lastTime, now);
        return now - previous >= HotkeyDebounceMilliseconds;
    }
}
