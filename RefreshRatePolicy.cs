namespace HonorPCHelper;

/// <summary>
/// Какую частоту обновления должно иметь приложение при текущем источнике
/// питания. Отдельно от службы: правило читается в одном месте, а переключение
/// и повторные попытки остаются в RefreshRateService.
/// </summary>
internal static class RefreshRatePolicy
{
    /// <summary>
    /// Полноэкранное приложение: игра или видео занимают экран целиком, и смена
    /// режима вырвала бы из них кадр. Оболочка сообщает об этом через состояние
    /// уведомлений, отдельного опроса окон не нужно.
    /// </summary>
    internal static bool IsFullScreen()
        => NativeMethods.SHQueryUserNotificationState(out var state) == 0
           && state is NativeMethods.QunsRunningD3dFullScreen or NativeMethods.QunsPresentationMode;

    /// <summary>
    /// Частота для текущего источника питания, Гц. null - переключать нечего:
    /// функция выключена, частота для этого источника не задана или на экране
    /// полноэкранное приложение.
    /// </summary>
    internal static uint? Target(uint profileRate = 0)
    {
        if (!HardwareSettings.RefreshRateSwitch && profileRate == 0)
            return null;

        var onBattery = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
        var target = profileRate != 0 ? profileRate : onBattery
            ? HardwareSettings.BatteryRefreshRate
            : HardwareSettings.AcRefreshRate;
        if (target == 0)
            return null;

        if (HardwareSettings.SkipRefreshRateInFullScreen && IsFullScreen())
            return null;

        return target;
    }
}
