using HonorPCHelper;

internal static partial class Program
{
    private static void PumpUntil(Func<bool> ready)
    {
        var end = Environment.TickCount64 + 10_000;
        while (!ready())
        {
            if (Environment.TickCount64 > end)
                throw new TimeoutException("Window did not finish the operation");
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Application.DoEvents();
    }

    private static void ExerciseDrivers(string? folder)
    {
        var serialReads = 0;
        var scans = 0;
        var catalogs = 0;
        var apps = 0;
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queries = new DriverManagerForm.DriverQueries(
            token =>
            {
                scans++;
                token.Register(() => canceled.TrySetResult());
                IReadOnlyList<DriverComponent> rows = Enumerable.Range(1, 40)
                    .Select(i => new DriverComponent(i, $"Device-{i}", $"Component {i}", $"1.0.{scans}", "Driver"))
                    .ToList();
                return Task.FromResult(rows);
            },
            (components, _) =>
            {
                Interlocked.Increment(ref catalogs);
                return Task.FromResult(new DriverCheckResult(components, [], new Dictionary<int, string>(), false));
            },
            _ =>
            {
                apps++;
                return Task.FromResult<ApplicationUpdateCheck?>(new(new ApplicationUpdateService().CurrentVersion, null));
            },
            () => { Interlocked.Increment(ref serialReads); return "SIMULATED-SERIAL"; });

        using var form = new DriverManagerForm(queries);
        form.Show();
        var controls = Descendants(form).ToArray();
        var refresh = controls.OfType<Button>().Single(b => b.AccessibleName == L.T("Обновить список", "Refresh list", "刷新列表"));
        PumpUntil(() => apps == 1 && refresh.Enabled);
        Require(Screen.FromControl(form).WorkingArea.Contains(form.Bounds), $"Outside working area: {form.Bounds}");
        var viewport = form.Controls.OfType<Panel>().Single(p => p.AutoScroll);
        Require(viewport.VerticalScroll.Visible, $"A list of 40 drivers must scroll: {viewport.ClientSize} vs {viewport.DisplayRectangle}");
        Require(Descendants(form).OfType<LinkLabel>().Any(l => l.Text == "1.0.1"), "Installed version missing");
        var serial = controls.OfType<TextBox>().Single();
        Require(serialReads == 0 && serial.Text.Length == 0, "Serial number read before request");
        if (folder != null)
            Capture(form, Path.Combine(folder, "drivers.png"));

        var reveal = controls.OfType<Button>().Single(b => b.Text == L.T("Показать", "Show", "显示"));
        reveal.PerformClick();
        PumpUntil(() => serial.Text == "SIMULATED-SERIAL" && reveal.Enabled);
        reveal.PerformClick();
        Application.DoEvents();
        Require(serial.TextLength == 0 && serialReads == 1,
            $"Serial number not hidden (length {serial.TextLength}, calls {serialReads}, enabled {reveal.Enabled})");

        form.Size = form.MinimumSize;
        var size = form.Size;
        refresh.PerformClick();
        PumpUntil(() => apps == 2 && refresh.Enabled);
        Require(scans == 2 && catalogs == 2 && size == form.Size, "Refresh cached data or changed the window size");
        Require(Descendants(form).OfType<LinkLabel>().Any(l => l.Text == "1.0.2"), "Version stale after refresh");
        if (folder != null)
            Capture(form, Path.Combine(folder, "drivers-small.png"));
        form.Close();
        Require(canceled.Task.IsCompleted, "Window lifetime token was not canceled");

        var blocked = new TaskCompletionSource<IReadOnlyList<DriverComponent>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = false;
        using var closing = new DriverManagerForm(queries with
        {
            Inventory = token =>
            {
                started = true;
                token.Register(() => blocked.TrySetCanceled(token));
                return blocked.Task;
            }
        });
        closing.Show();
        PumpUntil(() => started);
        closing.Close();
        PumpUntil(() => blocked.Task.IsCanceled);
        Require(apps == 2 && catalogs == 2, "Closing a loading window started another query");
        ExerciseIndependentChecks(folder);
        Console.WriteLine("Driver window: refresh, scroll, hidden serial, service isolation and cancellation OK.");
    }

    private static void ExerciseIndependentChecks(string? folder)
    {
        var installed = new ApplicationUpdateService().CurrentVersion.ToString(3);
        var wifi = new DriverComponent(15, "WiFi", "Wi-Fi", "1.0.0", "Driver");
        var bios = new DriverComponent(23, "BIOS", "BIOS", "1.0.0", "BIOS");
        var package = new DriverUpdate(wifi, "2.0.0", "1", "https://example.invalid/", 10, null);
        var app = new ApplicationUpdate(new Version(99, 0, 0), ReleaseChannel.Latest, ReleaseChannel.Latest, 10, new string('f', 64));
        var newer = new ApplicationUpdateCheck(app.Version, app);
        var pending = new TaskCompletionSource<ApplicationUpdateCheck?>();
        var onClose = new TaskCompletionSource<ApplicationUpdateCheck?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var canceled = false;
        Task<ApplicationUpdateCheck?> Query(CancellationToken token)
        {
            switch (++calls)
            {
                case 1: return Task.FromResult<ApplicationUpdateCheck?>(ApplicationUpdateCheck.NoStableRelease);
                case 2: return Task.FromException<ApplicationUpdateCheck?>(new HttpRequestException("Simulated network outage"));
                case 3:
                    token.Register(() => canceled = true);
                    return pending.Task;
                case 4: return Task.FromResult<ApplicationUpdateCheck?>(newer);
                case 6:
                    token.Register(() => onClose.TrySetCanceled(token));
                    return onClose.Task;
                default: return Task.FromResult<ApplicationUpdateCheck?>(new(new Version(1, 0, 0), null));
            }
        }

        var queries = new DriverManagerForm.DriverQueries(
            _ => Task.FromResult<IReadOnlyList<DriverComponent>>([wifi]),
            (_, _) => Task.FromResult(new DriverCheckResult([wifi, bios], calls == 2 ? [package] : [],
                new Dictionary<int, string> { [15] = calls == 2 ? "2.0.0" : "1.0.0" }, calls != 5)),
            Query, () => throw new InvalidOperationException("Unexpected serial lookup"));
        using var form = new DriverManagerForm(queries);
        form.Show();
        T Named<T>(string name) where T : Control => Descendants(form).OfType<T>().Single(c => c.AccessibleName == name);
        var refresh = Named<Button>(L.T("Обновить список", "Refresh list", "刷新列表"));
        var summary = Named<Label>(L.T("Проверка драйверов и BIOS", "Driver and BIOS check", "驱动程序和 BIOS 检查"));
        var status = Named<Label>(L.T("Обновление программы", "App update", "应用更新"));
        var version = Named<LinkLabel>(L.T("Версия программы", "App version", "应用版本"));
        void Scan(int expected)
        {
            if (expected > 1) refresh.PerformClick();
            PumpUntil(() => calls == expected && refresh.Enabled);
        }

        Scan(1);
        var noDrivers = L.T("Обновлений драйверов и BIOS не найдено", "No driver or BIOS updates found", "未发现驱动程序或 BIOS 更新");
        Require(summary.Text == noDrivers, $"Missing stable release hid a successful driver check: {summary.Text}");
        Require(status.Text == L.T("Нет стабильного релиза", "No stable release", "暂无正式版") &&
            version.Text == installed && version.Tag == null, "Wrong version or status for a prerelease-only repository");
        if (folder != null) Capture(form, Path.Combine(folder, "drivers-no-stable.png"));
        form.Size = form.MinimumSize;
        Application.DoEvents();
        if (folder != null) Capture(form, Path.Combine(folder, "drivers-no-stable-small.png"));

        Scan(2);
        Require(summary.Text == L.T("Обновления драйверов и BIOS (1)", "Driver and BIOS updates · 1", "驱动程序和 BIOS 更新 · 1") &&
            Descendants(form).OfType<LinkLabel>().Any(l => ReferenceEquals(l.Tag, package)), "App lookup failure hid an available driver");
        Require(status.Text == L.T("Не проверено", "Not checked", "未检查") && version.Text == installed &&
            version.Tag == null, "A network failure must not claim the app is current");
        Scan(3);
        Require(!pending.Task.IsCompleted && summary.Text == noDrivers, "GitHub blocked the HONOR result");
        Scan(4);
        Require(canceled, "Refresh did not cancel the previous GitHub request");
        pending.SetResult(null);
        Application.DoEvents();
        Require(summary.Text == noDrivers && ReferenceEquals(version.Tag, app) && version.Text == "99.0.0",
            "An app update changed the driver count or a late reply overwrote the newer check");
        Scan(5);
        Require(summary.Text == L.T("HONOR недоступен", "HONOR unavailable", "荣耀服务不可用") &&
            version.Text == installed && version.Tag == null && status.Text == L.T("Актуально", "Up to date", "已是最新版本"),
            "HONOR failure hid the app status or an older published version replaced the installed version");
        Scan(6);
        form.Close();
        Require(onClose.Task.IsCanceled, "Closing the window left the GitHub request running");
        Console.WriteLine("Driver and app checks: no stable release, outage, slow and stale replies, app-only update OK.");
    }

    private static async Task ExerciseFileSave()
    {
        var directory = Directory.CreateTempSubdirectory("HonorPC-tests-");
        try
        {
            var source = Path.Combine(directory.FullName, "source.bin");
            var target = Path.Combine(directory.FullName, "saved.bin");
            await File.WriteAllTextAsync(source, "new");
            await File.WriteAllTextAsync(target, "previous");
            try
            {
                await DriverUpdateService.SaveVerifiedFileAsync(source, target, new CancellationToken(true));
                throw new InvalidOperationException("Cancellation was ignored");
            }
            catch (OperationCanceledException) { }
            Require(await File.ReadAllTextAsync(target) == "previous", "Old driver package lost");
            await DriverUpdateService.SaveVerifiedFileAsync(source, target, CancellationToken.None);
            Require(await File.ReadAllTextAsync(target) == "new" && directory.GetFiles().Length == 2, "Replacement failed");
            Require(DriverUpdateService.IsOfficialHost("UPDATE.PLATFORM.HIHONORCLOUD.COM")
                && !DriverUpdateService.IsOfficialHost("otherhonor.com"), "Misclassified download domain");
            Console.WriteLine("Driver file save: cancellation and replacement OK.");
        }
        finally { directory.Delete(true); }
    }
}
