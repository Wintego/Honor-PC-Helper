// Substitute only the OS and device boundaries in these tests.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace HonorPCHelper;

internal static class HardwareSettings
{
    internal static ChargeRange? PreferredBatteryProtection { get; set; } = ChargeRange.For(BatteryProtectionMode.Home);
    internal static ChargeRange? BatteryProtection { get; set; } = ChargeRange.For(BatteryProtectionMode.Home);
    internal static string? TopUp { get; set; }
    internal static string? SensorSnapshot { get; set; }
    internal static KeyboardBacklightLevel? KeyboardBacklight { get; set; } = KeyboardBacklightLevel.Low;
    internal static bool PowerUnlock { get; set; }
    internal static bool HunterModeActive { get; set; }
    internal static bool PerformanceModeActive { get; set; }
    internal static bool RefreshRateSwitch => true;
    internal static bool BacklightScheduleEnabled => false;
    internal static int BacklightOnHour => 18;
    internal static int BacklightOffHour => 6;
    internal static KeyboardBacklightLevel BacklightScheduleLevel => KeyboardBacklightLevel.Low;
    internal static ushort KeyboardBacklightTimeout => 60;
}

internal static class PrivilegedHardware
{
    internal static ChargeRange Battery = ChargeRange.For(BatteryProtectionMode.Home);
    internal static bool CanWrite = true;
    internal static KeyboardBacklightLevel Light = KeyboardBacklightLevel.Low;
    internal static bool Available = true;
    internal static bool AreTasksAvailable() => Available;
    internal static Func<bool, Task>? OnPower;
    internal static async Task<bool> TryRunPowerUnlockTaskAsync(bool enabled, Elevation elevation)
    {
        if (OnPower != null) await OnPower(enabled);
        return CanWrite;
    }
    internal static Task<bool> TryRunBatteryTaskAsync(ChargeRange mode, Elevation elevation)
    {
        if (!CanWrite)
            return Task.FromResult(false);
        Battery = mode;
        return Task.FromResult(true);
    }
    internal static Task<bool> TryReadSensorsTaskAsync() => TryReadSensorsSilentlyAsync();
    internal static Func<Task>? OnRead;
    internal static async Task<bool> TryReadSensorsSilentlyAsync()
    {
        if (OnRead != null) await OnRead();
        var (start, end) = Battery;
        HardwareSettings.SensorSnapshot = new HardwareSensorSnapshot(DateTime.UtcNow, null, null, null, null, null, start, end, null, null, null).Serialize("read");
        return true;
    }
    internal static Task<bool> TryRunBacklightStateTaskSilentlyAsync(KeyboardBacklightLevel level, ushort seconds)
    {
        Light = level;
        return Task.FromResult(true);
    }
    internal static Task<bool> TryRunBacklightTaskAsync(KeyboardBacklightLevel level, Elevation elevation)
        => TryRunBacklightStateTaskSilentlyAsync(level, 60);
}

internal static class PerformanceModePolicy
{
    internal static bool Allowed = true;
    internal static bool CanEnable(out string reason) { reason = "AC required"; return Allowed; }
}

internal static class RefreshRatePolicy
{
    internal static uint Desired = 60;
    internal static uint? Target(uint profileRate = 0) => profileRate != 0 ? profileRate : Desired;
}

internal static class RefreshRateController
{
    internal static uint Hz = 120;
    internal static (uint Width, uint Height, uint Hertz)? Query() => (3120, 2080, Hz);
    internal static IReadOnlyList<uint> AvailableRates(object mode) => [60u, 120u];
    internal static uint Nearest(IReadOnlyList<uint> rates, uint target) => rates.Contains(target) ? target : throw new Exception();
    internal static bool TrySet(object mode, uint target) { Hz = target; return true; }
}

internal enum KeyboardBacklightLevel { Off, Low, High }

internal enum Elevation { Never, UnlessDeclined, Interactive }

internal sealed class HonorWmiCommandException : Exception {}

internal sealed class HonorWmiSession : IDisposable
{
    internal static Func<ulong, byte[]>? Invoke;
    internal byte[] Call(ulong command) => Invoke?.Invoke(command) ?? throw new NotSupportedException();
    public void Dispose() {}
}

internal static class AppLog
{
    internal static void Info(string text) => Console.WriteLine(text);
    internal static void Error(string text, Exception? ex = null) => Console.WriteLine(text + ex?.Message);
}

internal sealed class ApplicationUpdateService
{
    public Task<ApplicationUpdateCheck?> CheckAsync(CancellationToken token)
        => throw new NotSupportedException();
}
