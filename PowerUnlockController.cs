namespace HonorPCHelper;

internal sealed class PowerUnlockController
{
    private const ulong PowerUnlockSetCommand = 0x00000F04;

    internal void SetEnabled(bool enabled)
    {
        if (enabled && !PerformanceModePolicy.CanEnable(out var reason))
            throw new InvalidOperationException(reason);

        using var session = new HonorWmiSession();
        var previous = HardwareSensorController.ReadPerformanceMode(session);
        if (previous is not (null or 0 or 1))
            throw new InvalidOperationException(L.T(
                "Текущим режимом управляет PC Manager.", "PC Manager controls the current mode.", "当前模式由电脑管家管理。"));
        var target = enabled ? 1 : 0;
        if (previous == target)
            return;
        session.Call(PowerUnlockSetCommand | ((ulong)target << 16));
        if (previous == null)
            return; // Earlier models only implement the write command.
        for (var i = 0; i < 5; i++)
        {
            if (HardwareSensorController.ReadPerformanceMode(session) == target)
                return;
            Thread.Sleep(80);
        }
        throw new InvalidOperationException(L.T("BIOS не подтвердил смену режима.",
            "The BIOS did not confirm the mode change.", "BIOS 未确认模式切换。"));
    }
}
