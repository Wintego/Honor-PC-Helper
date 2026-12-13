namespace HonorPCHelper;

internal readonly record struct BatteryHealth(uint? DesignMWh, uint? FullMWh, uint? Cycles)
{
    internal double? Wear => DesignMWh is > 0 && FullMWh is > 0
        ? Math.Clamp(100d - 100d * FullMWh.Value / DesignMWh.Value, 0, 100)
        : null;
    internal static double? PowerWatts(long charging, long discharging)
        => charging is >= 0 and < int.MaxValue && discharging is >= 0 and < int.MaxValue
            ? (charging - discharging) / 1000.0 : null;

    internal static uint? Capacity(uint? value)
        => value is > 0 and < uint.MaxValue ? value : null;
}

internal readonly record struct Readings(
    int? Percent, bool? PluggedIn, double? Watts, HardwareSensorSnapshot? Sensors,
    uint? Hertz, bool Performance, bool Hunter, bool TaskInstalled)
{
    internal double? Value(Metric metric) => metric switch
    {
        Metric.Cpu => Sensors?.CpuTemperature,
        Metric.Battery => Sensors?.BatteryTemperature,
        Metric.Power => Watts,
        Metric.Fan1 => Sensors?.Fan1Rpm,
        Metric.Fan2 => Sensors?.Fan2Rpm,
        _ => null
    };
}

internal enum Metric { Cpu, Battery, Power, Fan1, Fan2 }

/// <summary>History belongs to the visible window only. A gap in readings
/// must not look like a real zero or a continuous sample during standby.</summary>
internal sealed class History
{
    private readonly Queue<(DateTime Time, Readings Data)> _samples = new();
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    internal const int IntervalSeconds = 5;
    internal Readings Latest { get; private set; }
    internal DateTime LastUpdate { get; private set; }
    internal IEnumerable<(DateTime Time, Readings Data)> Samples => _samples;

    internal void Add(DateTime time, Readings data)
    {
        if (time < LastUpdate)
            _samples.Clear();
        while (_samples.TryPeek(out var first) && time - first.Time > Window)
            _samples.Dequeue();
        if (_samples.Count == 0 || time - LastUpdate >= TimeSpan.FromSeconds(IntervalSeconds - 1))
        {
            _samples.Enqueue((time, data));
            LastUpdate = time;
        }
        Latest = data;
    }
}
