using System.Text.Json;
using System.Text.Json.Serialization;

namespace HonorPCHelper;

internal enum Profile { Work, Gaming, Battery, Night }
internal enum KeyAction { None, Microphone, Camera, Screenshot, ControlCenter, Performance, SnippingApp, NightLight }

internal sealed record KeyBindings(
    KeyAction F7 = KeyAction.Microphone,
    KeyAction F8 = KeyAction.Camera,
    KeyAction F10 = KeyAction.None,
    KeyAction F11 = KeyAction.None,
    KeyAction F12 = KeyAction.Screenshot);

internal sealed record ProfileRules
{
    internal static readonly ProfileRules Default = new();
    public bool Enabled { get; init; }
    public Profile PluggedIn { get; init; } = Profile.Work;
    public Profile Unplugged { get; init; } = Profile.Battery;
    public bool UseNightHours { get; init; }
    public int NightFrom { get; init; } = 22;
    public int NightUntil { get; init; } = 7;

    internal Profile? Select(bool? pluggedIn, int hour)
    {
        if (!Enabled || pluggedIn is null)
            return null;
        if (UseNightHours && (NightFrom < NightUntil
                ? hour >= NightFrom && hour < NightUntil
                : hour >= NightFrom || hour < NightUntil))
            return Profile.Night;
        return pluggedIn.Value ? PluggedIn : Unplugged;
    }
}

internal sealed record ControlPreferences
{
    public ProfileRules Profiles { get; init; } = ProfileRules.Default;
    public KeyBindings Keys { get; init; } = new();
    public bool NotifyModes { get; init; } = true;
    public int ChargeFrom { get; init; } = 60;
    public int ChargeTo { get; init; } = 80;

    internal bool IsValid => Profiles is { NightFrom: >= 0 and <= 23, NightUntil: >= 0 and <= 23 }
        && Profiles.NightFrom != Profiles.NightUntil && Profiles.Unplugged != Profile.Gaming
        && Enum.IsDefined(Profiles.PluggedIn) && Enum.IsDefined(Profiles.Unplugged)
        && Keys is not null && Enum.IsDefined(Keys.F7) && Enum.IsDefined(Keys.F8)
        && Enum.IsDefined(Keys.F10) && Enum.IsDefined(Keys.F11) && Enum.IsDefined(Keys.F12)
        && new ChargeRange(ChargeFrom, ChargeTo).IsValid;
}

// A whitelist, not a registry dump. No identity, executable paths, elevated
// commands, cached sensors, temporary overrides or persistent camera state.
internal sealed record SettingsBackup(
    int Version, ControlPreferences Preferences, bool BacklightSchedule, int BacklightFrom,
    int BacklightUntil, KeyboardBacklightLevel ScheduledLevel, bool SwitchRefreshRate,
    uint OnBatteryHz, uint PluggedInHz, bool SkipFullScreen)
{
    internal const int MaxBytes = 65536;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        MaxDepth = 8
    };

    internal string Serialize() => JsonSerializer.Serialize(this, Options);

    internal static SettingsBackup Parse(string json)
    {
        var backup = json.Length <= MaxBytes ? JsonSerializer.Deserialize<SettingsBackup>(json, Options) : null;
        if (backup is not { Version: 1, Preferences.IsValid: true,
            BacklightFrom: >= 0 and <= 23, BacklightUntil: >= 0 and <= 23,
            ScheduledLevel: KeyboardBacklightLevel.Low or KeyboardBacklightLevel.High,
            OnBatteryHz: <= 1000, PluggedInHz: <= 1000 })
            throw new InvalidDataException(L.T("Некорректный файл настроек.",
                "Invalid settings file.", "设置文件无效。"));
        return backup;
    }
}

internal readonly record struct ProfileSettings(bool Performance, KeyboardBacklightLevel Light, uint Hertz)
{
    internal static ProfileSettings For(Profile profile) => profile switch
    {
        Profile.Work => new(false, KeyboardBacklightLevel.Low, 120),
        Profile.Gaming => new(true, KeyboardBacklightLevel.High, 120),
        Profile.Battery => new(false, KeyboardBacklightLevel.Off, 60),
        Profile.Night => new(false, KeyboardBacklightLevel.Low, 60),
        _ => throw new ArgumentOutOfRangeException(nameof(profile))
    };
}
