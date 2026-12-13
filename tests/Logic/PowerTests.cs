namespace HonorPCHelper;

public sealed class PowerTests
{
    [Fact]
    public async Task ManualChargeChoiceSurvivesWake()
    {
        using var service = new BatteryProtectionService(() => true, 5);
        HardwareSettings.PreferredBatteryProtection = ChargeRange.For(BatteryProtectionMode.Home);
        PrivilegedHardware.Battery = ChargeRange.For(BatteryProtectionMode.Disabled);
        await service.RestoreAfterResumeAsync();
        Assert.Equal(ChargeRange.For(BatteryProtectionMode.Home), PrivilegedHardware.Battery);

        var restore = service.RestoreAfterResumeAsync();
        await service.SetAsync(ChargeRange.For(BatteryProtectionMode.Travel));
        await restore;
        Assert.Equal(ChargeRange.For(BatteryProtectionMode.Travel), PrivilegedHardware.Battery);
    }

    [Fact]
    public async Task SettingChangedWhileReadingIsNotOverwritten()
    {
        using var service = new BatteryProtectionService(() => true, 1);
        HardwareSettings.PreferredBatteryProtection = ChargeRange.For(BatteryProtectionMode.Home);
        PrivilegedHardware.Battery = ChargeRange.For(BatteryProtectionMode.Travel);
        PrivilegedHardware.OnRead = () =>
        {
            HardwareSettings.PreferredBatteryProtection = ChargeRange.For(BatteryProtectionMode.Travel);
            return Task.CompletedTask;
        };
        try
        {
            await service.RestoreAfterResumeAsync();
            Assert.Equal(ChargeRange.For(BatteryProtectionMode.Travel), PrivilegedHardware.Battery);
        }
        finally { PrivilegedHardware.OnRead = null; }
    }

    [Fact]
    public async Task ManualBacklightWinsEvenWithoutSchedule()
    {
        using var service = new BacklightScheduleService(5);
        HardwareSettings.KeyboardBacklight = KeyboardBacklightLevel.Low;
        var restore = service.RestoreAfterResumeAsync();
        HardwareSettings.KeyboardBacklight = PrivilegedHardware.Light = KeyboardBacklightLevel.High;
        service.SetManualOverride();
        await restore;
        Assert.Equal(KeyboardBacklightLevel.High, PrivilegedHardware.Light);
        Assert.Equal(KeyboardBacklightLevel.High, HardwareSettings.KeyboardBacklight);
    }

    [Fact]
    public async Task LastPowerEventWinsAfterQuickReconnection()
    {
        var refresh = new RefreshRateService(50);
        RefreshRateController.Hz = 120;
        RefreshRatePolicy.Desired = 60;
        await refresh.ApplyAsync("battery");
        Assert.Equal(60u, RefreshRateController.Hz);
        RefreshRatePolicy.Desired = 120;
        await refresh.ApplyAsync("ac");
        Assert.Equal(120u, RefreshRateController.Hz);
    }

    [Fact]
    public async Task PollingContinuesAfterIndependentTimeoutButStopsOnExit()
    {
        using var exit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var attempts = 0;
        await ApplicationUpdateWatcher.WatchAsync(token =>
        {
            if (++attempts == 1)
                return Task.FromCanceled<ApplicationUpdateCheck?>(new CancellationToken(true));
            exit.Cancel();
            return Task.FromCanceled<ApplicationUpdateCheck?>(token);
        }, TimeSpan.Zero, TimeSpan.FromMilliseconds(1), exit.Token);
        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData("read|-1|0|0|0|0|0|0|100")]
    [InlineData("read|9223372036854775807|0|0|0|0|0|0|100")]
    [InlineData("bad")]
    public void InvalidSnapshotsAreIgnored(string data)
        => Assert.False(HardwareSensorSnapshot.TryParse(data, out _));
}
