namespace HonorPCHelper;

internal sealed record DeviceChoices(
    bool Performance, bool Hunter, KeyboardBacklightLevel? Light, ushort Timeout,
    int Warmth, bool? OnAc, bool Startup, string? ScreenshotTool);

internal interface ICenterHost
{
    SettingsBackup Settings { get; }
    DeviceChoices Choices { get; }
    Profile? LastProfile { get; }
    IReadOnlyList<uint> RefreshRates { get; }
    Task SaveRefreshAsync(bool enabled, uint battery, uint ac, bool skipFullScreen);
    Task<Readings> SampleAsync(bool requestAccess);
    Task<BatteryHealth> ReadHealthAsync();
    void Save(ControlPreferences preferences);
    Task ImportAsync(SettingsBackup settings);
    Task SetChargeAsync(ChargeRange range);
    (ChargeRange? Range, TopUp? Temporary) ChargeState { get; }
    Task ToggleTopUpAsync(TopUp? expected);
    Task ApplyProfileAsync(Profile profile);
    Task SetKeyboardAsync(KeyboardBacklightLevel level, ushort timeout);
    Task SetPerformanceAsync(bool target);
    void SetWarmth(int value);
    bool? ReadCooling(bool pluggedIn);
    void SetCooling(bool pluggedIn, bool active);
    void ChooseTool(string path);
    void NightLight();
    void Drivers();
    void SetStartup(bool enabled);
}
