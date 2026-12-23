namespace HonorPCHelper;

internal static class BatteryProtectionMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        var knownMode = HardwareSettings.BatteryProtection;
        var fullChargeOnce = HardwareSettings.FullChargeOnce.HasValue;
        // Во время разовой зарядки отмечен только её пункт: снятое ограничение
        // в EC временное, а не выбор "Отключено".
        BatteryProtectionMode? currentMode = fullChargeOnce ? null : knownMode ?? BatteryProtectionMode.Home;

        menu.AddItem(L.T("Ограничение заряда", "Charge limit", "充电限制"), null, enabled: false);
        menu.AddItem(
            L.T("Отключено", "Disabled", "关闭"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Disabled),
            @checked: currentMode == BatteryProtectionMode.Disabled,
            tooltip: L.T(
                "Разрешить обычную зарядку до 100 %.",
                "Allow normal charging to 100%.",
                "允许正常充电至 100%。"));
        menu.AddSeparator();
        menu.AddItem(
            L.T("Дом (до 70%)", "Home (up to 70%)", "居家 (上限 70%)"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Home),
            @checked: currentMode == BatteryProtectionMode.Home,
            tooltip: L.T(
                "Зарядка останавливается на 70 %.",
                "Charging stops at 70%.",
                "充至 70% 停止充电。"));
        menu.AddItem(
            L.T("Офис (до 90%)", "Office (up to 90%)", "办公 (上限 90%)"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Office),
            @checked: currentMode == BatteryProtectionMode.Office,
            tooltip: L.T(
                "Зарядка останавливается на 90 %.",
                "Charging stops at 90%.",
                "充至 90% 停止充电。"));
        menu.AddItem(
            L.T("Путешествия (до 100%)", "Travel (up to 100%)", "出行 (上限 100%)"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Travel),
            @checked: currentMode == BatteryProtectionMode.Travel,
            tooltip: L.T(
                "Зарядка останавливается на 100 %.",
                "Charging stops at 100%.",
                "充至 100% 停止充电。"));

        // "Отключено" и "Путешествия" и так заряжают до 100 %.
        var canStart = knownMode is BatteryProtectionMode.Home or BatteryProtectionMode.Office;
        menu.AddSeparator();
        menu.AddItem(
            L.T("Зарядить до 100% один раз", "Charge to 100% once", "单次充满至 100%"),
            async () =>
            {
                if (fullChargeOnce)
                    await ApplyModeAsync(HardwareSettings.PreferredBatteryProtection ?? BatteryProtectionMode.Home);
                else if (knownMode is { } returnMode)
                    await StartFullChargeOnceAsync(returnMode);
            },
            enabled: fullChargeOnce || canStart,
            @checked: fullChargeOnce,
            tooltip: fullChargeOnce || canStart
                ? L.T(
                    "Снять ограничение на одну зарядку. Прежний режим вернётся после отключения от сети.",
                    "Lift the limit for one charge. The previous mode comes back when the charger is unplugged.",
                    "仅本次解除充电限制。拔下电源后恢复之前的模式。")
                : L.T(
                    "Нужно только в режимах \"Дом\" и \"Офис\": остальные и так заряжают до 100 %.",
                    "Only needed in Home and Office modes: the others already charge to 100%.",
                    "仅在居家和办公模式下需要：其他模式本来就会充至 100%。"));
    }

    private static Task StartFullChargeOnceAsync(BatteryProtectionMode returnMode)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunBatteryTaskAsync(BatteryProtectionMode.Disabled),
            "--set-battery-mode",
            BatteryProtectionMode.Disabled.ToString(),
            L.T("Не удалось запустить настройку батареи.",
                "Could not start battery configuration.",
                "无法启动电池设置。"),
            () => BatteryProtectionService.StartFullChargeOnce(returnMode));

    private static Task ApplyModeAsync(BatteryProtectionMode mode)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunBatteryTaskAsync(mode),
            "--set-battery-mode",
            mode.ToString(),
            L.T("Не удалось запустить настройку батареи.",
                "Could not start battery configuration.",
                "无法启动电池设置。"),
            () =>
            {
                HardwareSettings.FullChargeOnce = null;
                HardwareSettings.BatteryProtection = mode;
                // Выбор человека нужен и после пробуждения: опрос датчиков
                // перепишет BatteryProtection тем, что осталось в EC.
                HardwareSettings.PreferredBatteryProtection = mode;
            });
}
