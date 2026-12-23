namespace HonorPCHelper;

/// <summary>
/// Подменю трея «Батарея»: ограничение заряда, предупреждение о слабой зарядке
/// и износ. Группы разделены серыми заголовками, как в подменю «Тачпад».
/// </summary>
internal static class BatteryMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        BatteryProtectionMenu.Build(menu);

        menu.AddSeparator();
        menu.AddItem(
            L.T("Предупреждать о слабой зарядке", "Warn about a weak charger", "充电器功率偏低时提醒"),
            () => HardwareSettings.WeakChargerAlert = !HardwareSettings.WeakChargerAlert,
            @checked: HardwareSettings.WeakChargerAlert,
            tooltip: L.T(
                $"Если зарядное устройство даёт меньше {ChargerAlertService.MinimumWatts} Вт или батарея разряжается при подключённом питании.",
                $"When the charger provides less than {ChargerAlertService.MinimumWatts} W or the battery drains while plugged in.",
                $"当充电器功率低于 {ChargerAlertService.MinimumWatts} 瓦，或接通电源时电池仍在掉电。"));

        BuildHealth(menu);
    }

    private static void BuildHealth(NativePopupMenu menu)
    {
        if (BatteryHealthReader.Read() is not { } health)
            return;

        var full = (health.FullChargedCapacity / 1000.0).ToString("0.0");
        var designed = (health.DesignedCapacity / 1000.0).ToString("0.0");
        menu.AddSeparator();
        menu.AddItem(
            L.T($"Ёмкость: {health.Percent}% ({full} из {designed} Вт·ч)",
                $"Capacity: {health.Percent}% ({full} of {designed} Wh)",
                $"容量：{health.Percent}%（{full} / {designed} Wh）"),
            null,
            enabled: false);
        if (health.CycleCount > 0)
        {
            menu.AddItem(
                L.T($"Циклов заряда: {health.CycleCount}",
                    $"Charge cycles: {health.CycleCount}",
                    $"充电循环：{health.CycleCount} 次"),
                null,
                enabled: false);
        }
    }
}
