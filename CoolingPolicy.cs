using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>Windows system cooling policy. Only expose a setting that the
/// active power plan actually publishes. No direct EC fan writes.</summary>
internal static partial class CoolingPolicy
{
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid Cooling = new("94d3a615-a899-4ac5-ae2b-e4d8f634367f");

    internal static bool? Read(bool pluggedIn)
    {
        if (PowerGetActiveScheme(0, out var scheme) != 0)
            return null;
        try
        {
            // POWER_ATTRIBUTE_HIDE is common on modern standby systems.
            if ((PowerReadSettingAttributes(Processor, Cooling) & 1) != 0)
                return null;
            return ReadValue(scheme, pluggedIn);
        }
        finally { LocalFree(scheme); }
    }

    private static bool? ReadValue(nint scheme, bool pluggedIn)
    {
        var error = pluggedIn
            ? PowerReadACValueIndex(0, scheme, Processor, Cooling, out var value)
            : PowerReadDCValueIndex(0, scheme, Processor, Cooling, out value);
        return error == 0 && value <= 1 ? value == 1 : null;
    }

    internal static void Set(bool pluggedIn, bool active)
    {
        var failed = new InvalidOperationException(L.T(
            "Эта схема питания не поддерживает изменение политики охлаждения.",
            "This power plan does not support changing the cooling policy.",
            "此电源计划不支持更改散热策略。"));
        if (PowerGetActiveScheme(0, out var scheme) != 0)
            throw failed;
        try
        {
            if ((PowerReadSettingAttributes(Processor, Cooling) & 1) != 0
                || ReadValue(scheme, pluggedIn) is not { } previous)
                throw failed;
            if (previous == active)
                return;

            uint Write(bool flag) => pluggedIn
                ? PowerWriteACValueIndex(0, scheme, Processor, Cooling, flag ? 1u : 0u)
                : PowerWriteDCValueIndex(0, scheme, Processor, Cooling, flag ? 1u : 0u);
            if (Write(active) != 0)
                throw failed;
            if (PowerSetActiveScheme(0, scheme) != 0 || ReadValue(scheme, pluggedIn) != active)
            {
                Write(previous);
                PowerSetActiveScheme(0, scheme);
                throw failed;
            }
        }
        finally { LocalFree(scheme); }
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint root, out nint scheme);
    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadSettingAttributes(in Guid group, in Guid setting);
    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadACValueIndex(nint root, nint scheme, in Guid group, in Guid setting, out uint value);
    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadDCValueIndex(nint root, nint scheme, in Guid group, in Guid setting, out uint value);
    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteACValueIndex(nint root, nint scheme, in Guid group, in Guid setting, uint value);
    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteDCValueIndex(nint root, nint scheme, in Guid group, in Guid setting, uint value);
    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(nint root, nint scheme);
    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
