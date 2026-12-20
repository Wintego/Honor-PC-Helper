namespace HonorPCHelper;

internal static class LidPowerOnMenu
{
    /// <summary>
    /// Пункт появляется, когда опрос датчиков хотя бы раз получил ответ прошивки:
    /// на моделях без команды его нет.
    /// </summary>
    internal static void Build(NativePopupMenu menu)
    {
        if (HardwareSettings.LidPowerOn is not { } enabled)
            return;

        menu.AddItem(
            L.T("Включать при открытии крышки", "Power on when lid opens", "开盖开机"),
            async () => await ApplyAsync(!enabled),
            @checked: enabled,
            tooltip: L.T(
                "Ноутбук включается, когда открывают крышку. Настройка хранится в BIOS.",
                "The laptop turns on when the lid is opened. The setting is stored in the BIOS.",
                "打开笔记本盖时自动开机。该设置保存在 BIOS 中。"));
    }

    private static Task ApplyAsync(bool target)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunLidPowerOnTaskAsync(target),
            "--set-lid-power-on",
            target.ToString(),
            L.T("Не удалось изменить включение при открытии крышки.",
                "Could not change the power-on-lid-open setting.",
                "无法更改开盖开机设置。"),
            () => HardwareSettings.LidPowerOn = target);
}
