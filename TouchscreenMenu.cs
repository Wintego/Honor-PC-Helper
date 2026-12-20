namespace HonorPCHelper;

internal static class TouchscreenMenu
{
    /// <summary>Пункт есть только на моделях с сенсорным экраном; false - его нет.</summary>
    internal static bool Build(NativePopupMenu menu)
    {
        if (TouchscreenController.IsEnabled() is not { } enabled)
            return false;

        menu.AddItem(
            L.T("Сенсорный экран", "Touchscreen", "触摸屏"),
            async () => await ApplyAsync(!enabled),
            @checked: enabled,
            tooltip: L.T(
                "Галочка: экран принимает касания. Без галочки контроллер касаний выключен.",
                "Checked: the screen accepts touch. Unchecked: the touch controller is turned off.",
                "勾选：屏幕响应触控。取消勾选：触控控制器关闭。"));
        return true;
    }

    private static Task ApplyAsync(bool target)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunTouchscreenTaskAsync(target),
            "--set-touchscreen",
            target.ToString(),
            L.T("Не удалось переключить сенсорный экран.",
                "Could not switch the touchscreen.",
                "无法切换触摸屏。"),
            () => { });
}
