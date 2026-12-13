namespace HonorPCHelper;

public sealed class TelemetryTests
{
    [Fact]
    public void HealthUsesActualCapacityAndNeverInventsMissingData()
    {
        Assert.Equal(20, new BatteryHealth(75000, 60000, 99).Wear);
        Assert.Equal(0, new BatteryHealth(74000, 75000, null).Wear);
        Assert.Null(new BatteryHealth(null, 60000, 3).Wear);
        Assert.Null(new BatteryHealth(0, 62000, null).Wear);
        Assert.Null(BatteryHealth.Capacity(uint.MaxValue));
        Assert.Null(BatteryHealth.Capacity(0));
        Assert.Null(default(Readings).Value(Metric.Cpu));
        Assert.Null(default(Readings).Value(Metric.Fan2));
    }

    [Fact]
    public void UnknownWmiPowerSentinelsDoNotBecomeLargeValues()
    {
        Assert.Equal(-7.5, BatteryHealth.PowerWatts(0, 7500));
        Assert.Equal(18, BatteryHealth.PowerWatts(18000, 0));
        Assert.Equal(0, BatteryHealth.PowerWatts(0, 0));
        Assert.Null(BatteryHealth.PowerWatts(uint.MaxValue, 0));
        Assert.Null(BatteryHealth.PowerWatts(0, int.MinValue));
        Assert.Null(BatteryHealth.PowerWatts(0, 0x80000000));
    }

    [Fact]
    public void HistoryIsBoundedEvenWithDuplicateSamplesAndClockChanges()
    {
        var start = DateTime.UtcNow;
        var history = new History();
        for (var i = 0; i <= 600; i += 5)
        {
            history.Add(start.AddSeconds(i), default);
            history.Add(start.AddSeconds(i), default);
        }
        Assert.Equal(61, history.Samples.Count());
        Assert.Equal(start.AddMinutes(5), history.Samples.First().Time);
        history.Add(start.AddMinutes(20), default);
        Assert.Single(history.Samples);
        history.Add(start, default);
        Assert.Equal(start, Assert.Single(history.Samples).Time);
    }

    [Fact]
    public void WattsKeepTheirDirectionAndZeroFanSpeedIsValid()
    {
        var sample = new Readings(42, false, -10.5, new(DateTime.UtcNow, 0, null, 58, 32,
            null, null, null, null, null, null), 60, false, false, true);
        Assert.Equal(-10.5, sample.Value(Metric.Power));
        Assert.Equal(0, sample.Value(Metric.Fan1));
        Assert.Null(sample.Value(Metric.Fan2));
        Assert.Equal(58, sample.Value(Metric.Cpu));
        Assert.Equal(32, sample.Value(Metric.Battery));
    }
}
