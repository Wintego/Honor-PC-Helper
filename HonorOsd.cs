using System.Diagnostics;

namespace HonorPCHelper;

/// <summary>
/// Программа всплывающих окон из комплекта HONOR PC Manager. Она слушает те же
/// события прошивки и сама меняет частоту экрана по Fn+R: два переключения
/// на одно нажатие вернули бы экран к прежней частоте.
/// </summary>
internal static class HonorOsd
{
    private const string ProcessName = "OSD_Daemon";

    /// <summary>Запущена ли она в сеансе текущего пользователя.</summary>
    internal static bool IsRunning()
    {
        using var current = Process.GetCurrentProcess();
        var found = false;
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
                found |= process.SessionId == current.SessionId;
        }
        return found;
    }
}
