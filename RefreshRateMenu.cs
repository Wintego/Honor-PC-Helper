namespace HonorPCHelper;

internal static class RefreshRateMenu
{
    /// <summary>
    /// Строит подменю. Список частот берётся у панели: в разрешении 3120x2080
    /// их две, но у другой модели или при другом разрешении их может быть
    /// больше, и пункты меню должны совпадать с тем, что поддерживает экран.
    /// </summary>
    internal static void Build(NativePopupMenu menu, Action onChanged)
    {
        var mode = RefreshRateController.Query();
        IReadOnlyList<uint> rates = mode is { } current
            ? RefreshRateController.AvailableRates(current)
            : Array.Empty<uint>();

        menu.AddItem(
            L.T("Переключать частоту", "Switch refresh rate", "自动切换刷新率"),
            () =>
            {
                HardwareSettings.RefreshRateSwitch = !HardwareSettings.RefreshRateSwitch;
                onChanged();
            },
            @checked: HardwareSettings.RefreshRateSwitch,
            tooltip: mode is { } active
                ? L.T($"Сейчас {active.Width}×{active.Height} при {active.Hertz} Гц.",
                    $"Currently {active.Width}×{active.Height} at {active.Hertz} Hz.",
                    $"当前 {active.Width}×{active.Height}，{active.Hertz} Hz。")
                : L.T("Встроенный экран не найден: подключено несколько экранов. Частота не меняется.",
                    "Internal display not found: more than one display is connected. The refresh rate is left alone.",
                    "未找到内置屏幕（连接了多个显示器），不会切换刷新率。"));

        if (rates.Count > 0)
        {
            var batterySub = menu.AddSubMenu(
                L.T("От батареи", "On battery", "电池供电"),
                L.T("Частота обновления после отключения зарядки. Меньше герц - дольше работает батарея.",
                    "Refresh rate after AC power is disconnected. Fewer hertz means longer battery life.",
                    "断开电源后使用的刷新率。刷新率越低，续航越长。"));
            AddRates(batterySub, rates, HardwareSettings.BatteryRefreshRate,
                value => HardwareSettings.BatteryRefreshRate = value, onChanged);

            var acSub = menu.AddSubMenu(
                L.T("От сети", "On AC power", "接通电源"),
                L.T("Частота обновления после подключения зарядки.",
                    "Refresh rate after AC power is connected.",
                    "接通电源后使用的刷新率。"));
            AddRates(acSub, rates, HardwareSettings.AcRefreshRate,
                value => HardwareSettings.AcRefreshRate = value, onChanged);
        }

        menu.AddItem(
            L.T("Не менять в полноэкранном режиме", "Skip in full screen", "全屏时跳过"),
            () => HardwareSettings.SkipRefreshRateInFullScreen = !HardwareSettings.SkipRefreshRateInFullScreen,
            enabled: rates.Count > 0,
            @checked: HardwareSettings.SkipRefreshRateInFullScreen,
            tooltip: L.T("Игры и видео на весь экран сохраняют свою частоту.",
                "Full-screen games and video keep their refresh rate.",
                "全屏游戏和视频保持原有刷新率。"));
    }

    private static void AddRates(
        NativePopupMenu menu, IReadOnlyList<uint> rates, uint selected,
        Action<uint> apply, Action onChanged)
    {
        foreach (var rate in rates)
        {
            var hertz = rate;
            menu.AddItem(
                $"{rate} Hz",
                () =>
                {
                    apply(hertz);
                    onChanged();
                },
                @checked: selected == rate);
        }
    }
}
