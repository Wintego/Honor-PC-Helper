namespace HonorPCHelper;

public sealed class ChargeTests : IDisposable
{
    public void Dispose()
    {
        HardwareSettings.TopUp = null;
        PrivilegedHardware.CanWrite = true;
        HonorWmiSession.Invoke = null;
    }

    [Theory]
    [InlineData("60-80", 60, 80)]
    [InlineData("home", 40, 70)]
    [InlineData("0-100", 0, 100)]
    [InlineData("Travel", 95, 100)]
    public void PresetsAndCustomValuesRoundTrip(string encoded, int start, int end)
    {
        var range = new ChargeRange(start, end);
        Assert.Equal(range, ChargeRange.Parse(encoded));
        Assert.Equal(range, ChargeRange.Parse(range.Encode()));
    }

    [Theory]
    [InlineData("100-100")]
    [InlineData("0-101")]
    [InlineData("75-50")]
    [InlineData("78-80")]
    [InlineData("10-15")]
    [InlineData("2")]
    [InlineData("Home,Office")]
    [InlineData("-1-60")]
    public void InvalidCommandsNeverReachTheFirmware(string text)
        => Assert.False(BatteryProtectionController.TryApply(text));

    [Fact]
    public async Task TemporaryChargeSurvivesRestartAndRestoresAfterUnplug()
    {
        PrivilegedHardware.Battery = new ChargeRange(60, 80);
        using (var first = new BatteryProtectionService(() => true))
            await first.ToggleTopUpAsync();
        Assert.Equal(ChargeRange.Full, PrivilegedHardware.Battery);
        using var next = new BatteryProtectionService(() => false);
        await next.RestoreTopUpIfDueAsync();
        Assert.Equal(new ChargeRange(60, 80), PrivilegedHardware.Battery);
        Assert.Null(HardwareSettings.TopUp);
    }

    [Fact]
    public async Task RecoveryKeepsRetryingEvenIfPowerReturns()
    {
        var pluggedIn = true;
        using var service = new BatteryProtectionService(() => pluggedIn);
        var previous = PrivilegedHardware.Battery = new ChargeRange(40, 70);
        await service.ToggleTopUpAsync();
        pluggedIn = false;
        PrivilegedHardware.CanWrite = false;
        await service.RestoreTopUpIfDueAsync();
        Assert.NotNull(HardwareSettings.TopUp);
        pluggedIn = PrivilegedHardware.CanWrite = true;
        await service.RestoreTopUpIfDueAsync();
        Assert.Equal(previous, PrivilegedHardware.Battery);
        Assert.Null(HardwareSettings.TopUp);
    }

    [Fact]
    public async Task NewManualSelectionCancelsTemporaryCharge()
    {
        using var service = new BatteryProtectionService(() => true);
        PrivilegedHardware.Battery = new ChargeRange(40, 70);
        await service.ToggleTopUpAsync();
        await service.SetAsync(new(60, 80));
        Assert.Equal(new ChargeRange(60, 80), PrivilegedHardware.Battery);
        Assert.Null(service.Pending);
    }

    [Fact]
    public async Task StaleRestoreButtonCannotStartANewFullCharge()
    {
        var pluggedIn = true;
        using var service = new BatteryProtectionService(() => pluggedIn);
        PrivilegedHardware.Battery = new ChargeRange(60, 80);
        await service.ToggleTopUpAsync();
        var button = service.Pending;
        Assert.NotNull(button);
        pluggedIn = false;
        await service.RestoreTopUpIfDueAsync();
        pluggedIn = true;
        await service.ToggleTopUpAsync(button);
        Assert.Null(service.Pending);
        Assert.Equal(new ChargeRange(60, 80), PrivilegedHardware.Battery);
    }

    [Fact]
    public async Task ManualRestoreReturnsToSavedLimits()
    {
        using var service = new BatteryProtectionService(() => true);
        PrivilegedHardware.Battery = new ChargeRange(60, 80);
        await service.ToggleTopUpAsync();
        await service.ToggleTopUpAsync(service.Pending);
        Assert.Null(service.Pending);
        Assert.Equal(new ChargeRange(60, 80), PrivilegedHardware.Battery);
    }

    [Fact]
    public async Task ExpiredOverrideRestoresEvenIfPowerStayedConnected()
    {
        using var service = new BatteryProtectionService(() => true);
        HardwareSettings.TopUp = new TopUp(new(50, 75), 1).Encode();
        PrivilegedHardware.Battery = ChargeRange.Full;
        await service.RestoreTopUpIfDueAsync();
        Assert.Equal(new ChargeRange(50, 75), PrivilegedHardware.Battery);
    }

    [Fact]
    public void UnsupportedCustomLimitDoesNotSendWrites()
    {
        var reads = 0;
        HonorWmiSession.Invoke = command =>
        {
            Assert.Equal(BatteryProtectionController.GetThresholdsCommand, command);
            reads++;
            return [0];
        };
        Assert.Throws<InvalidOperationException>(() => BatteryProtectionController.TryApply("60-80"));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void FirmwareClampingCustomRangeRestoresPreviousValue()
    {
        var writes = new List<ChargeRange>();
        HonorWmiSession.Invoke = command =>
        {
            if (command == BatteryProtectionController.GetThresholdsCommand)
                return writes.Count == 1 ? [0, 45, 75] : [0, 40, 70];
            writes.Add(new((byte)(command >> 16), (byte)(command >> 24)));
            return [0];
        };
        Assert.Throws<InvalidOperationException>(() => BatteryProtectionController.TryApply("60-80"));
        Assert.Equal([new ChargeRange(60, 80), new ChargeRange(40, 70)], writes);
    }
}
