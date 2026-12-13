namespace HonorPCHelper;

/// <summary>Only the newest request may advance to the next device. A manual
/// selection belongs to the current power source and schedule interval.</summary>
internal sealed class ProfileService(
    BacklightScheduleService backlight, RefreshRateService display,
    Func<bool?> onAc, Action<Profile> applied) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _state = new();
    private int _revision;
    private volatile bool _disposed;
    private (bool? Ac, Profile? Profile) _lastAutomatic;
    private bool _manual;
    private Profile? _lastApplied;
    internal Profile? LastApplied { get { lock (_state) return _lastApplied; } }

    internal static string Name(Profile profile) => profile switch
    {
        Profile.Work => L.T("Работа", "Work", "办公"),
        Profile.Gaming => L.T("Игры", "Gaming", "游戏"),
        Profile.Battery => L.T("Батарея", "Battery", "节能"),
        _ => L.T("Ночь", "Night", "夜间")
    };

    internal async Task EvaluateAsync(ProfileRules rules, bool force = false, bool resume = false)
    {
        var ac = onAc();
        var next = rules.Select(ac, DateTime.Now.Hour);
        int revision;
        lock (_state)
        {
            if (_disposed || rules.Enabled && ac == null)
                return;
            if (!force && (!rules.Enabled || _lastAutomatic == (ac, next) && (!resume || _manual)))
                return;
            _lastAutomatic = (ac, next);
            _manual = false;
            if (next == null)
            {
                ClearOverride();
                return;
            }
            revision = Interlocked.Increment(ref _revision);
        }

        try { await ApplyCoreAsync(next.Value, Elevation.Never, revision); }
        catch (Exception ex)
        {
            AppLog.Error($"Automatic profile {next} skipped", ex);
        }
    }

    internal Task ApplyAsync(Profile profile, ProfileRules rules)
    {
        var ac = onAc();
        int revision;
        lock (_state)
        {
            _lastAutomatic = (ac, rules.Select(ac, DateTime.Now.Hour));
            _manual = true;
            revision = Interlocked.Increment(ref _revision);
        }
        return ApplyCoreAsync(profile, Elevation.Interactive, revision);
    }

    internal void CancelPending()
    {
        Interlocked.Increment(ref _revision);
        display.Cancel();
    }

    internal void ClearOverride()
    {
        lock (_state)
        {
            CancelPending();
            display.ProfileRate = 0;
            _lastApplied = null;
        }
    }

    private async Task ApplyCoreAsync(Profile profile, Elevation elevation, int revision)
    {
        bool Stale() => _disposed || revision != Volatile.Read(ref _revision);
        await _gate.WaitAsync();
        try
        {
            if (Stale())
                return;
            if (elevation == Elevation.Never)
            {
                var available = await Task.Run(PrivilegedHardware.AreTasksAvailable);
                lock (_state)
                {
                    if (Stale())
                        return;
                    if (!available)
                    {
                        // Another interactive control may register the task.
                        // Recheck on the next tick without requesting elevation.
                        _lastAutomatic = default;
                        return;
                    }
                }
            }
            var settings = ProfileSettings.For(profile);
            await PerformanceModeService.SetAsync(settings.Performance, elevation);
            if (Stale())
                return;
            await backlight.SetLevelAsync(settings.Light, elevation);
            lock (_state)
            {
                if (Stale())
                    return;
                display.ProfileRate = settings.Hertz;
            }
            await display.ApplyAsync("profile");
            lock (_state)
            {
                if (Stale())
                    return;
                _lastApplied = profile;
            }
            applied(profile);
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _disposed = true;
        ClearOverride();
    }
}
