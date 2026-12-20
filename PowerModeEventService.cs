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

    // Клавиша переключает состояние, поэтому лишнее событие обошлось бы дорого.
    // На проверенной машине одно нажатие даёт ровно одно событие, но у другой
    // прошивки это не гарантировано. Порог подавляющий - отсчёт продлевается
    // и погашенным событием, - поэтому пачка любой длины даёт ровно одно
    // переключение, по первому событию и без задержки.
    private const int HotkeyDebounceMilliseconds = 400;

    private readonly Action<bool> _onModeChanged;
    private readonly Action<KeyboardBacklightLevel> _onBacklightChanged;
    private readonly Action _onMicMuteKey;
    private readonly Action _onCameraKey;
    private readonly Action _onScreenshotKey;
    private readonly Func<bool>? _shouldIgnoreBacklightEvent;
    // Паузы перед повторной подпиской, если служба WMI оборвала текущую:
    // без неё все клавиши, идущие через OemWMIEvent, молча перестают работать.
    private static readonly int[] RestartDelaysMilliseconds = [2_000, 5_000, 15_000, 30_000];

    private readonly object _watcherLock = new();
    private ManagementEventWatcher? _watcher;
    private int _restartAttempt;
    private volatile bool _disposed;
    private long _lastEventTime;
    // Отрицательные значения, чтобы вскоре после загрузки системы, когда
    // TickCount64 ещё мал, первое нажатие не попадало под собственный порог.
    private long _lastMicMuteKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastCameraKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastScreenshotKeyTime = -HotkeyDebounceMilliseconds;

    internal PowerModeEventService(
        Action<bool> onModeChanged,
        Action<KeyboardBacklightLevel> onBacklightChanged,
        Action onMicMuteKey,
        Action onCameraKey,
        Action onScreenshotKey,
        Func<bool>? shouldIgnoreBacklightEvent = null)
    {
        _onModeChanged = onModeChanged;
        _onBacklightChanged = onBacklightChanged;
        _onMicMuteKey = onMicMuteKey;
        _onCameraKey = onCameraKey;
        _onScreenshotKey = onScreenshotKey;
        _shouldIgnoreBacklightEvent = shouldIgnoreBacklightEvent;
    }

    internal void Start()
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
        int delay;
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
            delay = RestartDelaysMilliseconds[Math.Min(_restartAttempt, RestartDelaysMilliseconds.Length - 1)];
            _restartAttempt++;
        }

        AppLog.Error($"HONOR WMI event subscription stopped ({eventArgs.Status}), reconnecting in {delay / 1000} s");
        _ = RestartAfterAsync(delay);
    }

    private async Task RestartAfterAsync(int delay)
    {
        await Task.Delay(delay).ConfigureAwait(false);
        if (_disposed)
            return;

        try
        {
            Start();
            lock (_watcherLock)
                _restartAttempt = 0;
            AppLog.Info("HONOR WMI event subscription restored");
        }
        catch (Exception exception)
        {
            int nextDelay;
            lock (_watcherLock)
            {
                if (_disposed)
                    return;
                nextDelay = RestartDelaysMilliseconds[Math.Min(_restartAttempt, RestartDelaysMilliseconds.Length - 1)];
                _restartAttempt++;
            }
            AppLog.Error($"Could not restore HONOR WMI event subscription, retrying in {nextDelay / 1000} s", exception);
            _ = RestartAfterAsync(nextDelay);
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

        if (code == 0x2A8)
        {
            // HUNTER на игровых моделях (issue #7). Событие сообщает итоговый
            // режим, а не нажатие, поэтому повтор безвреден и порог не нужен.
            HardwareSettings.HunterModeActive = true;
            HardwareSettings.PerformanceModeActive = false;
            _onModeChanged(false);
            return;
        }

        if (code is not (0x2A0 or 0x2A1 or 0x2A6))
            return;

        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastEventTime) < 500)
            return;

        Interlocked.Exchange(ref _lastEventTime, now);
        // 0x2A6 сообщает только факт переключения. Исходное состояние берётся
        // из настроек, а не из поля: режим меняют и из меню, и при пробуждении.
        var active = code switch
        {
            0x2A0 => false,
            0x2A1 => true,
            _ => !HardwareSettings.PerformanceModeActive
        };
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
