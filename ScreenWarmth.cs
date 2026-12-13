using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>Temporary colour adjustment for a single display. Preserve the
/// initial calibration and never undo a later change made by a different app.</summary>
internal sealed class ScreenWarmth : IDisposable
{
    private ushort[]? _original;
    private ushort[]? _applied;
    private string? _device;
    internal int Strength { get; private set; }

    internal void Apply(int strength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(strength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(strength, 100);
        if (strength == 0)
        {
            Reset();
            return;
        }

        if (RefreshRateController.Query() is not { } mode)
            throw Unavailable();
        if (_device != mode.DeviceName)
            Reset();
        var dc = CreateDC("DISPLAY", mode.DeviceName, null, 0);
        if (dc == 0)
            throw Unavailable();
        try
        {
            var current = Read(dc) ?? throw Unavailable();
            if (_applied == null || !current.SequenceEqual(_applied))
                _original = current;
            _device = mode.DeviceName;
            var ramp = (ushort[])_original!.Clone();
            for (var i = 0; i < 256; i++)
            {
                ramp[i + 256] = (ushort)(ramp[i + 256] * (1 - 0.001 * strength));
                ramp[i + 512] = (ushort)(ramp[i + 512] * (1 - 0.003 * strength));
            }

            if (!SetDeviceGammaRamp(dc, ramp))
                throw Unavailable();
            var actual = Read(dc);
            if (actual == null || Math.Abs(actual[767] - ramp[767]) > 512)
            {
                SetDeviceGammaRamp(dc, current);
                throw Unavailable();
            }
            _applied = actual;
            Strength = strength;
        }
        finally { DeleteDC(dc); }
    }

    private static ushort[]? Read(nint dc)
    {
        var ramp = new ushort[768];
        return GetDeviceGammaRamp(dc, ramp) && ramp[767] > 0 ? ramp : null;
    }

    private void Reset()
    {
        if (_device != null && _original != null && _applied != null)
        {
            var dc = CreateDC("DISPLAY", _device, null, 0);
            if (dc != 0)
            {
                try
                {
                    if (Read(dc) is { } current && current.SequenceEqual(_applied)
                        && !SetDeviceGammaRamp(dc, _original))
                        throw Unavailable();
                }
                finally { DeleteDC(dc); }
            }
        }
        _original = _applied = null;
        _device = null;
        Strength = 0;
    }

    private static InvalidOperationException Unavailable() => new(L.T(
        "Экран не принял настройку. Используйте «Ночной свет» в Windows.",
        "The display did not accept this setting. Use Windows Night light instead.",
        "显示器未接受此设置，请使用 Windows 夜间模式。"));

    public void Dispose()
    {
        try { Reset(); }
        catch (Exception ex) { AppLog.Error("Could not restore display calibration", ex); }
    }

    [DllImport("gdi32.dll", EntryPoint = "CreateDCW", CharSet = CharSet.Unicode)]
    private static extern nint CreateDC(string driver, string device, string? output, nint init);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")]
    private static extern bool GetDeviceGammaRamp(nint dc, [Out] ushort[] ramp);
    [DllImport("gdi32.dll")]
    private static extern bool SetDeviceGammaRamp(nint dc, [In] ushort[] ramp);
}
