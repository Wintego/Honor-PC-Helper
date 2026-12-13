using static HonorPCHelper.L;

namespace HonorPCHelper;

internal sealed partial class ControlCenterForm
{
    private static string LevelName(KeyboardBacklightLevel level) => level switch
    {
        KeyboardBacklightLevel.Off => T("Выкл.", "Off", "关闭"),
        KeyboardBacklightLevel.Low => T("Слабая", "Low", "低"),
        _ => T("Сильная", "High", "高")
    };

    private void Devices(DeviceChoices choices, SettingsBackup settings)
    {
        var keyboard = Card(123);
        Title(keyboard, T("Подсветка клавиатуры", "Keyboard backlight", "键盘背光"));
        var levelText = T("Яркость", "Brightness", "亮度");
        var delayText = T("Выключать через", "Turn off after", "关闭延时");
        LabelAt(keyboard, levelText, 18, 43, 150, 22, 13, false, _theme.Subtle);
        LabelAt(keyboard, delayText, 198, 43, 150, 22, 13, false, _theme.Subtle);
        var light = Pick(keyboard, 18, 70, 152, levelText, Enum.GetValues<KeyboardBacklightLevel>(),
            choices.Light ?? KeyboardBacklightLevel.Off, LevelName);
        var timeout = Pick(keyboard, 198, 70, 150, delayText, new ushort[] { 0, 15, 30, 60, 300, choices.Timeout }.Distinct().Order(),
            choices.Timeout, s => s == 0 ? T("Никогда", "Never", "从不") : $"{s} {T("сек.", "s", "秒")}");
        ApplyButton(keyboard, T("Применить", "Apply", "应用"), -151, 65, 133,
            () => _host.SetKeyboardAsync(Chosen<KeyboardBacklightLevel>(light), Chosen<ushort>(timeout)));

        var display = Card(173);
        Title(display, T("Теплота экрана", "Screen warmth", "屏幕色温"),
            T("Действует до выхода из программы. Нужен один активный экран.",
                "Applies until you exit. Requires one active display.", "仅限单显示器，退出后恢复。"));
        var strength = new TrackBar
        {
            Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, Value = choices.Warmth,
            TickStyle = TickStyle.None, BackColor = _theme.Surface, AutoSize = false,
            AccessibleName = T("Теплота экрана", "Screen warmth", "屏幕色温")
        };
        Place(display, strength, 12, 80, -235, 35);
        var percent = LabelAt(display, $"{strength.Value}%", -225, 76, 68);
        strength.ValueChanged += (_, _) => percent.Text = $"{strength.Value}%";
        ApplyButton(display, T("Применить", "Apply", "应用"), -151, 70, 133,
            () => { _host.SetWarmth(strength.Value); return Task.CompletedTask; });
        ButtonAt(display, T("Ночной свет Windows", "Windows Night light", "Windows 夜间模式"),
            18, 118, 221, _host.NightLight);
        ApplyButton(display, T("Сбросить", "Reset", "重置"), -151, 118, 133,
            () => { _host.SetWarmth(0); return Task.CompletedTask; }, false);

        var rates = Card(190);
        Title(rates, T("Частота обновления", "Refresh rate", "刷新率"));
        var enabled = Check(rates, T("Переключать при смене питания", "Switch with power source", "根据电源切换"),
            settings.SwitchRefreshRate, 18, 39, -18);
        var skip = Check(rates, T("Пропускать игры и видео на весь экран", "Skip full-screen games and videos", "全屏游戏和视频时跳过"),
            settings.SkipFullScreen, 18, 70, -18);
        var available = _host.RefreshRates;
        if (available.Count > 0)
        {
            ComboBox Rate(int x, string caption, uint saved)
            {
                LabelAt(rates, caption, x, 104, 145, 22, 13, false, _theme.Subtle);
                return Pick(rates, x, 133, 150, caption, available.Append(0u),
                    saved == 0 ? 0 : RefreshRateController.Nearest(available, saved),
                    value => value == 0 ? T("Не менять", "Keep current", "不更改") : $"{value} {T("Гц", "Hz", "Hz")}");
            }
            var battery = Rate(18, T("От батареи", "On battery", "电池供电"), settings.OnBatteryHz);
            var acRate = Rate(198, T("От сети", "Plugged in", "接通电源"), settings.PluggedInHz);
            ApplyButton(rates, T("Сохранить", "Save", "保存"), -151, 129, 133,
                () => _host.SaveRefreshAsync(enabled.Checked, Chosen<uint>(battery), Chosen<uint>(acRate), skip.Checked));
        }
        else
        {
            enabled.Enabled = skip.Enabled = false;
            LabelAt(rates, T("Подключите один экран, который сообщает поддерживаемые частоты.",
                "Connect one display that reports supported refresh rates.", "请连接一台支持读取刷新率的显示器。"),
                18, 107, -18, 60, 13, false, _theme.Subtle);
        }

        if (choices.OnAc is bool ac && _host.ReadCooling(ac) is bool active)
        {
            var cooling = Card(130);
            Title(cooling, ac ? T("Охлаждение от сети", "AC cooling policy", "接电散热策略")
                : T("Охлаждение от батареи", "Battery cooling policy", "电池散热策略"),
                T("Windows изменит политику для текущей схемы питания.", "This changes the current Windows power plan.", "更改当前 Windows 电源计划。"));
            var policy = Pick(cooling, 18, 78, -186, T("Политика", "Policy", "策略"),
                new[] { true, false }, active, value => value
                    ? T("Активная · сначала вентилятор", "Active · fan first", "主动 · 优先风扇")
                    : T("Пассивная · сначала снижение частоты", "Passive · slow the CPU first", "被动 · 优先降低频率"));
            ApplyButton(cooling, T("Применить", "Apply", "应用"), -151, 74, 133,
                () => { _host.SetCooling(ac, Chosen<bool>(policy)); return Task.CompletedTask; });
        }
    }

    private static string ActionName(KeyAction action) => action switch
    {
        KeyAction.Microphone => T("Микрофон", "Microphone", "麦克风"),
        KeyAction.Camera => T("Встроенная камера", "Built-in camera", "内置摄像头"),
        KeyAction.Screenshot => T("Ножницы Windows", "Windows Snipping Tool", "Windows 截图工具"),
        KeyAction.SnippingApp => T("Своя программа снимков", "Custom screenshot app", "自定义截图程序"),
        KeyAction.Performance => T("Производительный режим", "Performance mode", "高性能模式"),
        KeyAction.NightLight => T("Ночной свет Windows", "Windows Night light", "Windows 夜间模式"),
        KeyAction.ControlCenter => T("Панель управления", "Control center", "控制中心"),
        _ => T("Не назначено", "Unassigned", "未分配")
    };

    private void KeysPage(DeviceChoices choices, ControlPreferences prefs)
    {
        var keyCard = Card(398);
        Title(keyCard, T("Действия клавиш", "Function key actions", "功能键操作"),
            T("F7, F8 и F12 зависят от прошивки. F10 и F11 работают через Windows.",
                "F7, F8 and F12 depend on firmware. Windows handles F10 and F11.", "F7、F8、F12 依赖固件，F10、F11 使用 Windows 快捷键。"));
        ComboBox Key(int y, string label, KeyAction selected)
        {
            LabelAt(keyCard, label, 22, y, 78, 32, 15, true);
            return Pick(keyCard, 111, y, -20, label, Enum.GetValues<KeyAction>(), selected, ActionName);
        }
        var keys = prefs.Keys;
        var f7 = Key(82, "F7", keys.F7);
        var f8 = Key(131, "F8", keys.F8);
        var f10 = Key(180, "F10", keys.F10);
        var f11 = Key(229, "F11", keys.F11);
        var f12 = Key(278, "F12", keys.F12);
        LabelAt(keyCard, T("F10 и F11 при назначении станут глобальными.",
            "Assigned F10 and F11 become global shortcuts.", "绑定后 F10 和 F11 将成为全局快捷键。"),
            18, 328, -174, 57, 13, false, _theme.Subtle);
        SaveButton(keyCard, 341, () => _host.Save(prefs with { Keys = new(Chosen<KeyAction>(f7), Chosen<KeyAction>(f8),
            Chosen<KeyAction>(f10), Chosen<KeyAction>(f11), Chosen<KeyAction>(f12)) }));

        var tool = Card(124);
        Title(tool, T("Программа для снимков", "Screenshot application", "截图程序"));
        var name = LabelAt(tool, choices.ScreenshotTool ?? T("Программа не выбрана", "No application selected", "未选择程序"),
            18, 45, -183, 55, 13, false, _theme.Subtle);
        ButtonAt(tool, T("Выбрать…", "Browse…", "选择…"), -158, 55, 140, () =>
        {
            using var dialog = new OpenFileDialog { Filter = "Windows (*.exe)|*.exe", CheckFileExists = true };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _host.ChooseTool(dialog.FileName);
                name.Text = dialog.FileName;
            }
        });
    }

    private void Preferences(DeviceChoices choices, ControlPreferences prefs)
    {
        var general = Card(178);
        Title(general, T("Поведение программы", "Preferences", "偏好设置"));
        var startup = Check(general, T("Запускать вместе с Windows", "Start with Windows", "开机自启动"), choices.Startup, 18, 46, -18);
        var notify = Check(general, T("Сообщать о переключении профилей и режимов",
            "Notify when profiles and modes change", "切换配置和模式时通知"), prefs.NotifyModes, 18, 82, -18);
        SaveButton(general, 123, () =>
        {
            if (choices.Startup != startup.Checked)
                _host.SetStartup(startup.Checked);
            _host.Save(prefs with { NotifyModes = notify.Checked });
        });

        var transfer = Card(159);
        Title(transfer, T("Перенос настроек", "Transfer settings", "迁移设置"));
        LabelAt(transfer, T("Сохраняются профили, клавиши, расписание подсветки, настройки частоты и выбранные пороги. Путь к программе снимков остаётся на этом компьютере.",
            "Includes profiles, keys, keyboard schedule, refresh settings and custom limits. The screenshot app path stays on this computer.",
            "包括配置、按键、背光计划、刷新率和自定义阈值。截图程序路径仅保留在本机。"), 18, 38, -18, 61, 13, false, _theme.Subtle);
        ApplyButton(transfer, T("Экспорт JSON", "Export JSON", "导出 JSON"), 18, 104, 163, ExportAsync, false);
        ApplyButton(transfer, T("Импорт JSON", "Import JSON", "导入 JSON"), 194, 104, 163, ImportAsync, false);

        var software = Card(136);
        Title(software, "Honor PC Helper", T("Источник обновлений", "Update source", "更新来源") + $"   ·   {ReleaseChannel.Repository}");
        ButtonAt(software, T("Драйверы и обновления", "Drivers and updates", "驱动和更新"), 18, 78, 258, _host.Drivers);
    }

    private async Task ExportAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "JSON (*.json)|*.json", FileName = "HonorPC-settings.json", DefaultExt = "json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            throw new OperationCanceledException();
        await File.WriteAllTextAsync(dialog.FileName, _host.Settings.Serialize());
    }

    private async Task ImportAsync()
    {
        using var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            throw new OperationCanceledException();
        await using var input = File.OpenRead(dialog.FileName);
        if (input.Length > SettingsBackup.MaxBytes)
            throw new InvalidDataException(T("Файл больше 64 КБ.", "File exceeds 64 KB.", "文件超过 64 KB。"));
        using var text = new StreamReader(input);
        var settings = SettingsBackup.Parse(await text.ReadToEndAsync());
        if (IsDisposed || MessageBox.Show(this, T(
            "Заменить профили, клавиши и расписание? Автоматические правила могут примениться сразу. Лимит заряда нужно включить вручную.",
            "Replace profiles, keys and schedules? Automatic rules may apply immediately. Charge limits require manual activation.",
            "确定要替换配置、按键和计划吗？自动规则可能立即生效。充电限制需要手动启用。"),
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            throw new OperationCanceledException();
        await _host.ImportAsync(settings);
    }
}
