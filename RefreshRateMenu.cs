namespace HonorPCHelper;

internal static class RefreshRateMenu
{
    /// <summary>
    /// Строит группу частоты обновления: один список режимов вместо флажка
    /// и двух подменю. Частоты берутся у панели: в разрешении 3120x2080 их две,
    /// но у другой модели или при другом разрешении их может быть больше.
    ///
    /// Режимы хранятся прежними значениями: флажок переключения и частоты
    /// от батареи и от сети. "Всегда N Гц" - обе частоты равны N.
    /// </summary>
    internal static void Build(NativePopupMenu menu, Action onChanged)
    {
        var mode = RefreshRateController.Query();
        var rates = mode is { } current
            ? RefreshRateController.AvailableRates(current)
            // Несколько экранов: частоты панели неизвестны, но выбор всё равно
            // можно поменять - он подействует, когда экран останется один.
            : new SortedSet<uint> { HardwareSettings.BatteryRefreshRate, HardwareSettings.AcRefreshRate }.ToList();

        menu.AddItem(
            mode is { } active
                ? L.T($"Частота обновления (сейчас {active.Hertz} Гц)",
                    $"Refresh rate (now {active.Hertz} Hz)",
                    $"刷新率（当前 {active.Hertz} Hz）")
                : L.T("Частота обновления (несколько экранов)",
                    "Refresh rate (several displays)",
                    "刷新率（多个显示器）"),
            null,
            enabled: false);

        var switching = HardwareSettings.RefreshRateSwitch;
        var battery = HardwareSettings.BatteryRefreshRate;
        var ac = HardwareSettings.AcRefreshRate;
        var matched = !switching;

        menu.AddItem(
            L.T("Не менять", "Leave as is", "不更改"),
            () => Apply(onChanged, enabled: false),
            @checked: !switching,
            tooltip: L.T("Приложение частоту не трогает: её выбирает Windows.",
                "The app leaves the refresh rate to Windows.",
                "应用不更改刷新率，由 Windows 决定。"));

        if (rates.Count >= 2)
        {
            var (low, high) = (rates[0], rates[^1]);
            var isAuto = switching && battery == low && ac == high;
            matched |= isAuto;
            menu.AddItem(
                PairText(low, high),
                () => Apply(onChanged, enabled: true, low, high),
                @checked: isAuto,
                tooltip: L.T("Частота меняется при отключении и подключении зарядки. Меньше герц - дольше работает батарея.",
                    "The rate changes when the charger is unplugged or plugged in. Fewer hertz means longer battery life.",
                    "拔插电源时切换刷新率。刷新率越低，续航越长。"));
        }

        for (var index = rates.Count - 1; index >= 0; index--)
        {
            var rate = rates[index];
            var isFixed = switching && battery == rate && ac == rate;
            matched |= isFixed;
            menu.AddItem(
                L.T($"Всегда {rate} Гц", $"Always {rate} Hz", $"始终 {rate} Hz"),
                () => Apply(onChanged, enabled: true, rate, rate),
                @checked: isFixed,
                tooltip: L.T("Частота возвращается после сна и смены питания: драйвер сбрасывает её на заводскую.",
                    "The rate is restored after sleep and power changes: the driver resets it to the default.",
                    "睡眠唤醒和电源变化后恢复此刷新率：驱动会将其重置为默认值。"));
        }

        // Сохранённая пара не совпала ни с одним режимом - например, 90 и 120
        // на панели с тремя частотами. Показываем её, чтобы выбор не потерялся.
        if (!matched)
            menu.AddItem(PairText(battery, ac), null, @checked: true);

        menu.AddSeparator();
        menu.AddItem(
            L.T("Не менять в полноэкранном режиме", "Skip in full screen", "全屏时跳过"),
            () => HardwareSettings.SkipRefreshRateInFullScreen = !HardwareSettings.SkipRefreshRateInFullScreen,
            enabled: switching,
            @checked: HardwareSettings.SkipRefreshRateInFullScreen,
            tooltip: L.T("Игры и видео на весь экран сохраняют свою частоту.",
                "Full-screen games and video keep their refresh rate.",
                "全屏游戏和视频保持原有刷新率。"));
    }

    private static string PairText(uint battery, uint ac)
        => L.T($"{battery} Гц от батареи, {ac} Гц от сети",
            $"{battery} Hz on battery, {ac} Hz on AC",
            $"电池 {battery} Hz，电源 {ac} Hz");

    private static void Apply(Action onChanged, bool enabled, uint battery = 0, uint ac = 0)
    {
        if (enabled)
        {
            HardwareSettings.BatteryRefreshRate = battery;
            HardwareSettings.AcRefreshRate = ac;
        }
        HardwareSettings.RefreshRateSwitch = enabled;
        onChanged();
    }
}
