using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>
/// Частота обновления встроенной панели.
///
/// Панель ZQC-P работает на 3120x2080 и поддерживает только 60 и 120 Гц,
/// поэтому режим задаётся одной частотой в пределах текущего разрешения.
/// Смена режима не требует прав администратора: ChangeDisplaySettingsEx
/// работает от имени обычного пользователя.
///
/// Приложение трогает режим только тогда, когда подключён ровно один экран.
/// Док-станция с внешним монитором, режим расширенного рабочего стола и
/// виртуальные дисплеи (беспроводной монитор, IDD) дают несколько устройств
/// вывода, и какое из них человек считает главным, приложение не знает:
/// в этом случае частота остаётся такой, какую выбрала система.
/// </summary>
internal static class RefreshRateController
{
    /// <summary>Текущий режим экрана: устройство вывода, разрешение и частота.</summary>
    internal readonly record struct DisplayMode(string DeviceName, uint Width, uint Height, uint Hertz);

    /// <summary>
    /// Текущий режим, если к системе подключён ровно один экран.
    /// null - экранов несколько или режим прочитать не удалось.
    /// </summary>
    internal static DisplayMode? Query()
    {
        if (SingleDisplayDevice() is not { } device)
            return null;

        var current = NewMode();
        if (!NativeMethods.EnumDisplaySettingsW(device, NativeMethods.EnumCurrentSettings, ref current))
            return null;
        if (current.DisplayFrequency == 0)
            return null;

        return new DisplayMode(device, current.PelsWidth, current.PelsHeight, current.DisplayFrequency);
    }

    /// <summary>Частоты, которые панель поддерживает в текущем разрешении.</summary>
    internal static IReadOnlyList<uint> AvailableRates(DisplayMode mode)
    {
        // SortedSet: перечисление режимов отдаёт каждую частоту по нескольку раз,
        // по одному разу на глубину цвета и способ развёртки.
        var rates = new SortedSet<uint>();
        for (var index = 0; ; index++)
        {
            var candidate = NewMode();
            if (!NativeMethods.EnumDisplaySettingsW(mode.DeviceName, index, ref candidate))
                break;
            if (candidate.PelsWidth != mode.Width || candidate.PelsHeight != mode.Height)
                continue;
            if (candidate.BitsPerPel != 32)
                continue;
            if (candidate.DisplayFrequency == 0)
                continue;
            rates.Add(candidate.DisplayFrequency);
        }

        return [.. rates];
    }

    /// <summary>
    /// Ближайшая поддерживаемая частота: выбранные в меню 120 Гц на панели,
    /// которая умеет только 60, превращаются в 60, а не в отказ от переключения.
    /// </summary>
    internal static uint Nearest(IReadOnlyList<uint> available, uint desired)
    {
        var best = available[0];
        foreach (var rate in available)
        {
            if (Math.Abs((long)rate - desired) < Math.Abs((long)best - desired))
                best = rate;
        }

        return best;
    }

    /// <summary>
    /// Следующая частота по кругу; null - выбирать не из чего. Часть панелей
    /// отдаёт одну частоту двумя режимами, 59 и 60 или 119 и 120: из такой пары
    /// остаётся старшая, иначе нажатие ничего бы не меняло.
    /// </summary>
    internal static uint? Next(IReadOnlyList<uint> available, uint current)
    {
        var rates = available.Where(rate => !available.Contains(rate + 1)).ToList();
        if (rates.Count < 2)
            return null;

        foreach (var rate in rates)
        {
            if (rate > current + 1)
                return rate;
        }

        return rates[0];
    }

    /// <summary>
    /// Переключает частоту в текущем разрешении и проверяет результат чтением
    /// режима: драйвер Intel принимает запрос и в редких случаях оставляет
    /// прежнюю частоту, поэтому успешный код возврата ещё ничего не значит.
    /// </summary>
    internal static bool TrySet(DisplayMode mode, uint hertz)
    {
        var requested = NewMode();
        if (!NativeMethods.EnumDisplaySettingsW(mode.DeviceName, NativeMethods.EnumCurrentSettings, ref requested))
            return false;

        requested.DisplayFrequency = hertz;
        requested.Fields |= NativeMethods.DmDisplayFrequency;
        if (NativeMethods.ChangeDisplaySettingsExW(
                mode.DeviceName, ref requested, IntPtr.Zero, NativeMethods.CdsTest, IntPtr.Zero)
            != NativeMethods.DispChangeSuccessful)
            return false;

        var result = NativeMethods.ChangeDisplaySettingsExW(
            mode.DeviceName, ref requested, IntPtr.Zero, NativeMethods.CdsUpdateRegistry, IntPtr.Zero);
        if (result != NativeMethods.DispChangeSuccessful)
            return false;

        return Query() is { } applied && applied.Hertz == hertz;
    }

    private static NativeMethods.DevMode NewMode() => new()
    {
        Size = (ushort)Marshal.SizeOf<NativeMethods.DevMode>()
    };

    private static NativeMethods.DisplayDevice NewDevice() => new()
    {
        Size = Marshal.SizeOf<NativeMethods.DisplayDevice>()
    };

    /// <summary>
    /// Имя устройства вывода единственного экрана. Адаптеры без подключённого
    /// монитора (виртуальные дисплеи в том числе) пропускаются: у них нет
    /// режима, который можно было бы переключить.
    /// </summary>
    private static string? SingleDisplayDevice()
    {
        string? only = null;
        var displays = 0;

        for (uint index = 0; ; index++)
        {
            var adapter = NewDevice();
            if (!NativeMethods.EnumDisplayDevicesW(null, index, ref adapter, 0))
                break;
            if ((adapter.StateFlags & NativeMethods.DisplayDeviceAttachedToDesktop) == 0)
                continue;

            var monitors = AttachedMonitorCount(adapter.DeviceName);
            if (monitors == 0)
                continue;
            if (monitors > 1)
                return null;

            only = adapter.DeviceName;
            if (++displays > 1)
                return null;
        }

        return displays == 1 ? only : null;
    }

    private static int AttachedMonitorCount(string adapterName)
    {
        var count = 0;
        for (uint index = 0; ; index++)
        {
            var monitor = NewDevice();
            if (!NativeMethods.EnumDisplayDevicesW(adapterName, index, ref monitor, 0))
                break;
            if ((monitor.StateFlags & NativeMethods.DisplayDeviceAttachedToDesktop) != 0)
                count++;
        }

        return count;
    }
}
