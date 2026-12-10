namespace HonorPCHelper;

internal static class DiscreteGpuMenu
{
    /// <summary>
    /// Подменю появляется, только если прошивка сообщила о горячем
    /// переключении: на моделях со встроенной графикой выбирать нечего.
    /// </summary>
    internal static void Build(NativePopupMenu menu, DiscreteGpuService service)
    {
        if (HardwareSettings.DiscreteGpuSupported != true)
            return;

        var sub = menu.AddSubMenu(
            L.T("Видеокарта (эксперимент)", "Graphics (experimental)", "显卡（实验性）"),
            L.T("Выключение дискретной видеокарты NVIDIA, пока она не нужна. Карта выключается после 30 секунд простоя и только если весь вывод изображения идёт через встроенную графику. При выходе из приложения она включается обратно.",
                "Turns the discrete NVIDIA graphics card off while it is not needed. The card is turned off after 30 seconds of idle time, and only if all displays run on the integrated graphics. It is turned back on when the app exits.",
                "在不需要时关闭 NVIDIA 独立显卡。显卡空闲 30 秒后、且所有显示输出都经由集成显卡时才会关闭。退出应用时会重新开启。"));

        var selected = HardwareSettings.DiscreteGpuMode;
        AddMode(sub, service, selected, DiscreteGpuMode.Both,
            L.T("Обе", "Both", "双显卡"),
            L.T("Приложение видеокарту не выключает. Если выключило раньше - включит обратно.",
                "The app does not turn the graphics card off. If it did so earlier, it turns the card back on.",
                "应用不会关闭独立显卡；若之前关闭过，会重新开启。"));
        AddMode(sub, service, selected, DiscreteGpuMode.IntegratedOnly,
            L.T("Только встроенная", "Integrated only", "仅集成显卡"),
            L.T("Дискретная видеокарта выключается всегда, кроме режима HUNTER.",
                "The discrete graphics card is always turned off, except in HUNTER mode.",
                "除 HUNTER 模式外，始终关闭独立显卡。"));
        AddMode(sub, service, selected, DiscreteGpuMode.ByPowerSource,
            L.T("По питанию", "By power source", "按供电方式"),
            L.T("От батареи - только встроенная, от сети - обе.",
                "Integrated only on battery, both on AC power.",
                "电池供电时仅用集成显卡，接通电源时使用双显卡。"));
    }

    private static void AddMode(
        NativePopupMenu menu, DiscreteGpuService service, DiscreteGpuMode selected,
        DiscreteGpuMode mode, string text, string tooltip)
    {
        menu.AddItem(
            text,
            () =>
            {
                HardwareSettings.DiscreteGpuMode = mode;
                AppLog.Info($"Discrete GPU: mode {mode} selected");
                // Выбор сделал человек, поэтому запрос UAC здесь допустим.
                service.Request("menu", Elevation.Interactive);
            },
            @checked: selected == mode,
            tooltip: tooltip);
    }
}
