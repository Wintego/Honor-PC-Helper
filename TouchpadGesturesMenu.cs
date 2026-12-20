namespace HonorPCHelper;

internal static class TouchpadGesturesMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        AddGesture(menu,
            L.T("Яркость (слева)", "Brightness (left)", "亮度（左侧）"),
            L.T("Проведите вертикально вдоль левого края одним пальцем.",
                "Swipe vertically along the left edge with one finger.",
                "用一根手指沿左边缘垂直滑动。"),
            TouchpadEdgeGesture.Brightness);

        AddGesture(menu,
            L.T("Громкость (справа)", "Volume (right)", "音量（右侧）"),
            L.T("Проведите вертикально вдоль правого края одним пальцем.",
                "Swipe vertically along the right edge with one finger.",
                "用一根手指沿右边缘垂直滑动。"),
            TouchpadEdgeGesture.Volume);

        AddGesture(menu,
            L.T("Быстрые настройки (два пальца справа)", "Quick settings (two fingers, right)", "快速设置（双指右侧）"),
            L.T("Проведите двумя пальцами от правого края внутрь - откроется панель Win+A.",
                "Swipe in from the right edge with two fingers to open the Win+A panel.",
                "双指从右边缘向内滑动，打开 Win+A 面板。"),
            TouchpadEdgeGesture.QuickSettings);

        AddGesture(menu,
            L.T("Свернуть и закрыть окно (верхние углы)", "Minimize and close (top corners)", "最小化和关闭窗口（顶部角落）"),
            L.T("Нажатие в левом верхнем углу сворачивает активное окно, в правом - закрывает его, как кнопка ×.",
                "A press in the top-left corner minimizes the active window, in the top-right corner closes it like the × button.",
                "按压左上角最小化当前窗口，按压右上角像 × 按钮一样关闭窗口。"),
            TouchpadEdgeGesture.WindowCorners);
    }

    private static void AddGesture(
        NativePopupMenu menu, string text, string tooltip, TouchpadEdgeGesture gesture)
    {
        var enabled = TouchpadGesturesController.IsEnabled(gesture);
        menu.AddItem(text, () => Toggle(gesture, !enabled), @checked: enabled, tooltip: tooltip);
    }

    private static void Toggle(TouchpadEdgeGesture gesture, bool enabled)
    {
        try
        {
            TouchpadGesturesController.Apply(gesture, enabled);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Failed to set touchpad edge gesture {gesture}", exception);
            MessageBox.Show(exception.Message, "Honor PC Helper",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
