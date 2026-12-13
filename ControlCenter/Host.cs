namespace HonorPCHelper;

internal sealed partial class HelperApplicationContext
{
    private readonly ScreenWarmth _warmth = new();
    private ControlCenterForm? _center;

    internal void RequestPanel()
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;
        try { _uiDispatcher.BeginInvoke(() => ShowControlCenter()); }
        catch (InvalidOperationException) { }
    }

    private void ShowControlCenter(CenterPage? page = null)
    {
        if (_disposed)
            return;
        if (_center == null || _center.IsDisposed)
        {
            _center = new(this, page ?? CenterPage.Overview);
            _center.FormClosed += (_, _) => _center = null;
            _center.Show();
        }
        else
        {
            if (page is { } destination)
                _center.Navigate(destination);
            if (_center.WindowState == FormWindowState.Minimized)
                _center.WindowState = FormWindowState.Normal;
            _center.Activate();
        }
    }

    SettingsBackup ICenterHost.Settings => PreferenceStore.Capture(_preferences);

    IReadOnlyList<uint> ICenterHost.RefreshRates => RefreshRateController.Query() is { } current
        ? RefreshRateController.AvailableRates(current) : [];

    Task ICenterHost.SaveRefreshAsync(bool enabled, uint battery, uint ac, bool skipFullScreen)
    {
        HardwareSettings.BatteryRefreshRate = battery;
        HardwareSettings.AcRefreshRate = ac;
        HardwareSettings.SkipRefreshRateInFullScreen = skipFullScreen;
        HardwareSettings.RefreshRateSwitch = enabled;
        _profiles.ClearOverride();
        return _refreshRate.ApplyAsync("devices");
    }

    Profile? ICenterHost.LastProfile => _profiles.LastApplied;
    DeviceChoices ICenterHost.Choices
    {
        get
        {
            var power = OnAcPower();
            return new(HardwareSettings.PerformanceModeActive, HardwareSettings.HunterModeActive,
                HardwareSettings.KeyboardBacklight, HardwareSettings.KeyboardBacklightTimeout,
                _warmth.Strength, power,
                StartupManager.IsEnabled, HardwareSettings.SnippingApp);
        }
    }

    async Task<Readings> ICenterHost.SampleAsync(bool requestAccess)
    {
        if (requestAccess)
        {
            if (!await PrivilegedHardware.TryReadSensorsTaskAsync())
                throw new InvalidOperationException(L.T("Не удалось прочитать датчики HONOR.",
                    "Could not read HONOR sensors.", "无法读取荣耀传感器。"));
            Interlocked.Exchange(ref _lastSensorRefresh, Environment.TickCount64);
            if (!_disposed)
            {
                if (HardwareSettings.DiscreteGpuSupported == null)
                    _ = _discreteGpu.StartAsync(startup: false);
                _ = _profiles.EvaluateAsync(_preferences.Profiles, force: _preferences.Profiles.Enabled);
                UpdateTrayIcon();
            }
        }
        else
            await RefreshSensorsAsync();
        return await Task.Run(BatteryInfo.Sample);
    }

    Task<BatteryHealth> ICenterHost.ReadHealthAsync() => Task.Run(BatteryInfo.ReadHealth);
    void ICenterHost.Save(ControlPreferences preferences) => SavePreferences(preferences);
    Task ICenterHost.ImportAsync(SettingsBackup settings) => ImportSettingsAsync(settings);
    Task ICenterHost.SetChargeAsync(ChargeRange range) => _batteryProtection.SetAsync(range);
    (ChargeRange? Range, TopUp? Temporary) ICenterHost.ChargeState
        => (HardwareSettings.BatteryProtection, _batteryProtection.Pending);
    Task ICenterHost.ToggleTopUpAsync(TopUp? expected) => _batteryProtection.ToggleTopUpAsync(expected);
    Task ICenterHost.ApplyProfileAsync(Profile profile) => _profiles.ApplyAsync(profile, _preferences.Profiles);
    async Task ICenterHost.SetPerformanceAsync(bool target)
    {
        await PerformanceModeService.SetAsync(target, Elevation.Interactive);
        OnPerformanceSwitched();
    }
    void ICenterHost.SetWarmth(int value) => _warmth.Apply(value);
    bool? ICenterHost.ReadCooling(bool pluggedIn) => CoolingPolicy.Read(pluggedIn);
    void ICenterHost.SetCooling(bool pluggedIn, bool active)
    {
        if (OnAcPower() != pluggedIn)
            throw new InvalidOperationException(L.T("Источник питания изменился. Откройте раздел заново.",
                "The power source changed. Reopen this page.", "电源已改变，请重新打开此页面。"));
        CoolingPolicy.Set(pluggedIn, active);
    }

    void ICenterHost.ChooseTool(string path) => HardwareSettings.SnippingApp = path;
    void ICenterHost.NightLight() => InvokeKeyAction(KeyAction.NightLight);
    void ICenterHost.Drivers() => ShowDriverManager();
    void ICenterHost.SetStartup(bool enabled) => StartupManager.SetEnabled(enabled);

    async Task ICenterHost.SetKeyboardAsync(KeyboardBacklightLevel level, ushort seconds)
    {
        await _backlightSchedule.SetLevelAsync(level, Elevation.Interactive);
        if (HardwareSettings.KeyboardBacklightTimeout != seconds)
        {
            if (!await PrivilegedHardware.TryRunBacklightTimeoutTaskAsync(seconds))
                throw new InvalidOperationException(L.T("Не удалось применить таймаут.",
                    "Could not apply the backlight timeout.", "无法设置背光超时。"));
            HardwareSettings.KeyboardBacklightTimeout = seconds;
        }
    }
}
