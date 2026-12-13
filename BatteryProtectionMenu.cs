namespace HonorPCHelper;

internal static class BatteryProtectionMenu
{
    internal static string Name(BatteryProtectionMode mode) => mode switch
    {
        BatteryProtectionMode.Home => L.T("Дом", "Home", "居家"),
        BatteryProtectionMode.Office => L.T("Офис", "Office", "办公"),
        BatteryProtectionMode.Travel => L.T("Путешествия", "Travel", "出行"),
        _ => L.T("Без ограничения", "No limit", "不限制")
    };

    internal static string TopUpText(TopUp? pending)
        => pending is { } plan
            ? L.T($"Вернуть {plan.Previous}", $"Restore {plan.Previous}", $"恢复 {plan.Previous}")
            : L.T("Зарядить до 100% один раз", "Charge to 100% once", "单次充至 100%");

    internal static void Build(NativePopupMenu menu, BatteryProtectionService service)
    {
        var current = HardwareSettings.BatteryProtection;
        var pending = service.Pending;
        foreach (var preset in Enum.GetValues<BatteryProtectionMode>())
        {
            var range = ChargeRange.For(preset);
            menu.AddItem($"{Name(preset)}  {range}", () => Run(() => service.SetAsync(range)),
                @checked: current == range && pending is null);
        }
        menu.AddSeparator();
        menu.AddItem(TopUpText(pending), () => Run(() => service.ToggleTopUpAsync(pending)),
            @checked: pending is not null,
            tooltip: L.T("Прежний лимит вернётся после отключения питания или через 24 часа.",
                "The previous limit returns when you unplug or after 24 hours.",
                "断开电源或 24 小时后恢复之前的限制。"));
    }

    private static async void Run(Func<Task> action)
    {
        try { await action(); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Honor PC Helper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
