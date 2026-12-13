namespace HonorPCHelper;

internal static class PerformanceModeService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    internal static async Task SetAsync(bool target, Elevation elevation)
    {
        await Gate.WaitAsync();
        try
        {
            await ApplyAsync(target, elevation);
            // An interactive request can be waiting in UAC when AC is lost.
            if (target && !PerformanceModePolicy.CanEnable(out var reason))
            {
                await ApplyAsync(false, Elevation.Never);
                throw new InvalidOperationException(reason);
            }
        }
        finally { Gate.Release(); }
    }

    private static async Task ApplyAsync(bool target, Elevation elevation)
    {
        if (HardwareSettings.HunterModeActive)
            throw new InvalidOperationException(L.T("Сначала выключите HUNTER в PC Manager.",
                "Turn HUNTER off in PC Manager first.", "请先在电脑管家中关闭 HUNTER。"));
        if (target && !PerformanceModePolicy.CanEnable(out var reason))
            throw new InvalidOperationException(reason);
        if (HardwareSettings.PerformanceModeActive == target)
            return;
        if (!await PrivilegedHardware.TryRunPowerUnlockTaskAsync(target, elevation))
            throw new InvalidOperationException(L.T("Не удалось изменить режим производительности.",
                "Could not change performance mode.", "无法切换性能模式。"));
        HardwareSettings.PowerUnlock = target;
        HardwareSettings.PerformanceModeActive = target;
    }
}
