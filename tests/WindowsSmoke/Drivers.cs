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
        Console.WriteLine("Driver window: refresh, scroll, hidden serial, service isolation and cancellation OK.");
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
