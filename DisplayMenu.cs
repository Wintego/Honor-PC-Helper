namespace HonorPCHelper;

/// <summary>
/// Подменю трея «Экран»: сенсорный ввод и частота обновления встроенной панели.
/// Группы разделены серыми заголовками, как в подменю «Тачпад».
/// </summary>
internal static class DisplayMenu
{
    internal static void Build(NativePopupMenu menu, Action onRefreshRateChanged)
    {
        if (TouchscreenMenu.Build(menu))
            menu.AddSeparator();

        // Заголовок группы с текущей частотой строит само меню частоты.
        RefreshRateMenu.Build(menu, onRefreshRateChanged);
    }
}
