using System.Globalization;

namespace HonorPCHelper;

internal enum BatteryProtectionMode { Disabled, Home, Office, Travel }

internal readonly record struct ChargeRange(int Start, int End)
{
    // Keep the four original names readable by older installations. Custom
    // ranges are constrained at the UI, import and privileged firmware boundary.
    internal bool IsValid => Start is >= 0 and <= 95 && End is >= 40 and <= 100 && End - Start >= 5;
    internal static ChargeRange Full => new(0, 100);

    internal static ChargeRange For(BatteryProtectionMode mode) => mode switch
    {
        BatteryProtectionMode.Home => new(40, 70),
        BatteryProtectionMode.Office => new(70, 90),
        BatteryProtectionMode.Travel => new(95, 100),
        BatteryProtectionMode.Disabled => Full,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    internal BatteryProtectionMode? Preset => (Start, End) switch
    {
        (40, 70) => BatteryProtectionMode.Home,
        (70, 90) => BatteryProtectionMode.Office,
        (95, 100) => BatteryProtectionMode.Travel,
        (0, 100) => BatteryProtectionMode.Disabled,
        _ => null
    };

    internal static ChargeRange? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        if (char.IsLetter(text[0]) && Enum.TryParse<BatteryProtectionMode>(text, true, out var mode)
            && Enum.IsDefined(mode) && mode.ToString().Equals(text, StringComparison.OrdinalIgnoreCase))
            return For(mode);

        var parts = text.Split('-');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var end))
            return null;
        var range = new ChargeRange(start, end);
        return range.IsValid ? range : null;
    }

    internal string Encode() => Preset?.ToString() ?? FormattableString.Invariant($"{Start}-{End}");
    public override string ToString() => $"{Start}–{End}%";
}

internal static class BatteryProtectionController
{
    private const ulong SetThresholdsCommand = 0x00001003;
    internal const ulong GetThresholdsCommand = 0x00001103;

    internal static bool TryApply(string? value)
    {
        if (ChargeRange.Parse(value) is not { } range)
            return false;
        using var session = new HonorWmiSession();
        var previous = Read(session);
        if (range.Preset is null && previous is null)
            throw Unsupported();
        if (previous == range)
            return true;

        try
        {
            Write(session, range);
            if (previous is not null && !WaitFor(session, range))
                throw Unsupported();
        }
        catch
        {
            // Some firmware accepts the command but clamps the range. Never
            // store the requested value as confirmed in that case.
            if (previous is { } original)
            {
                try
                {
                    Write(session, original);
                    if (!WaitFor(session, original))
                        AppLog.Error("Charge limit rollback could not be confirmed");
                }
                catch (Exception ex) { AppLog.Error("Charge limit rollback failed", ex); }
            }
            throw;
        }
        return true;
    }

    private static InvalidOperationException Unsupported() => new(L.T(
        "Контроллер не подтвердил пороги. Проверьте лимит заряда и выберите стандартный режим.",
        "The controller did not confirm the limits. Check the charge range and use a preset.",
        "控制器未确认充电阈值。请检查充电范围并选择预设模式。"));

    private static ChargeRange? Read(HonorWmiSession session)
    {
        try
        {
            var output = session.Call(GetThresholdsCommand);
            if (output.Length >= 3 && new ChargeRange(output[1], output[2]) is { IsValid: true } range)
                return range;
        }
        catch (HonorWmiCommandException) { /* Some models only support writes. */ }
        return null;
    }

    private static bool WaitFor(HonorWmiSession session, ChargeRange range)
    {
        for (var i = 0; i < 4; i++)
        {
            if (i > 0)
                Thread.Sleep(200);
            if (Read(session) == range)
                return true;
        }
        return false;
    }

    private static void Write(HonorWmiSession session, ChargeRange range)
    {
        if (!range.IsValid)
            throw new ArgumentOutOfRangeException(nameof(range));
        if (range == ChargeRange.Full)
        {
            session.Call(SetThresholdsCommand);
            Thread.Sleep(1000);
        }
        session.Call(SetThresholdsCommand | ((ulong)range.Start << 16) | ((ulong)range.End << 24));
    }
}
