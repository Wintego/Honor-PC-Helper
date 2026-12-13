namespace HonorPCHelper;

/// <summary>
/// Что прошивка сообщила о дискретной видеокарте. Support - байт ответа 06 2B,
/// State - байт ответа 06 2A; null - команда отклонена или не выполнялась.
/// </summary>
internal readonly record struct DiscreteGpuStatus(int? Support, int? State)
{
    // Состояния 06 2A: 0 - выключена, 1 - включена и свободна, 4 - включена
    // и занята; 2 и 3 - карта в процессе переключения.
    internal const int Off = 0;
    internal const int Idle = 1;
    internal const int Busy = 4;
    private const int HotSwitchSupportedValue = 3;

    internal bool HotSwitchSupported => Support == HotSwitchSupportedValue;
    internal bool IsOff => State == Off;
    internal bool IsOn => State is Idle or Busy;

    internal string Serialize(string requestId) => string.Join('|', requestId, Support, State);

    /// <summary>Разбирает ответ привилегированного экземпляра на запрос requestId.</summary>
    internal static bool TryParse(string? value, string requestId, out DiscreteGpuStatus status)
    {
        status = default;
        var parts = value?.Split('|');
        if (parts is not { Length: 3 } || parts[0] != requestId)
            return false;

        status = new DiscreteGpuStatus(ParseNullable(parts[1]), ParseNullable(parts[2]));
        return true;
    }

    internal static string Describe(int? state) => state switch
    {
        Off => "off",
        Idle => "on, idle",
        Busy => "on, busy",
        2 or 3 => $"switching ({state})",
        null => "unknown",
        _ => $"unexpected ({state})"
    };

    private static int? ParseNullable(string value)
        => int.TryParse(value, out var result) ? result : null;
}

/// <summary>
/// Горячее отключение дискретной видеокарты NVIDIA командами прошивки 06 29-2B.
/// Работает в привилегированном экземпляре: опрос состояния после команды
/// идёт каждые 250 мс, и запускать ради каждого чтения фоновую задачу
/// было бы слишком медленно.
///
/// Протокол на железе не проверен: на ZQC-P, где писался код, только
/// встроенная графика. Поэтому каждый шаг пишется в журнал.
/// </summary>
internal static class DiscreteGpuController
{
    private const ulong StateGetCommand = 0x00002A06;
    private const ulong SupportGetCommand = 0x00002B06;
    // 06 29 с индексом 0xAA, параметр в старшем байте: 1 - включить,
    // 0 - выключить, если карта свободна. Параметр 2 выключает и занятую
    // карту, обрывая работу приложений на ней, - его приложение не посылает.
    private const ulong SetCommand = 0x00AA2906;
    private const ulong EnableParameter = 1;
    private const ulong DisableParameter = 0;
    private const ulong PerformanceModeGetCommand = 0x00000E04;
    private const int HunterMode = 3;
    private const int PollIntervalMilliseconds = 250;
    private const int SettleTimeoutMilliseconds = 5_000;
    private const string VendorIntel = "VEN_8086";

    /// <summary>Читает поддержку и состояние и кладёт их в реестр для трея.</summary>
    internal static void ReadAndStore(string requestId)
    {
        using var session = new HonorWmiSession();
        var status = Read(session);
        HardwareSettings.DiscreteGpuSnapshot = status.Serialize(requestId);
        AppLog.Info($"Discrete GPU: support {status.Support?.ToString() ?? "unknown"}, "
            + $"state {DiscreteGpuStatus.Describe(status.State)}");
    }

    /// <summary>
    /// Значение - "On,&lt;запрос&gt;" или "Off,&lt;запрос&gt;". Итоговое состояние
    /// пишется в реестр под номером запроса и тогда, когда переключение не
    /// удалось: трею нужно знать, осталась ли карта выключенной.
    /// </summary>
    internal static bool Switch(string? value)
    {
        var separator = value?.IndexOf(',') ?? -1;
        if (value is null || separator <= 0)
            return false;

        var requestId = value[(separator + 1)..];
        bool enable;
        switch (value[..separator])
        {
            case "On":
                enable = true;
                break;
            case "Off":
                enable = false;
                break;
            default:
                return false;
        }

        using var session = new HonorWmiSession();
        try
        {
            var before = Read(session);
            AppLog.Info($"Discrete GPU: request {(enable ? "on" : "off")}, support {before.Support?.ToString() ?? "unknown"}, "
                + $"state {DiscreteGpuStatus.Describe(before.State)}");
            if (!before.HotSwitchSupported)
                throw new InvalidOperationException(L.T(
                    "Прошивка не поддерживает горячее переключение видеокарты.",
                    "The firmware does not support switching the graphics card on the fly.",
                    "固件不支持显卡热切换。"));

            if (enable)
                Enable(session, before.State);
            else
                Disable(session, before.State);
            return true;
        }
        finally
        {
            StoreFinalState(session, requestId);
        }
    }

    private static void Enable(HonorWmiSession session, int? state)
    {
        // Посреди переключения команду не шлём: сначала дожидаемся, чем оно кончится.
        if (state is not (DiscreteGpuStatus.Off or DiscreteGpuStatus.Idle or DiscreteGpuStatus.Busy))
            state = WaitForState(session, s => s is DiscreteGpuStatus.Off or DiscreteGpuStatus.Idle or DiscreteGpuStatus.Busy);

        if (state is DiscreteGpuStatus.Idle or DiscreteGpuStatus.Busy)
        {
            AppLog.Info("Discrete GPU: already on, nothing to do");
            return;
        }

        Send(session, EnableParameter);
        if (WaitForState(session, s => s is DiscreteGpuStatus.Idle or DiscreteGpuStatus.Busy)
            is DiscreteGpuStatus.Idle or DiscreteGpuStatus.Busy)
        {
            AppLog.Info("Discrete GPU: turned on");
            return;
        }

        throw new InvalidOperationException(L.T(
            "Дискретная видеокарта не включилась за 5 секунд.",
            "The discrete graphics card did not turn on within 5 seconds.",
            "独立显卡未在 5 秒内开启。"));
    }

    /// <summary>
    /// Выключает карту, только если всё ещё можно: между решением трея и
    /// этой командой человек мог запустить игру или подключить монитор.
    /// Отказ здесь не ошибка - трей увидит, что карта осталась включённой.
    /// </summary>
    private static void Disable(HonorWmiSession session, int? state)
    {
        if (state != DiscreteGpuStatus.Idle)
        {
            AppLog.Info("Discrete GPU: not idle, left on");
            return;
        }

        var performanceMode = ReadPerformanceMode(session);
        if (performanceMode is null or HunterMode)
        {
            AppLog.Info("Discrete GPU: HUNTER or unknown performance mode, left on");
            return;
        }

        if (!OutputsOnIntegrated(out var outputs))
        {
            AppLog.Info($"Discrete GPU: display outputs not all on Intel ({outputs}), left on");
            return;
        }

        try
        {
            Send(session, DisableParameter);
            if (WaitForState(session, s => s == DiscreteGpuStatus.Off) == DiscreteGpuStatus.Off)
            {
                AppLog.Info("Discrete GPU: turned off");
                return;
            }

            AppLog.Error("Discrete GPU did not turn off within 5 seconds, turning it back on");
        }
        catch (Exception exception)
        {
            AppLog.Error("Discrete GPU off command failed, turning it back on", exception);
        }

        // Карта могла застрять на полпути: включение возвращает её в рабочее состояние.
        Send(session, EnableParameter);
        var restored = WaitForState(session, s => s is DiscreteGpuStatus.Idle or DiscreteGpuStatus.Busy);
        AppLog.Info($"Discrete GPU: after rollback {DiscreteGpuStatus.Describe(restored)}");
        throw new InvalidOperationException(L.T(
            "Дискретная видеокарта не выключилась, она включена обратно.",
            "The discrete graphics card did not turn off and was turned back on.",
            "独立显卡未能关闭，已重新开启。"));
    }

    /// <summary>
    /// Все ли активные выходы изображения подключены к адаптеру Intel.
    /// Выход на NVIDIA (обычно HDMI или USB-C игровых моделей) погас бы вместе
    /// с картой. Адаптер без PCI-кода Intel, в том числе виртуальный
    /// (беспроводной монитор, DisplayLink), тоже считается помехой.
    /// </summary>
    internal static bool OutputsOnIntegrated(out string outputs)
    {
        var found = new List<string>();
        var allIntel = true;
        for (uint index = 0; ; index++)
        {
            var adapter = new NativeMethods.DisplayDevice
            {
                Size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.DisplayDevice>()
            };
            if (!NativeMethods.EnumDisplayDevicesW(null, index, ref adapter, 0))
                break;
            if ((adapter.StateFlags & NativeMethods.DisplayDeviceAttachedToDesktop) == 0)
                continue;

            found.Add($"{adapter.DeviceName}={adapter.DeviceId}");
            if (!adapter.DeviceId.Contains(VendorIntel, StringComparison.OrdinalIgnoreCase))
                allIntel = false;
        }

        outputs = found.Count > 0 ? string.Join("; ", found) : "none";
        // Пустой список - ответ, которому нельзя верить: экран всегда есть.
        return allIntel && found.Count > 0;
    }

    private static DiscreteGpuStatus Read(HonorWmiSession session)
    {
        var support = ReadByte(session, SupportGetCommand);
        // Без поддержки состояние не читаем: модель без дискретки отклоняла бы команду.
        var state = support is not null ? ReadByte(session, StateGetCommand) : null;
        return new DiscreteGpuStatus(support, state);
    }

    private static void Send(HonorWmiSession session, ulong parameter)
    {
        AppLog.Info($"Discrete GPU: sending 0x{SetCommand | (parameter << 24):X8}");
        session.Call(SetCommand | (parameter << 24));
    }

    /// <summary>
    /// Опрашивает состояние каждые 250 мс до 5 секунд. Возвращает последнее
    /// прочитанное значение; каждое изменение попадает в журнал.
    /// </summary>
    private static int? WaitForState(HonorWmiSession session, Func<int?, bool> reached)
    {
        int? last = null;
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < SettleTimeoutMilliseconds)
        {
            Thread.Sleep(PollIntervalMilliseconds);
            var state = ReadByte(session, StateGetCommand);
            if (state != last)
                AppLog.Info($"Discrete GPU: state {DiscreteGpuStatus.Describe(state)} after {Environment.TickCount64 - started} ms");
            last = state;
            if (reached(state))
                return state;
        }

        return last;
    }

    private static void StoreFinalState(HonorWmiSession session, string requestId)
    {
        try
        {
            HardwareSettings.DiscreteGpuSnapshot = Read(session).Serialize(requestId);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read discrete GPU state after switching", exception);
        }
    }

    private static int? ReadPerformanceMode(HonorWmiSession session) => ReadByte(session, PerformanceModeGetCommand);

    private static int? ReadByte(HonorWmiSession session, ulong command)
    {
        try
        {
            var output = session.Call(command);
            return output.Length > 1 ? output[1] : null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read HONOR WMI 0x{command:X4}", exception);
            return null;
        }
    }
}
