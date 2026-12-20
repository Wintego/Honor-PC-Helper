namespace HonorPCHelper;

internal sealed class TouchpadBrightnessService : IDisposable
{
    private const byte DirectionUp = 0x01;
    private const byte DirectionDown = 0x02;
    private const int RepeatSuppressMilliseconds = 150;
    // Одно нажатие в углу даёт одно событие, но закрытие окна - не то действие,
    // которое можно повторить из-за дребезга.
    private const int ActionSuppressMilliseconds = 400;
    // Шаг запасного пути WmiSetBrightness: мельче прошивочных 10%,
    // чтобы движение по краю тачпада меняло яркость плавно.
    private const int BrightnessStepPercent = 3;

    private readonly Action<string> _reportError;
    private readonly Lock _actionLock = new();
    private readonly Lock _lifecycleLock = new();
    private CancellationTokenSource _cancellation = new();
    private (byte Type, byte Direction, long Time) _lastGesture;
    private (byte Type, long Time) _lastAction;
    private bool _disposed;

    internal TouchpadBrightnessService(Action<string> reportError)
    {
        _reportError = reportError;
    }

    // Проверяет по интерфейсному пути устройства (WM_DEVICECHANGE), относится ли оно
    // к поддерживаемым тачпадам, чтобы не перезапускать читателей на чужие устройства.
    // VID и PID в пути есть только у USB-тачпадов: I2C-тачпад виден как
    // HID\TOPS010&COL07, поэтому сверяются и идентификаторы, найденные при запуске.
    // Нужны и VID, и PID: у Goodix тот же VID бывает, например, у сканера отпечатков.
    internal static bool IsSupportedDevicePath(string devicePath)
    {
        if (DeviceIdFromPath(devicePath) is { } deviceId)
        {
            lock (KnownDeviceIds)
            {
                if (KnownDeviceIds.Contains(deviceId))
                    return true;
            }
        }

        return TouchpadVendorLink.SupportedDevices.Any(device =>
            devicePath.Contains($"vid_{device.Vendor:x4}&pid_{device.Product:x4}", StringComparison.OrdinalIgnoreCase));
    }

    private static readonly HashSet<string> KnownDeviceIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Идентификатор устройства из пути \\?\hid#tops010&amp;col07#5&amp;...#{guid}:
    /// сегмент после hid# без номера коллекции - tops010 или vid_27c6&amp;pid_0f9a.
    /// </summary>
    private static string? DeviceIdFromPath(string devicePath)
    {
        var start = devicePath.IndexOf("hid#", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return null;
        start += 4;
        var end = devicePath.IndexOf('#', start);
        if (end < 0)
            return null;
        var segment = devicePath[start..end];
        var collection = segment.IndexOf("&col", StringComparison.OrdinalIgnoreCase);
        return collection >= 0 ? segment[..collection] : segment;
    }

    internal void Start()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            if (!StartCore(_cancellation.Token))
                _reportError(L.T("Совместимый тачпад Honor не найден.",
                    "No compatible Honor touchpad was found.",
                    "未找到兼容的荣耀触控板。"));
        }
    }

    // Пересоздаёт читателей после подключения/отключения устройства
    // (сон, переустановка драйвера тачпада): старые хендлы к этому моменту мертвы.
    internal void Restart()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            _cancellation.Cancel();
            _cancellation.Dispose();
            _cancellation = new CancellationTokenSource();
            if (StartCore(_cancellation.Token))
                AppLog.Info("Touchpad readers restarted after device change");
        }
    }

    private bool StartCore(CancellationToken cancellation)
    {
        try
        {
            var candidates = HidDevice.Enumerate()
                .Where(device => TouchpadVendorLink.SupportedDevices.Contains((device.VendorId, device.ProductId)))
                .Where(device => device.UsagePage >= 0xFF00)
                .ToArray();

            foreach (var device in candidates)
            {
                if (DeviceIdFromPath(device.Path) is { } deviceId)
                {
                    lock (KnownDeviceIds)
                        KnownDeviceIds.Add(deviceId);
                }
                _ = ReadDevice(device, cancellation);
            }


            return candidates.Length > 0;
        }
        catch (Exception exception)
        {
            _reportError(L.T(
                $"Ошибка запуска тачпада: {exception.Message}",
                $"Touchpad startup failed: {exception.Message}",
                $"触控板启动失败：{exception.Message}"));
            return false;
        }
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            _disposed = true;
            _cancellation.Cancel();
            _cancellation.Dispose();
        }
    }

    private async Task ReadDevice(HidDeviceInfo device, CancellationToken cancellation)
    {
        using var handle = device.OpenForReading();
        if (handle.IsInvalid)
            return;

        try
        {
            await using var stream = new FileStream(handle, FileAccess.Read,
                Math.Max(device.InputReportLength, (ushort)64), true);
            var buffer = new byte[Math.Max(device.InputReportLength, (ushort)64)];
            while (!cancellation.IsCancellationRequested)
            {
                var count = await stream.ReadAsync(buffer, cancellation);
                if (count == 0)
                    break;
                if (count >= 3 && buffer[0] == TouchpadVendorLink.ReportId)
                    ProcessGesture(buffer[1], buffer[2]);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            // Устройство пропало (сон, переустановка драйвера) - читатель завершается,
            // WM_DEVICECHANGE перезапустит его при появлении устройства.
            AppLog.Error($"Touchpad reader stopped: {exception.Message}");
        }
    }

    /// <summary>
    /// Жесты, действие которых выполняет helper: углы и свайп двумя пальцами.
    /// true - репорт относился к ним, даже если жест выключен в меню.
    /// </summary>
    private bool TryProcessAction(byte type, byte value)
    {
        TouchpadEdgeGesture gesture;
        Action action;
        if (value == TouchpadVendorLink.CornerEventValue
            && type is TouchpadVendorLink.TopLeftCornerEvent or TouchpadVendorLink.TopRightCornerEvent)
        {
            gesture = TouchpadEdgeGesture.WindowCorners;
            action = type == TouchpadVendorLink.TopLeftCornerEvent
                ? TouchpadWindowActions.MinimizeForeground
                : TouchpadWindowActions.CloseForeground;
        }
        else if (type == TouchpadVendorLink.ControlCenterEvent && value == TouchpadVendorLink.ControlCenterEventValue)
        {
            gesture = TouchpadEdgeGesture.QuickSettings;
            action = TouchpadWindowActions.OpenQuickSettings;
        }
        else
        {
            return false;
        }

        // Прошивка присылает событие, пока флаг в ней включён, - например,
        // после PC Manager. Выключенный в меню жест молча пропускается.
        if (!TouchpadGesturesController.IsEnabled(gesture))
            return true;

        lock (_actionLock)
        {
            var now = Environment.TickCount64;
            if (_lastAction.Type == type && now - _lastAction.Time < ActionSuppressMilliseconds)
                return true;
            _lastAction = (type, now);
        }

        try
        {
            action();
        }
        catch (Exception exception)
        {
            AppLog.Error($"Touchpad gesture 0E {type:X2} {value:X2} failed", exception);
        }
        return true;
    }

    private void ProcessGesture(byte type, byte direction)
    {
        if (TryProcessAction(type, direction))
            return;

        if (type != TouchpadVendorLink.GestureEventCommand
            || direction is not (DirectionUp or DirectionDown))
            return;

        lock (_actionLock)
        {
            var now = Environment.TickCount64;
            if (_lastGesture.Type == type && _lastGesture.Direction == direction
                && now - _lastGesture.Time < RepeatSuppressMilliseconds)
                return;
            _lastGesture = (type, direction, now);

            try
            {
                var up = direction == DirectionUp;
                // Порядок как у PC Manager: сначала ACPI-WMI Honor - шаг делает прошивка,
                // Windows сама рисует штатный OSD. Запасной путь - WmiSetBrightness:
                // яркость меняется, но OSD не будет.
                if (!HonorAcpiBrightness.TryStep(up))
                    BrightnessController.Change(up ? BrightnessStepPercent : -BrightnessStepPercent);
            }
            catch (Exception exception)
            {
                _reportError(L.T(
                    $"Не удалось изменить яркость: {exception.Message}",
                    $"Could not change brightness: {exception.Message}",
                    $"无法调整亮度：{exception.Message}"));
            }
        }
    }
}
