namespace HonorPCHelper;

/// <summary>
/// Предупреждает, что зарядное устройство не справляется. Поводов три:
/// после подключения согласована маленькая мощность, прошивка сама прислала
/// событие о слабом блоке или батарея разряжается, хотя питание подключено.
///
/// Своего таймера нет: проверки начинаются с событий питания, которые Windows
/// присылает при смене источника и на каждый процент заряда. На одно
/// подключение приходится не больше одного предупреждения. Блок, подключённый
/// до запуска приложения, по мощности не проверяется - иначе о привычной
/// слабой зарядке на рабочем столе напоминал бы каждый вход в систему.
/// </summary>
internal sealed class ChargerAlertService : IDisposable
{
    // Блоки USB-PD идут ступенями 45 и 60/65 Вт. Штатные для MagicBook - от 65,
    // так что под порог попадают зарядки от телефонов и планшетов.
    internal const int MinimumWatts = 60;

    // Сразу после подключения USB-PD ещё договаривается, и контракт временно
    // может быть минимальным. Поэтому пауза, а перед предупреждением - второе чтение.
    private const int NegotiationDelayMilliseconds = 3_000;

    // Короткий разряд при питании от сети обычен: под пиком нагрузки батарея
    // помогает и мощному блоку. Предупреждаем, только если он держится минуту.
    private const double DrainWatts = -2.0;
    private const int DrainSamples = 3;
    private const int DrainSampleIntervalMilliseconds = 30_000;

    // Прошивка может прислать событие раньше, чем Windows узнает о подключении.
    // Более старое событие к новому подключению не относится: совсем слабый
    // блок Windows источником питания не считает, и до неё дело не доходит.
    private const int FirmwareReportLifetimeMilliseconds = 10_000;

    private readonly Action<string, string> _notify;
    private readonly Lock _gate = new();
    private bool _online = IsOnline();
    // Номер подключения: проверка, начатая до отключения кабеля, узнаёт по нему,
    // что её результат уже никому не нужен.
    private int _connection;
    private bool _notified;
    // Время события прошивки; null - к этому подключению она претензий не имела.
    private long? _firmwareReportTime;
    // Подключение, мощность которого сейчас проверяется: прошивка может прислать
    // событие пачкой, а второй такой же проверке сообщить нечего.
    private int? _contractCheck;
    private int _drainCheckRunning;
    private volatile bool _disposed;

    /// <param name="notify">Показывает уведомление: заголовок и текст.</param>
    internal ChargerAlertService(Action<string, string> notify) => _notify = notify;

    private static bool IsOnline()
        => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;

    /// <summary>Источник питания или заряд изменились.</summary>
    internal void OnPowerStatusChanged()
    {
        if (_disposed)
            return;

        var online = IsOnline();
        bool pluggedIn;
        int connection;
        lock (_gate)
        {
            pluggedIn = online && !_online;
            if (online != _online)
            {
                _online = online;
                _connection++;
                _notified = false;
                if (!online || Environment.TickCount64 - _firmwareReportTime > FirmwareReportLifetimeMilliseconds)
                    _firmwareReportTime = null;
            }

            if (!online || _notified)
                return;
            connection = _connection;
        }

        if (!HardwareSettings.WeakChargerAlert)
            return;

        if (pluggedIn)
            StartContractCheck(connection);
        else
            _ = CheckDrainAsync(connection);
    }

    /// <summary>
    /// Прошивка назвала блок слабым или нестандартным. Событие может обогнать
    /// сообщение Windows о подключении, поэтому запоминается: проверка, которую
    /// начнёт подключение, его учтёт.
    /// </summary>
    internal void OnWeakChargerEvent()
    {
        if (_disposed)
            return;

        int connection;
        lock (_gate)
        {
            if (_firmwareReportTime is null)
                AppLog.Info("Firmware reported a weak or non-standard charger");
            _firmwareReportTime = Environment.TickCount64;
            if (_notified)
                return;
            connection = _connection;
        }

        if (HardwareSettings.WeakChargerAlert)
            StartContractCheck(connection);
    }

    /// <summary>Прошивка сообщила об ошибке питания через USB-C.</summary>
    internal void OnUsbPowerErrorEvent()
    {
        if (_disposed)
            return;

        AppLog.Info("Firmware reported a USB-C power error");
        if (!HardwareSettings.WeakChargerAlert)
            return;

        _notify(
            L.T("Ошибка питания по USB-C", "USB-C power error", "USB-C 供电错误"),
            L.T("Проверьте кабель и зарядное устройство.",
                "Check the cable and the charger.",
                "请检查数据线和充电器。"));
    }

    /// <summary>
    /// Стоит ли предупреждать. Неизвестная мощность сама по себе не повод:
    /// часть моделей её не сообщает.
    /// </summary>
    internal static bool IsWeak(int? watts, bool reportedByFirmware)
        => reportedByFirmware || watts < MinimumWatts;

    private void StartContractCheck(int connection)
    {
        lock (_gate)
        {
            if (_contractCheck == connection)
                return;
            _contractCheck = connection;
        }

        _ = CheckContractAsync(connection);
    }

    private async Task CheckContractAsync(int connection)
    {
        try
        {
            await Task.Delay(NegotiationDelayMilliseconds);
            if (!IsCurrent(connection, out var reported))
                return;

            var watts = await ReadChargerWattsAsync();
            if (watts is null or < MinimumWatts || reported)
            {
                await Task.Delay(NegotiationDelayMilliseconds);
                if (!IsCurrent(connection, out reported))
                    return;
                watts = await ReadChargerWattsAsync();
            }

            if (!IsCurrent(connection, out reported))
                return;

            AppLog.Info($"Charger check: {watts?.ToString() ?? "unknown"} W, reported by firmware: {reported}");
            if (!IsWeak(watts, reported) || !TryClaim(connection))
                return;

            _notify(
                L.T("Слабая зарядка", "Weak charger", "充电器功率偏低"),
                watts is { } value
                    ? L.T($"Зарядное устройство даёт {value} Вт. Под нагрузкой батарея может разряжаться.",
                        $"The charger provides {value} W. The battery may drain under load.",
                        $"充电器仅提供 {value} 瓦，高负载时电池可能会掉电。")
                    : L.T("Под нагрузкой батарея может разряжаться.",
                        "The battery may drain under load.",
                        "高负载时电池可能会掉电。"));
        }
        catch (Exception exception)
        {
            AppLog.Error("Charger check failed", exception);
        }
        finally
        {
            lock (_gate)
            {
                // Кабель могли переподключить: тогда здесь уже номер новой проверки.
                if (_contractCheck == connection)
                    _contractCheck = null;
            }
        }
    }

    private async Task CheckDrainAsync(int connection)
    {
        if (Interlocked.Exchange(ref _drainCheckRunning, 1) != 0)
            return;

        try
        {
            for (var sample = 1; ; sample++)
            {
                if (IsAboveChargeLimit())
                    return;

                var watts = await Task.Run(DiagnosticsService.ReadBatteryPowerWatts);
                // Отсутствие значения - тоже не разряд.
                if (!(watts <= DrainWatts))
                    return;
                if (sample == DrainSamples)
                    break;

                await Task.Delay(DrainSampleIntervalMilliseconds);
                if (!IsCurrent(connection, out _))
                    return;
            }

            if (!TryClaim(connection))
                return;

            AppLog.Info("Battery keeps discharging on AC power");
            _notify(
                L.T("Зарядки не хватает", "Charger can't keep up", "充电器功率不足"),
                L.T("Питание подключено, но батарея разряжается.",
                    "The charger is connected, but the battery is draining.",
                    "已连接电源，但电池仍在掉电。"));
        }
        catch (Exception exception)
        {
            AppLog.Error("Battery drain check failed", exception);
        }
        finally
        {
            Interlocked.Exchange(ref _drainCheckRunning, 0);
        }
    }

    /// <summary>
    /// Заряд выше ограничения: батарея может снижать его намеренно, и блок
    /// питания тут ни при чём.
    /// </summary>
    private static bool IsAboveChargeLimit()
        => HardwareSettings.BatteryProtection is { } mode
           && Math.Round(SystemInformation.PowerStatus.BatteryLifePercent * 100)
               > BatteryProtectionController.Thresholds(mode).End;

    /// <summary>
    /// Мощность из свежего опроса датчиков; null - неизвестна. Человек проверку
    /// не запускал, поэтому без фоновой задачи она молча пропускается.
    /// </summary>
    private static async Task<int?> ReadChargerWattsAsync()
        => await PrivilegedHardware.TryReadSensorsSilentlyAsync()
           && HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var snapshot)
            ? snapshot.ChargerWatts
            : null;

    private bool IsCurrent(int connection, out bool reportedByFirmware)
    {
        lock (_gate)
        {
            reportedByFirmware = _firmwareReportTime.HasValue;
            return !_disposed && _connection == connection && !_notified;
        }
    }

    /// <summary>Право на единственное предупреждение за подключение.</summary>
    private bool TryClaim(int connection)
    {
        lock (_gate)
        {
            // Пока шла проверка, предупреждения могли выключить в меню.
            if (_disposed || _connection != connection || _notified
                || !HardwareSettings.WeakChargerAlert)
                return false;

            _notified = true;
            return true;
        }
    }

    public void Dispose() => _disposed = true;
}
