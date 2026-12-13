using System.Text.Json;

namespace HonorPCHelper;

internal static class PreferenceStore
{
    internal static ControlPreferences Load()
    {
        try
        {
            if (HardwareSettings.PreferencesJson is { } json
                && JsonSerializer.Deserialize<ControlPreferences>(json) is { IsValid: true } prefs)
                return prefs;
        }
        catch (JsonException ex) { AppLog.Error("Could not load control center preferences", ex); }
        return new();
    }

    internal static void Save(ControlPreferences prefs)
    {
        if (!prefs.IsValid)
            throw new InvalidDataException(L.T("Проверьте диапазоны и часы профилей.",
                "Check the ranges and profile hours.", "请检查范围和配置时间。"));
        HardwareSettings.PreferencesJson = JsonSerializer.Serialize(prefs);
    }

    internal static SettingsBackup Capture(ControlPreferences prefs) => new(1, prefs,
        HardwareSettings.BacklightScheduleEnabled, HardwareSettings.BacklightOnHour,
        HardwareSettings.BacklightOffHour, HardwareSettings.BacklightScheduleLevel,
        HardwareSettings.RefreshRateSwitch, HardwareSettings.BatteryRefreshRate,
        HardwareSettings.AcRefreshRate, HardwareSettings.SkipRefreshRateInFullScreen);

    internal static void Apply(SettingsBackup settings)
    {
        HardwareSettings.BacklightOnHour = settings.BacklightFrom;
        HardwareSettings.BacklightOffHour = settings.BacklightUntil;
        HardwareSettings.BacklightScheduleLevel = settings.ScheduledLevel;
        HardwareSettings.BacklightScheduleEnabled = settings.BacklightSchedule;
        HardwareSettings.BatteryRefreshRate = settings.OnBatteryHz;
        HardwareSettings.AcRefreshRate = settings.PluggedInHz;
        HardwareSettings.SkipRefreshRateInFullScreen = settings.SkipFullScreen;
        HardwareSettings.RefreshRateSwitch = settings.SwitchRefreshRate;
        Save(settings.Preferences);
    }
}
