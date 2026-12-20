using System.Runtime.InteropServices;
using System.Text;

namespace HonorPCHelper;

/// <summary>
/// Действия жестов тачпада, которые в PC Manager выполняет его плагин:
/// прошивка только сообщает о жесте.
///
/// Окно сворачивается и закрывается системной командой, как кнопками
/// заголовка: приложение может спросить о несохранённом. Рабочий стол,
/// панель задач и окна без соответствующей кнопки не трогаются.
/// </summary>
internal static class TouchpadWindowActions
{
    private const uint WmSysCommand = 0x0112;
    private const int ScMinimize = 0xF020;
    private const int ScClose = 0xF060;
    private const int GwlStyle = -16;
    private const uint WsMinimizeBox = 0x00020000;
    private const uint WsSysMenu = 0x00080000;
    private const uint GaRoot = 2;
    private const byte VkLeftWindows = 0x5B;
    private const byte VkA = 0x41;
    private const uint KeyEventKeyUp = 0x0002;

    private static readonly string[] ShellWindowClasses =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    internal static void MinimizeForeground()
    {
        if (ForegroundAppWindow(WsMinimizeBox) is { } window && !IsIconic(window))
            Post(window, ScMinimize);
    }

    internal static void CloseForeground()
    {
        if (ForegroundAppWindow(WsSysMenu) is { } window)
            Post(window, ScClose);
    }

    // Окно, запущенное от администратора, сообщений от обычного процесса
    // не принимает (UIPI): жест тогда ничего не делает.
    private static void Post(IntPtr window, int command)
    {
        if (!PostMessage(window, WmSysCommand, command, 0))
            AppLog.Info($"Touchpad corner: window refused command 0x{command:X} (error {Marshal.GetLastWin32Error()})");
    }

    /// <summary>
    /// Быстрые настройки Windows - ближайший аналог «Центра управления» HONOR.
    /// Своей команды у оболочки нет, поэтому нажимается Win+A.
    /// </summary>
    internal static void OpenQuickSettings()
    {
        keybd_event(VkLeftWindows, 0, 0, 0);
        keybd_event(VkA, 0, 0, 0);
        keybd_event(VkA, 0, KeyEventKeyUp, 0);
        keybd_event(VkLeftWindows, 0, KeyEventKeyUp, 0);
    }

    /// <summary>Окно верхнего уровня на переднем плане, если у него есть нужная кнопка.</summary>
    private static IntPtr? ForegroundAppWindow(uint requiredStyle)
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero)
            return null;
        window = GetAncestor(window, GaRoot);
        if (window == IntPtr.Zero || !IsWindowVisible(window))
            return null;

        var className = new StringBuilder(64);
        GetClassName(window, className, className.Capacity);
        if (ShellWindowClasses.Contains(className.ToString(), StringComparer.Ordinal))
        {
            AppLog.Info($"Touchpad corner ignored: shell window {className}");
            return null;
        }

        if (((uint)GetWindowLongPtr(window, GwlStyle) & requiredStyle) == 0)
        {
            AppLog.Info($"Touchpad corner ignored: window {className} has no such button");
            return null;
        }
        return window;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scanCode, uint flags, nuint extraInfo);
}
