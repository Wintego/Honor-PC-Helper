using static HonorPCHelper.L;

namespace HonorPCHelper;

internal sealed partial class ControlCenterForm
{
    private void Battery(ControlPreferences settings)
    {
        var health = Card(145);
        Title(health, T("Состояние аккумулятора", "Battery health", "电池健康"));
        var labels = new[] { T("Износ", "Wear", "损耗"), T("Циклы", "Cycles", "循环次数"),
            T("Ёмкость", "Full capacity", "满充容量"), T("Проектная", "Design capacity", "设计容量") };
        var cells = labels.Select(label =>
        {
            var box = new Panel { BackColor = _theme.Surface };
            LabelAt(box, label, 0, 0, 0, 24, 13, false, _theme.Subtle);
            return box;
        }).ToArray();
        var values = cells.Select(cell => LabelAt(cell, "—", 0, 26, 0, 34, 18, true)).ToArray();
        Row(health, 52, 65, cells);
        LabelAt(health, T("Прочерк означает, что контроллер не передал значение.",
            "A dash means the controller did not report a reading.", "短横线表示控制器没有提供数据。"),
            18, 112, -14, 21, 12, false, _theme.Subtle);
        string Capacity(uint? value) => value == null ? "—" : $"{value / 1000d:0.#} {T("Вт·ч", "Wh", "瓦时")}";
        _refresh.Add(() =>
        {
            values[0].Text = _health?.Wear is double wear ? $"{wear:0.#}%" : "—";
            values[1].Text = _health?.Cycles?.ToString() ?? "—";
            values[2].Text = Capacity(_health?.FullMWh);
            values[3].Text = Capacity(_health?.DesignMWh);
        });

        var limits = Card(126);
        Title(limits, T("Лимит заряда", "Charge limit", "充电限制"), right: 294);
        var actual = LabelAt(limits, "", -291, 11, 272, 27, 13, true, _theme.Good);
        actual.TextAlign = ContentAlignment.MiddleRight;
        var modes = Enum.GetValues<BatteryProtectionMode>().Select(mode =>
        {
            var range = ChargeRange.For(mode);
            var text = mode == BatteryProtectionMode.Disabled ? T("До 100%", "No limit", "无限制") : BatteryProtectionMenu.Name(mode);
            var button = new CenterButton(_theme, text);
            button.Click += async (_, _) => await RunAsync(() => _host.SetChargeAsync(range));
            return button;
        }).ToArray();
        Row(limits, 47, 38, modes);
        Row(limits, 87, 26, Enum.GetValues<BatteryProtectionMode>().Select(mode => new Label
        {
            Text = ChargeRange.For(mode).ToString(), TextAlign = ContentAlignment.MiddleCenter,
            BackColor = _theme.Surface, Font = _theme.Font(13), ForeColor = _theme.Subtle
        }).ToArray());

        var custom = Card(146);
        Title(custom, T("Свой диапазон", "Custom range", "自定义范围"),
            T("Конец от 40 до 100%. Между порогами оставьте минимум 5%.",
                "Stop at 40–100%. Keep the two limits at least 5 points apart.", "停止阈值为 40–100%，两者需相差至少 5 个百分点。"));
        var fromName = T("Начало, %", "Start, %", "开始，%");
        var toName = T("Конец, %", "Stop, %", "停止，%");
        LabelAt(custom, fromName, 18, 70, 125, 22, 13, false, _theme.Subtle);
        LabelAt(custom, toName, 161, 70, 125, 22, 13, false, _theme.Subtle);
        var from = Number(custom, 18, 97, 118, 0, 95, settings.ChargeFrom, fromName);
        var to = Number(custom, 161, 97, 118, 40, 100, settings.ChargeTo, toName);
        var apply = ApplyButton(custom, T("Применить", "Apply", "应用"), -168, 85, 150, async () =>
        {
            var range = new ChargeRange((int)from.Value, (int)to.Value);
            await _host.SetChargeAsync(range);
            _host.Save(settings with { ChargeFrom = range.Start, ChargeTo = range.End });
        });
        void ValidateRange() => apply.Enabled = to.Value - from.Value >= 5;
        from.ValueChanged += (_, _) => ValidateRange();
        to.ValueChanged += (_, _) => ValidateRange();

        var once = Card(105);
        Title(once, T("Полная зарядка на один раз", "One full charge", "单次充满"));
        LabelAt(once, T("Прежний лимит вернётся после отключения питания или через 24 часа.",
            "Restore the previous limits on unplug or after 24 hours.", "断开电源或 24 小时后恢复原限制。"),
            18, 42, -235, 50, 13, false, _theme.Subtle);
        TopUp? pending = null;
        var topUp = ApplyButton(once, "", -219, 44, 200, () => _host.ToggleTopUpAsync(pending), false);
        _refresh.Add(() =>
        {
            var state = _host.ChargeState;
            pending = state.Temporary;
            actual.Text = state.Range is { } range
                ? T($"Выбрано {range}", $"Selected {range}", $"已选择 {range}")
                : T("Пороги неизвестны", "Unknown limits", "阈值未知");
            foreach (var id in Enum.GetValues<BatteryProtectionMode>())
                modes[(int)id].Selected = state.Range == ChargeRange.For(id) && pending == null;
            topUp.Text = pending is { } plan
                ? BatteryProtectionMenu.TopUpText(plan) : T("Зарядить до 100%", "Charge to 100%", "充至 100%");
            topUp.AccessibleName = topUp.Text;
        });
    }

    private void Profiles(DeviceChoices choices, ControlPreferences prefs)
    {
        var card = Card(154);
        Title(card, T("Выбрать профиль", "Choose a profile", "选择配置"),
            T("Профиль меняет режим, подсветку и частоту экрана.", "A profile changes performance, keyboard light and refresh rate.", "配置可更改性能、键盘背光和刷新率。"));
        ProfileButtons(card, 72);
        Row(card, 112, 28, Enum.GetValues<Profile>().Select(id =>
        {
            var preset = ProfileSettings.For(id);
            var level = LevelName(preset.Light);
            return new Label { Text = $"{level} · {preset.Hertz} Hz", TextAlign = ContentAlignment.MiddleCenter,
                BackColor = _theme.Surface, Font = _theme.Font(12), ForeColor = _theme.Subtle };
        }).ToArray());

        var perf = Card(100);
        Title(perf, choices.Hunter ? "HUNTER" : T("Производительный режим", "Performance mode", "高性能模式"));
        LabelAt(perf, choices.Hunter ? T("Управляется в PC Manager.", "Managed by PC Manager.", "由电脑管家管理。")
            : T("Для игр подключите зарядку. Нужен заряд от 20%.",
                "Gaming requires AC power and at least 20% charge.", "游戏需要接通电源，且电量至少为 20%。"),
            18, 40, -195, 47, 13, false, _theme.Subtle);
        ApplyButton(perf, choices.Performance ? T("Выключить", "Turn off", "关闭") : T("Включить", "Turn on", "开启"),
            -168, 30, 150, () => _host.SetPerformanceAsync(!choices.Performance), false).Enabled = !choices.Hunter;

        var rules = prefs.Profiles;
        var automatic = Card(278);
        Title(automatic, T("Автоматический выбор", "Automatic selection", "自动切换"));
        var enabled = Check(automatic, T("Менять профиль при смене питания", "Switch with power source", "电源变化时切换配置"),
            rules.Enabled, 18, 45, -18);
        var acLabel = T("От сети", "Plugged in", "接通电源");
        var batteryLabel = T("От батареи", "On battery", "电池供电");
        LabelAt(automatic, acLabel, 18, 80, 210, 24, 13, false, _theme.Subtle);
        LabelAt(automatic, batteryLabel, 258, 80, 210, 24, 13, false, _theme.Subtle);
        var ac = Pick(automatic, 18, 107, 210, acLabel, Enum.GetValues<Profile>(), rules.PluggedIn, ProfileService.Name);
        var battery = Pick(automatic, 258, 107, 210, batteryLabel, Enum.GetValues<Profile>().Where(p => p != Profile.Gaming),
            rules.Unplugged, ProfileService.Name);
        var night = Check(automatic, T("Ночью использовать профиль «Ночь»", "Use Night during these hours", "在以下时段使用夜间模式"),
            rules.UseNightHours, 18, 145, -18);
        var start = Number(automatic, 18, 188, 92, 0, 23, rules.NightFrom, T("Начало ночи", "Night starts", "夜间开始"));
        LabelAt(automatic, ":00    —", 114, 185, 68, 30);
        var end = Number(automatic, 186, 188, 92, 0, 23, rules.NightUntil, T("Конец ночи", "Night ends", "夜间结束"));
        LabelAt(automatic, ":00", 282, 185, 58, 30);
        var hint = LabelAt(automatic, "", 18, 218, -174, 53, 13, false, _theme.Subtle);
        void UpdateHint() => hint.Text = enabled.Checked && !_history.Latest.TaskInstalled
            ? T("Для автопрофилей включите датчики на странице «Обзор».",
                "Enable sensors in Overview to use automatic profiles.", "在概览中启用传感器以使用自动配置。")
            : T("Ручной выбор действует до смены питания или расписания.",
                "A manual choice lasts until power or schedule changes.", "手动选择会保留至电源或计划变化。");
        _refresh.Add(UpdateHint);
        var save = SaveButton(automatic, 223, () => _host.Save(prefs with
        {
            Profiles = new ProfileRules
            {
                Enabled = enabled.Checked, PluggedIn = Chosen<Profile>(ac), Unplugged = Chosen<Profile>(battery),
                UseNightHours = night.Checked, NightFrom = (int)start.Value, NightUntil = (int)end.Value
            }
        }));
        void Sync()
        {
            night.Enabled = ac.Enabled = battery.Enabled = enabled.Checked;
            start.Enabled = end.Enabled = enabled.Checked && night.Checked;
            save.Enabled = start.Value != end.Value;
            UpdateHint();
        }
        enabled.CheckedChanged += (_, _) => Sync();
        night.CheckedChanged += (_, _) => Sync();
        start.ValueChanged += (_, _) => Sync();
        end.ValueChanged += (_, _) => Sync();
        Sync();
    }
}
