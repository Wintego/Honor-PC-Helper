namespace HonorPCHelper;

internal readonly record struct TopUp(ChargeRange Previous, long Until)
{
    internal string Encode() => $"{Previous.Encode()}|{Until}";
    internal static TopUp? Parse(string? text)
    {
        var fields = text?.Split('|');
        return fields is { Length: 2 } && ChargeRange.Parse(fields[0]) is { } range
            && long.TryParse(fields[1], out var until) ? new(range, until) : null;
    }
}

/// <summary>Serializes manual changes, temporary full charging and EC recovery.</summary>
internal sealed class BatteryProtectionService : IDisposable
{
    private readonly int _checkDelayMilliseconds;
    private readonly Func<bool?> _onAc;
    private readonly SemaphoreSlim _restoreLock = new(1, 1);
    private volatile bool _disposed;
    private int _revision;

    internal BatteryProtectionService(Func<bool?> onAc, int checkDelayMilliseconds = 3000)
    {
        _onAc = onAc;
        _checkDelayMilliseconds = checkDelayMilliseconds;
    }

    internal TopUp? Pending => TopUp.Parse(HardwareSettings.TopUp);
    private ChargeRange? Target => Pending is { } plan
        ? ShouldRestore(plan) ? plan.Previous : ChargeRange.Full
        : HardwareSettings.PreferredBatteryProtection;

    private bool ShouldRestore(TopUp plan) =>
        _onAc() == false || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= plan.Until;

    internal Task SetAsync(ChargeRange range)
        => ChangeAsync(async () =>
        {
            if (!range.IsValid)
                throw new ArgumentOutOfRangeException(nameof(range));
            await WriteAsync(range, Elevation.Interactive);
            HardwareSettings.PreferredBatteryProtection = range;
            HardwareSettings.TopUp = null;
        });

    internal Task ToggleTopUpAsync(TopUp? expected = null)
        => ChangeAsync(async () =>
        {
            // A menu may have been open during an automatic restore. Do not
            // start a second full charge from an obsolete Restore action.
            if (Pending != expected)
                return;
            if (expected is { } plan)
            {
                await FinishAsync(plan, Elevation.Interactive);
                return;
            }
            if (_onAc() != true || !await PrivilegedHardware.TryReadSensorsTaskAsync()
                || ReadThresholds() is not { } previous || previous == ChargeRange.Full || _onAc() != true)
                throw new InvalidOperationException(L.T(
                    "Подключите питание и проверьте, что ноутбук сообщает действующий лимит заряда.",
                    "Connect AC power and check that your laptop reports an active charge limit.",
                    "请连接电源并确认电脑已报告有效的充电限制。"));

            // Persist recovery before touching the EC. A crash cannot erase the
            // only copy of the user's previous range. Stop after a day at most.
            var temporary = new TopUp(previous, DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds());
            HardwareSettings.TopUp = temporary.Encode();
            try
            {
                await WriteAsync(ChargeRange.Full, Elevation.Interactive);
            }
            catch
            {
                HardwareSettings.TopUp = (temporary with { Until = 0 }).Encode();
                throw;
            }
            if (_onAc() == false)
                await FinishAsync(temporary, Elevation.Never);
        });

    internal async Task RestoreTopUpIfDueAsync()
    {
        if (_disposed || Pending is not { } plan || !ShouldRestore(plan))
            return;
        try
        {
            await ChangeAsync(async () =>
            {
                if (Pending == plan)
                    await FinishAsync(plan, Elevation.Never);
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not restore temporary charge limit, will retry", ex);
        }
    }

    private static async Task FinishAsync(TopUp plan, Elevation elevation)
    {
        // If the task is temporarily unavailable a reconnect must not lose this request.
        HardwareSettings.TopUp = (plan with { Until = 0 }).Encode();
        await WriteAsync(plan.Previous, elevation);
        HardwareSettings.PreferredBatteryProtection = plan.Previous;
        HardwareSettings.TopUp = null;
    }

    private static async Task WriteAsync(ChargeRange range, Elevation elevation)
    {
        if (!await PrivilegedHardware.TryRunBatteryTaskAsync(range, elevation))
            throw new InvalidOperationException(L.T("Не удалось применить пороги заряда.",
                "Could not set charge limits.", "无法设置充电阈值。"));
        HardwareSettings.BatteryProtection = range;
    }

    private async Task ChangeAsync(Func<Task> change)
    {
        Interlocked.Increment(ref _revision);
        await _restoreLock.WaitAsync();
        try
        {
            if (!_disposed)
                await change();
        }
        finally { _restoreLock.Release(); }
    }

    // Some models reset the thresholds several seconds after wake. A newer
    // request always wins, even during a sensor read or a firmware write.
    internal async Task RestoreAfterResumeAsync()
    {
        await RestoreTopUpIfDueAsync();
        var revision = Volatile.Read(ref _revision);
        if (_disposed || Target is not { } preferred || !PrivilegedHardware.AreTasksAvailable())
            return;

        bool Obsolete() => _disposed || revision != Volatile.Read(ref _revision) || Target != preferred;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Task.Delay(_checkDelayMilliseconds);
            if (Obsolete())
                return;

            await _restoreLock.WaitAsync();
            try
            {
                if (Obsolete())
                    return;
                if (await PrivilegedHardware.TryReadSensorsSilentlyAsync() && ReadThresholds() == preferred)
                    continue;
                if (!Obsolete())
                    await WriteAsync(preferred, Elevation.Never);
            }
            catch (Exception exception)
            {
                AppLog.Error("Charge limit restore after resume failed", exception);
            }
            finally { _restoreLock.Release(); }
        }
    }

    private static ChargeRange? ReadThresholds()
    {
        if (HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var snapshot)
            && snapshot.IsFresh && snapshot.ChargeStart is int start && snapshot.ChargeEnd is int end
            && new ChargeRange(start, end) is { IsValid: true } range)
            return range;
        return null;
    }

    public void Dispose() => _disposed = true;
}
