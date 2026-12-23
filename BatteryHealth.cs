using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>
/// Износ батареи по данным её контроллера. Ёмкости в мВт·ч; ноль в числе
/// циклов означает, что контроллер их не считает.
/// </summary>
internal readonly record struct BatteryHealth(uint DesignedCapacity, uint FullChargedCapacity, uint CycleCount)
{
    /// <summary>
    /// Доля паспортной ёмкости, которую батарея ещё держит. Новая батарея бывает
    /// чуть больше паспортной, а "103%" читалось бы как ошибка.
    /// </summary>
    internal int Percent => (int)Math.Min(100, Math.Round(FullChargedCapacity * 100.0 / DesignedCapacity));
}

/// <summary>
/// Читает износ прямо у драйвера батареи. Прав администратора это не требует.
/// WMI не подходит: на ZQC-P класс BatteryStaticData с паспортной ёмкостью
/// отвечает общей ошибкой.
/// </summary>
internal static class BatteryHealthReader
{
    // Показания меняются раз в несколько дней, а меню открывают подряд.
    private const int CacheMilliseconds = 60_000;

    private sealed record Sample(BatteryHealth? Health, long Ticks);

    private static Sample? _sample;
    private static bool _failureLogged;

    /// <summary>null - батареи нет или она не сообщает ёмкость.</summary>
    internal static BatteryHealth? Read()
    {
        var cached = Volatile.Read(ref _sample);
        if (cached is not null && Environment.TickCount64 - cached.Ticks < CacheMilliseconds)
            return cached.Health;

        BatteryHealth? health = null;
        try
        {
            health = Query();
        }
        catch (Exception exception)
        {
            if (!_failureLogged)
            {
                _failureLogged = true;
                AppLog.Error("Could not read battery health", exception);
            }
        }

        Volatile.Write(ref _sample, new Sample(health, Environment.TickCount64));
        return health;
    }

    private static BatteryHealth? Query()
    {
        var batteryClass = NativeMethods.GuidDeviceBattery;
        var set = NativeMethods.SetupDiGetClassDevsW(ref batteryClass, IntPtr.Zero, IntPtr.Zero,
            NativeMethods.DigcfPresent | NativeMethods.DigcfDeviceInterface);
        if (set == new IntPtr(-1))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        try
        {
            for (uint index = 0; ; index++)
            {
                var interfaceData = new NativeMethods.SpDeviceInterfaceData
                {
                    Size = (uint)Marshal.SizeOf<NativeMethods.SpDeviceInterfaceData>()
                };
                if (!NativeMethods.SetupDiEnumDeviceInterfaces(
                        set, IntPtr.Zero, ref batteryClass, index, ref interfaceData))
                    return null;

                if (QueryDevice(NativeMethods.GetDevicePath(set, ref interfaceData)) is { } health)
                    return health;
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static BatteryHealth? QueryDevice(string path)
    {
        using var device = NativeMethods.CreateFile(path, NativeMethods.GenericRead,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);
        if (device.IsInvalid)
            return null;

        // Метка меняется вместе с батареей; нулевая - отсек пуст.
        if (!NativeMethods.QueryBatteryTag(device, NativeMethods.IoctlBatteryQueryTag,
                0, sizeof(uint), out var tag, sizeof(uint), out _, IntPtr.Zero)
            || tag == 0)
            return null;

        var query = new NativeMethods.BatteryQueryInformation { BatteryTag = tag };
        if (!NativeMethods.QueryBatteryInformation(device, NativeMethods.IoctlBatteryQueryInformation,
                query, Marshal.SizeOf<NativeMethods.BatteryQueryInformation>(),
                out var information, Marshal.SizeOf<NativeMethods.BatteryInformation>(), out _, IntPtr.Zero))
            return null;

        return FromInformation(information);
    }

    /// <summary>
    /// null - это не батарея ноутбука (источник бесперебойного питания тоже
    /// числится батареей) или её ёмкость неизвестна либо дана не в мВт·ч.
    /// </summary>
    internal static BatteryHealth? FromInformation(in NativeMethods.BatteryInformation information)
    {
        if ((information.Capabilities & NativeMethods.BatterySystemBattery) == 0
            || (information.Capabilities & (NativeMethods.BatteryCapacityRelative | NativeMethods.BatteryIsShortTerm)) != 0
            || information.DesignedCapacity is 0 or NativeMethods.BatteryUnknownCapacity
            || information.FullChargedCapacity is 0 or NativeMethods.BatteryUnknownCapacity)
            return null;

        return new BatteryHealth(
            information.DesignedCapacity, information.FullChargedCapacity, information.CycleCount);
    }
}
