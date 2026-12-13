using System.ComponentModel;
using Microsoft.Win32;
using static HonorPCHelper.L;

namespace HonorPCHelper;

internal sealed partial class ControlCenterForm : Form
{
    private readonly ICenterHost _host;
    private readonly Design _theme;
    private readonly Panel _scroll = new() { AutoScroll = true, TabStop = false, Dock = DockStyle.Fill };
    private readonly Panel _page = new();
    private readonly Label _heading;
    private readonly Label _status;
    private readonly Dictionary<CenterPage, CenterButton> _nav = [];
    private readonly System.Windows.Forms.Timer _samples = new() { Interval = History.IntervalSeconds * 1000 };
    private readonly History _history;
    private readonly List<Action> _refresh = [];
    private readonly string[] _names =
    [
        T("Обзор", "Overview", "概览"), T("Аккумулятор", "Battery", "电池"),
        T("Профили", "Profiles", "配置"), T("Устройства", "Devices", "设备"),
        T("Клавиши", "Shortcuts", "快捷键"), T("Настройки", "Settings", "设置")
    ];
    private CenterPage _current;
    private int _nextY;
    private bool _busy;
    private bool _reading;
    private BatteryHealth? _health;

    internal ControlCenterForm(ICenterHost host, CenterPage initial, bool? dark = null, int? dpi = null, History? history = null)
    {
        _host = host;
        _history = history ?? new();
        _theme = new Design(dark ?? UseDarkTheme(), dpi ?? DeviceDpi);
        AutoScaleMode = AutoScaleMode.None;
        Text = "Honor PC Helper";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = _theme.Font();
        ForeColor = _theme.Ink;
        BackColor = _theme.Canvas;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize = new Size(Math.Min(U(824), area.Width), Math.Min(U(560), area.Height));
        ClientSize = new Size(Math.Min(U(1096), area.Width - U(40)), Math.Min(U(720), area.Height - U(70)));

        var rail = new Panel { Dock = DockStyle.Left, Width = U(212), BackColor = _theme.Rail };
        var header = new Panel { Dock = DockStyle.Top, Height = U(82), BackColor = BackColor };
        _heading = LabelAt(header, "", 28, 19, -265, 45, 27, true);
        _status = LabelAt(header, "", -260, 25, 230, 34, 13, false, _theme.Subtle);
        _status.TextAlign = ContentAlignment.MiddleRight;
        var brand = new Panel { BackColor = _theme.Rail };
        brand.Paint += (_, e) =>
        {
            if (Icon != null)
                e.Graphics.DrawIcon(Icon, brand.ClientRectangle);
        };
        Place(rail, brand, 16, 22, 38, 38);
        LabelAt(rail, "Honor PC Helper", 62, 23, 148, 36, 16, true);
        foreach (var page in Enum.GetValues<CenterPage>())
        {
            var button = new CenterButton(_theme, _names[(int)page], page: page);
            Place(rail, button, 12, 92 + (int)page * 51, -12, 45);
            button.Click += (_, _) => Navigate(page);
            _nav.Add(page, button);
        }

        var drivers = ButtonAt(rail, T("Драйверы и BIOS", "Drivers and BIOS", "驱动程序与 BIOS"),
            16, -99, -16, _host.Drivers);
        drivers.BackColor = _theme.Rail;
        var version = typeof(ControlCenterForm).Assembly.GetName().Version?.ToString(3);
        LabelAt(rail, $"v{version}", 16, -50, -16, 30, 13, false, _theme.Subtle).TextAlign = ContentAlignment.MiddleCenter;
        _scroll.Controls.Add(_page);
        _scroll.Resize += (_, _) => ResizePage();
        Controls.Add(_scroll);
        Controls.Add(header);
        Controls.Add(rail);

        _samples.Tick += async (_, _) => await SampleAsync();
        Shown += async (_, _) =>
        {
            _samples.Start();
            _ = LoadHealthAsync();
            await SampleAsync();
        };
        Navigate(initial);
    }

    private int U(int value) => _theme.Px(value);

    private static bool UseDarkTheme() => Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1) is 0;

    internal void Navigate(CenterPage page)
    {
        if (_busy || IsDisposed)
            return;
        _current = page;
        foreach (var (id, button) in _nav)
            button.Selected = id == page;
        _heading.Text = _names[(int)page];
        _scroll.AutoScrollPosition = Point.Empty;
        _page.SuspendLayout();
        _refresh.Clear();
        while (_page.Controls.Count != 0)
            _page.Controls[0].Dispose();
        _nextY = 0;
        ResizePage();
        var choices = _host.Choices;
        var settings = _host.Settings;
        switch (page)
        {
            case CenterPage.Overview: Overview(); break;
            case CenterPage.Battery: Battery(settings.Preferences); break;
            case CenterPage.Profiles: Profiles(choices, settings.Preferences); break;
            case CenterPage.Devices: Devices(choices, settings); break;
            case CenterPage.Keys: KeysPage(choices, settings.Preferences); break;
            case CenterPage.Preferences: Preferences(choices, settings.Preferences); break;
        }
        _page.Height = U(_nextY + 10);
        _page.ResumeLayout(true);
        ResizePage();
        UpdateReadings();
    }

    private void ResizePage()
    {
        var width = Math.Max(U(534), _scroll.ClientSize.Width - U(56));
        _page.SetBounds(U(28) + _scroll.AutoScrollPosition.X, _scroll.AutoScrollPosition.Y, width, _page.Height);
    }

    private async Task LoadHealthAsync()
    {
        try { _health = await _host.ReadHealthAsync(); }
        catch (Exception ex) { AppLog.Error("Battery health query failed", ex); }
        if (!IsDisposed)
            UpdateReadings();
    }

    private async Task SampleAsync(bool interactive = false)
    {
        if (IsDisposed || WindowState == FormWindowState.Minimized || (!interactive && (_reading || _busy)))
            return;
        _reading = true;
        try
        {
            var data = await _host.SampleAsync(interactive);
            if (IsDisposed)
                return;
            _history.Add(DateTime.UtcNow, data);
            UpdateReadings();
        }
        catch (Exception ex) when (!interactive)
        {
            AppLog.Error("Panel sensor query failed", ex);
            if (!IsDisposed)
                _status.Text = T("Нет данных", "Unavailable", "暂无数据");
        }
        finally { _reading = false; }
    }

    private void UpdateReadings()
    {
        if (_history.LastUpdate != default && !_busy)
        {
            var data = _history.Latest;
            var power = data.PluggedIn switch
            {
                true => T("От сети", "Plugged in", "已接电源"),
                false => T("От батареи", "On battery", "使用电池"),
                _ => T("Питание", "Power", "电源")
            };
            _status.Text = data.Percent is int pct ? $"{power}    ·    {pct}%" : power;
            _status.ForeColor = _theme.Subtle;
        }
        foreach (var action in _refresh)
            action();
    }

    private async Task RunAsync(Func<Task> perform, bool rebuild = true)
    {
        if (_busy || IsDisposed)
            return;
        _busy = true;
        _page.Enabled = false;
        _status.Text = T("Применение…", "Applying…", "正在应用…");
        var successful = false;
        try
        {
            await perform();
            successful = true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppLog.Error("Control center action failed", ex);
            if (!IsDisposed)
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy = false;
            if (!IsDisposed)
            {
                _page.Enabled = true;
                _status.Text = "";
                if (rebuild && successful)
                {
                    var offset = -_scroll.AutoScrollPosition.Y;
                    Navigate(_current);
                    _scroll.AutoScrollPosition = new(0, offset);
                }
                if (successful)
                {
                    _status.Text = T("Готово", "Done", "完成");
                    _status.ForeColor = _theme.Good;
                }
                else UpdateReadings();
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _samples.Dispose();
        base.Dispose(disposing);
        if (disposing)
            _theme.Dispose();
    }
}
