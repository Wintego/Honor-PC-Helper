using System.Drawing.Imaging;
using System.Globalization;
using HonorPCHelper;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--verify-package", var pathToExe])
            {
                VerifyPackageAsync(pathToExe).GetAwaiter().GetResult();
                return 0;
            }
            var culture = new CultureInfo(args.ElementAtOrDefault(1) ?? "ru-RU");
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var folder = args.FirstOrDefault() is { } path && !path.StartsWith("--") ? path : null;
            if (folder != null)
                Directory.CreateDirectory(folder);
            // Use the same UI synchronization context as the tray app. DoEvents
            // alone can leave continuations running on a worker between windows.
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.Idle += ExerciseWindows;
            Application.Run();
            void ExerciseWindows(object? sender, EventArgs e)
            {
                Application.Idle -= ExerciseWindows;
                try
                {
                    if (!args.Contains("--drivers"))
                    {
                        foreach (var dark in new[] { true, false })
                            Exercise(dark, 96, folder);
                        Exercise(true, 144, folder);
                        ExerciseFirstLaunch(folder);
                    }
                    ExerciseDrivers(folder);
                }
                finally { Application.ExitThread(); }
            }
            Task.Run(ExerciseFileSave).GetAwaiter().GetResult();
            Console.WriteLine("Windows UI smoke passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static IEnumerable<Control> Descendants(Control parent)
        => parent.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Exercise(bool dark, int dpi, string? folder)
    {
        var host = new SimulatedHost();
        var history = new History();
        var now = DateTime.UtcNow;
        for (var i = 0; i <= 60; i++)
            history.Add(now.AddSeconds((i - 60) * 5), host.Sample(i));
        using var form = new ControlCenterForm(host, CenterPage.Overview, dark, dpi, history);
        form.Show();
        Application.DoEvents();
        var theme = dark ? "dark" : "light";
        var pages = Enum.GetValues<CenterPage>();
        var nav = Descendants(form).OfType<CenterButton>().Where(b => b.Parent?.Dock == DockStyle.Left).ToList();
        Require(nav.Count == pages.Length + 1, "Missing navigation button");
        foreach (var page in pages)
        {
            nav[(int)page].PerformClick();
            form.Refresh();
            Application.DoEvents();
            Require(nav[(int)page].Selected && nav.Count(b => b.Selected) == 1, "Page not selected");
            var pageControls = Descendants(form).ToList();
            var cards = pageControls.OfType<Surface>().ToList();
            Require(cards.Count >= 2, $"Empty page {page}");
            var viewport = cards[0].Parent!.Parent!;
            Require(viewport.Width > form.ClientSize.Width / 2 && viewport.Height > form.ClientSize.Height / 2 &&
                viewport.Left >= nav[0].Parent!.Right && viewport.Top > 0, $"Incorrect content area on {page}");
            Require(!cards[0].Parent!.Bounds.IsEmpty && cards[0].Top == 0, $"Content missing on {page}");
            if (folder != null)
                Capture(form, Path.Combine(folder, $"{theme}-{dpi}-{page}.png"));

            if (page == CenterPage.Overview)
            {
                var metrics = pageControls.OfType<Button>().Where(b => b is not CenterButton).ToList();
                Require(metrics.Count == 5, "Missing graph tabs");
                foreach (var metric in metrics)
                    metric.PerformClick();
                pageControls.OfType<CenterButton>().Single(b => b.Text == ProfileService.Name(Profile.Night)).PerformClick();
                Require(host.LastProfile == Profile.Night, "Wrong profile");
            }
            if (page == CenterPage.Battery)
            {
                var limits = pageControls.OfType<NumericUpDown>().ToArray();
                var apply = limits[0].Parent!.Controls.OfType<CenterButton>().Single();
                limits[0].Value = 79;
                Require(!apply.Enabled, "An invalid charge range was allowed");
                limits[0].Value = 65;
                apply.PerformClick();
                Require(host.ChargeState.Range == new ChargeRange(65, 80), "Limit not applied");
            }
            if (page == CenterPage.Devices)
            {
                var rates = cards[2].Controls.OfType<ComboBox>().ToArray();
                rates[0].SelectedIndex = 1;
                cards[2].Controls.OfType<CenterButton>().Single().PerformClick();
                Require(host.Settings is { OnBatteryHz: 90, PluggedInHz: 120 }, "Frequency selection not saved");
                Require(host.Choices.Light == KeyboardBacklightLevel.Low, "Frequency change altered the keyboard");
            }
            if (page == CenterPage.Keys)
            {
                var f7 = pageControls.OfType<ComboBox>().Single(c => c.AccessibleName == "F7");
                f7.SelectedIndex = 0;
                f7.Parent!.Controls.OfType<CenterButton>().Single().PerformClick();
                Require(host.Settings.Preferences.Keys.F7 == KeyAction.None, "Key action not saved");
            }
        }

        form.Size = form.MinimumSize;
        foreach (var page in pages)
        {
            nav[(int)page].PerformClick();
            Application.DoEvents();
            foreach (var card in Descendants(form).OfType<Surface>())
            {
                foreach (Control child in card.Controls)
                    Require(child.Width > 1 && child.Left >= 0 && child.Right <= card.Width && child.Bottom <= card.Height,
                        $"{page}: {child.GetType().Name} {child.Bounds} outside {card.ClientRectangle}");
            }
            if (folder != null && dark && dpi == 96)
                Capture(form, Path.Combine(folder, $"small-{page}.png"));
        }
        nav.Last().PerformClick();
        Require(host.OpenedDrivers, "Drivers shortcut did not fire");
        form.Close();
        Application.DoEvents();
        Console.WriteLine($"{theme} {dpi} DPI: 6 pages at two sizes and UI commands OK.");
    }

    private static void ExerciseFirstLaunch(string? folder)
    {
        var host = new SimulatedHost { SensorAccess = false };
        using var form = new ControlCenterForm(host, CenterPage.Overview, false, 96);
        form.Show();
        Application.DoEvents();
        var enable = Descendants(form).OfType<CenterButton>()
            .Single(b => b.Text == L.T("Включить датчики", "Enable sensors", "启用传感器"));
        Require(enable.Visible && host.Requests == 0, "Opening the panel requested hardware access");
        if (folder != null)
            Capture(form, Path.Combine(folder, "first-launch.png"));
        enable.PerformClick();
        Require(host.Requests == 1 && host.SensorAccess, "Sensor access did not follow the explicit click");
        Require(!Descendants(form).OfType<CenterButton>().Any(b => b.Visible && b.Text == enable.Text),
            "Enable control did not disappear after granting access");
        form.Close();
        Console.WriteLine("First launch: no implicit authorization, explicit enable OK.");
    }

    private static void Capture(Form form, string path)
    {
        form.Refresh();
        Application.DoEvents();
        using var bitmap = new Bitmap(form.ClientSize.Width, form.ClientSize.Height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(form.PointToScreen(Point.Empty), Point.Empty, form.ClientSize);
        bitmap.Save(path, ImageFormat.Png);
    }
}

// Screenshot data stays in the test assembly. No production hardware service is constructed.
internal sealed class SimulatedHost : ICenterHost
{
    internal bool OpenedDrivers { get; private set; }
    public SettingsBackup Settings { get; private set; } = new(1,
        new() { Profiles = new() { Enabled = true, UseNightHours = true } },
        false, 18, 7, KeyboardBacklightLevel.Low, true, 60, 120, true);
    public Profile? LastProfile { get; private set; } = Profile.Work;
    public DeviceChoices Choices { get; private set; } = new(false, false, KeyboardBacklightLevel.Low, 30, 0, true, true, null);

    internal Readings Sample(int i)
    {
        int temp = (int)Math.Round(51 + 3 * Math.Sin(i / 4d) + 2 * Math.Cos(i / 1.7) +
            Math.Sin(i * 7) + 11 * Math.Exp(-Math.Pow((i - 33) / 4d, 2)));
        return new(74, true, 17.3 + Math.Sin(i / 3d) * 1.6,
            new(DateTime.UtcNow, 1980 + 32 * (temp - 45), 1930 + 30 * (temp - 45),
                temp, 31, 1, 60, 80, null, null, 0), 120, false, false, true);
    }

    public IReadOnlyList<uint> RefreshRates => [60, 90, 120];
    public Task SaveRefreshAsync(bool enabled, uint battery, uint ac, bool skipFullScreen)
    {
        Settings = Settings with { SwitchRefreshRate = enabled, OnBatteryHz = battery,
            PluggedInHz = ac, SkipFullScreen = skipFullScreen };
        return Task.CompletedTask;
    }
    internal bool SensorAccess { get; set; } = true;
    internal int Requests { get; private set; }

    public Task<Readings> SampleAsync(bool requestAccess)
    {
        if (requestAccess)
        {
            Requests++;
            SensorAccess = true;
        }
        return Task.FromResult(SensorAccess ? Sample(60) :
            new Readings(42, false, -7.2, null, 60, false, false, false));
    }
    public Task<BatteryHealth> ReadHealthAsync() => Task.FromResult(new BatteryHealth(75000, 70400, 124));
    public void Save(ControlPreferences preferences) => Settings = Settings with { Preferences = preferences };
    public Task ImportAsync(SettingsBackup settings) { Settings = settings; return Task.CompletedTask; }
    public Task SetChargeAsync(ChargeRange range) { ChargeState = (range, null); return Task.CompletedTask; }
    public (ChargeRange? Range, TopUp? Temporary) ChargeState { get; private set; } = (new ChargeRange(60, 80), null);
    public Task ToggleTopUpAsync(TopUp? expected) => Task.CompletedTask;
    public Task ApplyProfileAsync(Profile profile) { LastProfile = profile; return Task.CompletedTask; }
    public Task SetKeyboardAsync(KeyboardBacklightLevel level, ushort timeout) => Task.CompletedTask;
    public Task SetPerformanceAsync(bool target) => Task.CompletedTask;
    public void SetWarmth(int value) => Choices = Choices with { Warmth = value };
    public bool? ReadCooling(bool pluggedIn) => true;
    public void SetCooling(bool pluggedIn, bool active) { }
    public void ChooseTool(string path) => Choices = Choices with { ScreenshotTool = path };
    public void NightLight() { }
    public void Drivers() => OpenedDrivers = true;
    public void SetStartup(bool enabled) => Choices = Choices with { Startup = enabled };
}
