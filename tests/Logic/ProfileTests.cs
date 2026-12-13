namespace HonorPCHelper;

public sealed class ProfileTests : IDisposable
{
    private readonly BacklightScheduleService _light = new();
    private readonly RefreshRateService _display = new(0);
    private readonly ProfileService _profiles;
    private readonly List<Profile> _changes = [];
    private bool _ac = true;

    public ProfileTests()
    {
        HardwareSettings.PerformanceModeActive = HardwareSettings.HunterModeActive = false;
        _profiles = new(_light, _display, () => _ac, _changes.Add);
    }

    public void Dispose()
    {
        _profiles.Dispose();
        _light.Dispose();
        PrivilegedHardware.OnPower = null;
        PrivilegedHardware.Available = PerformanceModePolicy.Allowed = true;
        HardwareSettings.PerformanceModeActive = HardwareSettings.HunterModeActive = false;
        HardwareSettings.PowerUnlock = false;
        HonorWmiSession.Invoke = null;
    }

    [Fact]
    public async Task DelayedStartupAndResumeRespectManualChoiceUntilACChanges()
    {
        var rules = new ProfileRules { Enabled = true };
        await _profiles.ApplyAsync(Profile.Night, rules);
        await _profiles.EvaluateAsync(rules);
        await _profiles.EvaluateAsync(rules, resume: true);
        Assert.Equal([Profile.Night], _changes);
        Assert.Equal(60u, _display.ProfileRate);
        _ac = false;
        await _profiles.EvaluateAsync(rules);
        Assert.Equal(Profile.Battery, _profiles.LastApplied);
        Assert.Equal(KeyboardBacklightLevel.Off, PrivilegedHardware.Light);
        _ac = true;
        await _profiles.EvaluateAsync(rules);
        Assert.Equal(120u, _display.ProfileRate);
        Assert.Equal([Profile.Night, Profile.Battery, Profile.Work], _changes);
    }

    [Fact]
    public async Task AutomaticRulesCannotRequestElevation()
    {
        PrivilegedHardware.Available = false;
        var rules = new ProfileRules { Enabled = true };
        await _profiles.EvaluateAsync(rules);
        Assert.Null(_profiles.LastApplied);
        Assert.Empty(_changes);
        PrivilegedHardware.Available = true;
        await _profiles.EvaluateAsync(rules);
        Assert.Equal(Profile.Work, _profiles.LastApplied);
    }

    [Fact]
    public async Task UnplugDuringGamingRequestTriggersSmartModeAndCancelsOutdatedChanges()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<bool> commands = [];
        PrivilegedHardware.OnPower = async enable =>
        {
            commands.Add(enable);
            if (enable)
            {
                entered.SetResult();
                await release.Task;
            }
        };
        var rules = new ProfileRules { Enabled = true, PluggedIn = Profile.Gaming };
        var first = _profiles.EvaluateAsync(rules);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        _ac = PerformanceModePolicy.Allowed = false;
        var second = _profiles.EvaluateAsync(rules);
        release.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal([true, false], commands);
        Assert.Equal([Profile.Battery], _changes);
        Assert.False(HardwareSettings.PerformanceModeActive);
        Assert.Equal(KeyboardBacklightLevel.Off, PrivilegedHardware.Light);
    }

    [Fact]
    public async Task ProtectedModesBlockBothPerformanceAndBacklightChanges()
    {
        PrivilegedHardware.Light = KeyboardBacklightLevel.Low;
        PerformanceModePolicy.Allowed = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _profiles.ApplyAsync(Profile.Gaming, new()));
        HardwareSettings.HunterModeActive = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _profiles.ApplyAsync(Profile.Battery, new()));
        Assert.Empty(_changes);
        Assert.Equal(KeyboardBacklightLevel.Low, PrivilegedHardware.Light);
        Assert.Equal(0u, _display.ProfileRate);
    }

    [Fact]
    public void FirmwareRejectsWritingOverHunter()
    {
        var calls = 0;
        HonorWmiSession.Invoke = _ => { calls++; return [0, 3]; };
        Assert.Throws<InvalidOperationException>(() => new PowerUnlockController().SetEnabled(false));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void UnchangedModeAfterWriteIsNotReportedAsSuccess()
    {
        HonorWmiSession.Invoke = _ => [0, 0];
        Assert.Throws<InvalidOperationException>(() => new PowerUnlockController().SetEnabled(true));
    }
}
