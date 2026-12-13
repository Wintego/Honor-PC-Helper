using System.Diagnostics;

namespace HonorPCHelper;

internal sealed partial class HelperApplicationContext
{
    private void DispatchKey(int key)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;
        try { _uiDispatcher.BeginInvoke(() => { if (!_disposed) _keys.Press(key); }); }
        catch (InvalidOperationException) { }
    }

    private void InvokeKeyAction(KeyAction action)
    {
        try
        {
            switch (action)
            {
                case KeyAction.None: return;
                case KeyAction.Camera: HandleCameraKey(); break;
                case KeyAction.Microphone: HandleMicMuteKey(); break;
                case KeyAction.Screenshot: HandleScreenshotKey(); break;
                case KeyAction.ControlCenter: ShowControlCenter(); break;
                case KeyAction.Performance: _ = PowerUnlockMenu.ApplyModeAsync(OnPerformanceSwitched); break;
                case KeyAction.NightLight:
                    Process.Start(new ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true })?.Dispose();
                    break;
                case KeyAction.SnippingApp:
                    var path = HardwareSettings.SnippingApp;
                    if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path)
                        || !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)
                        || !File.Exists(path))
                        throw new FileNotFoundException(L.T("Выберите программу для снимков экрана в настройках.",
                            "Choose a screenshot application in Settings.", "请在设置中选择截图程序。"));
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = false })?.Dispose();
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Function key action failed", ex);
            ShowNotification("Honor PC Helper", ex.Message);
        }
    }

    private void OnProfileApplied(Profile profile)
    {
        if (_disposed)
            return;
        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                UpdateTrayIcon();
                _lastNotifiedPerformance = HardwareSettings.PerformanceModeActive;
                if (_preferences.NotifyModes)
                    ShowNotification(L.T("Выбран профиль", "Profile selected", "已选择配置"), ProfileService.Name(profile));
            });
        }
        catch (InvalidOperationException) { }
    }

    private bool? _lastNotifiedPerformance = HardwareSettings.PerformanceModeActive;

    private void OnPerformanceSwitched()
    {
        UpdateTrayIcon();
        var performance = HardwareSettings.PerformanceModeActive;
        if (_lastNotifiedPerformance == performance)
            return;
        _lastNotifiedPerformance = performance;
        if (_preferences.NotifyModes)
            ShowNotification("Honor PC Helper", HardwareSettings.HunterModeActive ? "HUNTER"
                : performance ? L.T("Производительный режим", "Performance mode", "高性能模式")
                    : L.T("Умный режим", "Smart mode", "智能模式"));
    }

    private void SavePreferences(ControlPreferences next)
    {
        if (!next.IsValid)
            throw new InvalidDataException(L.T("Проверьте часы и диапазон заряда.",
                "Check the schedule hours and charge range.", "请检查时间和充电范围。"));
        _keys.Configure(next.Keys);
        try { PreferenceStore.Save(next); }
        catch
        {
            _keys.Configure(_preferences.Keys);
            throw;
        }
        var changed = _preferences.Profiles != next.Profiles;
        _preferences = next;
        if (changed)
            _ = _profiles.EvaluateAsync(next.Profiles, force: true);
    }

    private async Task ImportSettingsAsync(SettingsBackup backup)
    {
        var before = PreferenceStore.Capture(_preferences);
        _keys.Configure(backup.Preferences.Keys);
        try { PreferenceStore.Apply(backup); }
        catch
        {
            _keys.Configure(before.Preferences.Keys);
            PreferenceStore.Apply(before);
            throw;
        }
        _preferences = backup.Preferences;
        _profiles.ClearOverride();
        await _backlightSchedule.ApplyIfNeededAsync(force: true);
        await _profiles.EvaluateAsync(_preferences.Profiles, force: true);
        if (_refreshRate.ProfileRate == 0)
            await _refreshRate.ApplyAsync("import");
    }
}
