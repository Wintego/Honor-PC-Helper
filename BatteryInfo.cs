using System.Management;
using System.Runtime.InteropServices;

namespace HonorPCHelper;

internal static partial class BatteryInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        internal byte AC, Flags, Percent, Saver;
        internal uint RemainingSeconds, FullSeconds;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

    internal static Readings Sample()
    {
        int? percent = null;
        bool? connected = null;
        if (GetSystemPowerStatus(out var status))
        {
            if (status.Percent <= 100 && (status.Flags & 128) == 0)
                percent = status.Percent;
            if (status.AC <= 1)
                connected = status.AC == 1;
        }
        var sensor = HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var value)
            && value.IsFresh ? value : (HardwareSensorSnapshot?)null;
        return new(percent, connected, DiagnosticsService.ReadBatteryPowerWatts(), sensor,
            RefreshRateController.Query()?.Hertz, HardwareSettings.PerformanceModeActive,
            HardwareSettings.HunterModeActive, PrivilegedHardware.AreTasksAvailable());
    }

    internal static BatteryHealth ReadHealth()
    {
        // Match the same battery instance across WMI classes. A second pack
        // may be present and providers don't necessarily enumerate in order.
        string? instance = null;
        uint? Read(string source, string field)
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\WMI");
                using var searcher = new ManagementObjectSearcher(scope,
                    new ObjectQuery($"SELECT InstanceName, {field} FROM {source}"));
                using var items = searcher.Get();
                foreach (ManagementBaseObject item in items)
                {
                    using (item)
                    {
                        if (item["InstanceName"] is not string id || string.IsNullOrEmpty(id)
                            || (instance != null && !instance.Equals(id, StringComparison.OrdinalIgnoreCase))
                            || item[field] is not { } raw)
                            continue;
                        instance ??= id;
                        var result = Convert.ToUInt32(raw);
                        return result == uint.MaxValue ? null : result;
                    }
                }
            }
            catch (Exception exception) { AppLog.Info($"Battery {source} unavailable: {exception.Message}"); }
            return null;
        }

        var design = BatteryHealth.Capacity(Read("BatteryStaticData", "DesignedCapacity"));
        var full = BatteryHealth.Capacity(Read("BatteryFullChargedCapacity", "FullChargedCapacity"));
        var cycles = Read("BatteryCycleCount", "CycleCount");
        if ((Read("BatteryStaticData", "Capabilities") & 0x40000000u) == 0x40000000u)
            return new(null, null, cycles); // BATTERY_CAPACITY_RELATIVE, unknown physical units
        return new(design, full, cycles);
    }
}
