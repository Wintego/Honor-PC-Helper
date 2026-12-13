namespace HonorPCHelper;

public sealed class PreferenceTests
{
    private readonly SettingsBackup _settings = new(1, new(), true, 18, 6,
        KeyboardBacklightLevel.Low, true, 60, 120, true);

    [Theory]
    [InlineData(22, true, "Night")]
    [InlineData(0, false, "Night")]
    [InlineData(6, true, "Night")]
    [InlineData(7, false, "Battery")]
    [InlineData(21, true, "Work")]
    public void ProfileHoursWrapAcrossMidnight(int hour, bool ac, string expected)
    {
        var rules = new ProfileRules { Enabled = true, UseNightHours = true };
        Assert.Equal(expected, rules.Select(ac, hour)?.ToString());
        Assert.Null(rules.Select(null, hour));
        Assert.Null(ProfileRules.Default.Select(ac, hour));
    }

    [Fact]
    public void ExportRoundTripsWithDefaults()
    {
        var json = _settings.Serialize();
        Assert.Equal(_settings, SettingsBackup.Parse(json));
        Assert.DoesNotContain("Command", json);
        Assert.DoesNotContain(".exe", json);
    }

    [Fact]
    public void RejectImpossibleSettings()
    {
        var invalid = _settings with { Preferences = new() { ChargeFrom = 90, ChargeTo = 85 } };
        Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse(invalid.Serialize()));
        Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse((_settings with { Version = 2 }).Serialize()));
        Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse((_settings with { OnBatteryHz = 1001 }).Serialize()));
        Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse(new string('a', 65537)));
    }

    [Fact]
    public void RejectUnrecognizedOrDuplicateFields()
    {
        var json = _settings.Serialize();
        Assert.Throws<System.Text.Json.JsonException>(() => SettingsBackup.Parse("{\"Command\":1," + json[1..]));
        Assert.Throws<System.Text.Json.JsonException>(() => SettingsBackup.Parse("{\"Version\":1," + json[1..]));
    }
}
