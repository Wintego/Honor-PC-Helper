using System.Globalization;
using System.Management;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace HonorPCHelper;

internal sealed class DriverManagerForm : Form
{
    private sealed record DriverRow(DriverComponent Component, Label Date, LinkLabel Version);
    // Шрифты общие для всех открытий окна: раньше каждая надпись создавала
    // свой Font, и GDI-объекты копились при каждом открытии списка драйверов.
    private static readonly Font BaseFont = new("Segoe UI", 9F);
    private static readonly Font BoldFont = new("Segoe UI", 9F, FontStyle.Bold);
    private static readonly Font LinkFont = new("Segoe UI", 9F, FontStyle.Underline);
    private static readonly Font LegendFont = new("Segoe UI", 8.5F);
    private static readonly Font LegendBoldFont = new("Segoe UI", 8.5F, FontStyle.Bold);
    private readonly DriverUpdateService _service = new();
    private readonly ApplicationUpdateService _applicationUpdateService = new();
    private readonly Panel _content = new();
    private readonly TableLayoutPanel _biosTable = CreateUpdateTable();
    private readonly TableLayoutPanel _applicationTable = CreateUpdateTable();
    private readonly TableLayoutPanel _driversTable = CreateUpdateTable();
    private readonly Label _updatesLabel = new();
    private readonly Button _refreshButton = new();
    private readonly Button _exportButton = new();
    private readonly Button _importButton = new();
    private readonly TableLayoutPanel _legend = new();
    private readonly ToolTip _toolTip = new();
    private readonly ProgressBar _progress = new();
    private readonly TextBox _serialNumber = new();
    private readonly Button _showSerial = new();
    private readonly bool _dark = IsDarkTheme();
    private readonly Color _eco = Color.FromArgb(0, 184, 148);
    private readonly Color _turbo = Color.FromArgb(255, 45, 45);
    private readonly Color _background;
    private readonly Color _foreground;
    private readonly Color _muted;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DriverQueries _queries;
    private bool _busy;
    private bool _fitted;
    private bool _resourcesDisposed;
    private readonly Dictionary<int, DriverRow> _driverRows = [];
    private readonly LinkLabel _applicationVersion = new();
    private readonly Label _applicationStatus;
    private CancellationTokenSource? _applicationScan;
    private ApplicationUpdate? _requestedApplicationUpdate;

    internal sealed record DriverQueries(
        Func<CancellationToken, Task<IReadOnlyList<DriverComponent>>> Inventory,
        Func<IReadOnlyList<DriverComponent>, CancellationToken, Task<DriverCheckResult>> Catalog,
        Func<CancellationToken, Task<ApplicationUpdateCheck?>> Application,
        Func<string> Serial);

    internal DriverManagerForm(DriverQueries? queries = null)
    {
        _queries = queries ?? new(_service.BuildDeviceListAsync, _service.CheckAsync,
            _applicationUpdateService.CheckAsync, ReadSerialNumber);
        _background = _dark ? Color.FromArgb(28, 28, 28) : Color.White;
        _foreground = _dark ? Color.WhiteSmoke : Color.FromArgb(30, 30, 30);
        _muted = _dark ? Color.FromArgb(135, 135, 135) : Color.Gray;
        Text = L.T("BIOS и обновления драйверов", "BIOS and Driver Updates", "BIOS 和驱动程序更新");
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize = new Size(Math.Min(760, area.Width), Math.Min(460, area.Height));
        Size = new Size(Math.Min(1260, area.Width), Math.Min(800, area.Height));
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowIcon = false;
        Font = BaseFont;
        BackColor = _background;
        ForeColor = _foreground;

        var biosTitle = CreateTitle("BIOS", true);
        var biosPanel = CreatePanel(_biosTable);
        var driversTitle = CreateTitle(L.T("Драйверы и программы", "Drivers and Software", "驱动程序和软件"), false);
        var driversPanel = CreatePanel(_driversTable);
        // The HONOR catalog can add rows after GitHub has already replied.
        // Keep the application row independent of those table rebuilds.
        _applicationStatus = Cell(string.Empty);
        ConfigureApplicationRow();
        driversPanel.Controls.Add(_applicationTable);
        ConfigureLegend();

        _content.Dock = DockStyle.Fill;
        _content.AutoScroll = true;
        _content.BackColor = _background;
        _content.Controls.Add(driversPanel);
        _content.Controls.Add(driversTitle);
        _content.Controls.Add(biosPanel);
        _content.Controls.Add(biosTitle);

        _progress.Dock = DockStyle.Bottom;
        _progress.Height = 3;
        _progress.Style = ProgressBarStyle.Marquee;
        _progress.Visible = false;
        Controls.Add(_content);
        Controls.Add(_progress);
        Controls.Add(_legend);

        _refreshButton.Click += async (_, _) => await ScanAsync();
        Shown += async (_, _) => await ScanAsync();
        FormClosed += (_, _) => _lifetime.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_resourcesDisposed)
        {
            _resourcesDisposed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private Panel CreateTitle(string title, bool includeRefresh)
    {
        // Заголовок раздела драйверов должен вмещать кнопки переноса, а их
        // высота считается от шрифта: при масштабировании интерфейса он
        // растёт, и фиксированные 52 точки обрезали бы подписи.
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            Height = includeRefresh ? 60 : DriversTitleHeight,
            BackColor = _background
        };
        var iconPanel = new Panel
        {
            Size = new Size(46, 46),
            Location = new Point(12, includeRefresh ? 7 : 3),
            BackColor = _background
        };
        iconPanel.Paint += (_, e) => DrawTitleIcon(e.Graphics, iconPanel.ClientRectangle, includeRefresh);
        panel.Controls.Add(iconPanel);
        panel.Controls.Add(new Label
        {
            Text = title,
            Font = BoldFont,
            AutoSize = true,
            Location = new Point(68, includeRefresh ? 20 : 14)
        });
        if (!includeRefresh) return AddTransferButtons(panel);

        _updatesLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _updatesLabel.Font = BoldFont;
        _updatesLabel.AccessibleName = L.T("Проверка драйверов и BIOS", "Driver and BIOS check", "驱动程序和 BIOS 检查");
        _updatesLabel.TextAlign = ContentAlignment.MiddleRight;
        _updatesLabel.Size = new Size(360, 36);
        _updatesLabel.ForeColor = _eco;
        _updatesLabel.AutoEllipsis = false;
        _refreshButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _refreshButton.Text = string.Empty;
        _refreshButton.AccessibleName = L.T("Обновить список", "Refresh list", "刷新列表");
        _refreshButton.TextAlign = ContentAlignment.MiddleCenter;
        _refreshButton.Padding = Padding.Empty;
        _refreshButton.FlatStyle = FlatStyle.Flat;
        _refreshButton.FlatAppearance.BorderSize = 0;
        _refreshButton.BackColor = _dark ? Color.FromArgb(45, 45, 45) : Color.FromArgb(235, 235, 235);
        _refreshButton.ForeColor = _foreground;
        _refreshButton.Size = new Size(52, 46);
        _refreshButton.Paint += (_, e) => DrawRefreshIcon(e.Graphics, _refreshButton.ClientRectangle,
            _refreshButton.Enabled ? _foreground : _muted);
        _toolTip.SetToolTip(_refreshButton, L.T("Обновить список", "Refresh list", "刷新列表"));
        panel.Controls.Add(_updatesLabel);
        panel.Controls.Add(_refreshButton);
        void Align()
        {
            _refreshButton.Location = new Point(panel.ClientSize.Width - _refreshButton.Width - 12, 4);
            _updatesLabel.Location = new Point(_refreshButton.Left - _updatesLabel.Width - 10, 9);
        }
        panel.Resize += (_, _) => Align();
        Align();
        return panel;
    }

    /// <summary>
    /// Кнопки переноса драйверов живут в заголовке раздела «Драйверы и
    /// программы»: они относятся ко всему списку, а не к отдельной строке.
    /// </summary>
    private Panel AddTransferButtons(Panel panel)
    {
        // Подписи короткие: раздел уже называется «Драйверы и программы»,
        // а подробность уходит в подсказку.
        var export = L.T("Экспорт", "Export", "导出");
        var import = L.T("Импорт", "Import", "导入");
        // Одинаковая ширина по самой длинной подписи: пара кнопок разного
        // размера в заголовке смотрится неряшливо, а длина подписи зависит
        // и от языка, и от масштаба интерфейса.
        var size = new Size(
            Math.Max(TransferButtonWidth(export), TransferButtonWidth(import)),
            TransferButtonHeight);
        ConfigureTransferButton(_exportButton, export, size,
            L.T("Сохранить все сторонние драйверы системы в один архив.",
                "Save every third-party driver installed in the system to a single archive.",
                "将系统中安装的所有第三方驱动程序保存到一个存档中。"));
        ConfigureTransferButton(_importButton, import, size,
            L.T("Установить драйверы из архива или файла INF.",
                "Install drivers from an archive or an INF file.",
                "从存档或 INF 文件安装驱动程序。"));
        _exportButton.Click += async (_, _) => await ExportDriversAsync();
        _importButton.Click += async (_, _) => await ImportDriversAsync();
        panel.Controls.Add(_exportButton);
        panel.Controls.Add(_importButton);
        void Align()
        {
            var top = Math.Max(0, (panel.ClientSize.Height - _importButton.Height) / 2);
            _importButton.Location = new Point(panel.ClientSize.Width - _importButton.Width - 14, top);
            _exportButton.Location = new Point(_importButton.Left - _exportButton.Width - 8, top);
        }
        panel.Resize += (_, _) => Align();
        Align();
        return panel;
    }

    private static int DriversTitleHeight => Math.Max(52, TransferButtonHeight + 14);

    private static int TransferButtonHeight => Math.Max(28, BaseFont.Height + 12);

    private static int TransferButtonWidth(string text)
        => TextRenderer.MeasureText(text, BaseFont).Width + BaseFont.Height;

    private void ConfigureTransferButton(Button button, string text, Size size, string hint)
    {
        button.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        button.Text = text;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = _dark ? Color.FromArgb(45, 45, 45) : Color.FromArgb(235, 235, 235);
        button.FlatAppearance.MouseOverBackColor = _dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(222, 222, 222);
        button.FlatAppearance.MouseDownBackColor = _dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(208, 208, 208);
        button.ForeColor = _foreground;
        button.UseVisualStyleBackColor = false;
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.Padding = Padding.Empty;
        button.Margin = Padding.Empty;
        button.Size = size;
        _toolTip.SetToolTip(button, hint);
    }

    private async Task ExportDriversAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Title = L.T("Экспорт драйверов", "Export drivers", "导出驱动程序"),
            FileName = $"{ReadModel()}-drivers-{DateTime.Now:yyyy-MM-dd}.zip",
            Filter = $"{L.T("Архив драйверов", "Driver archive", "驱动程序存档")} (*.zip)|*.zip",
            AddExtension = true,
            DefaultExt = "zip",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var archivePath = dialog.FileName;
        await RunTransferAsync(
            L.T("Экспорт драйверов…", "Exporting drivers…", "正在导出驱动程序…"),
            token => DriverTransferService.ExportAsync(archivePath, token),
            result => L.T(
                $"Сохранено пакетов драйверов: {result.PackageCount}.\n{archivePath}",
                $"Driver packages saved: {result.PackageCount}.\n{archivePath}",
                $"已保存驱动程序包：{result.PackageCount}。\n{archivePath}"),
            refreshAfterwards: false);
    }

    private async Task ImportDriversAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = L.T("Импорт драйверов", "Import drivers", "导入驱动程序"),
            Filter = $"{L.T("Драйверы", "Drivers", "驱动程序")} (*.zip;*.inf)|*.zip;*.inf|"
                + $"{L.T("Все файлы", "All files", "所有文件")} (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var sourcePath = dialog.FileName;
        await RunTransferAsync(
            L.T("Импорт драйверов…", "Importing drivers…", "正在导入驱动程序…"),
            token => DriverTransferService.ImportAsync(sourcePath, token),
            result => L.T(
                $"Установлено пакетов драйверов: {result.PackageCount}.",
                $"Driver packages installed: {result.PackageCount}.",
                $"已安装驱动程序包：{result.PackageCount}。")
                + (result.RebootRequired
                    ? L.T("\nДля завершения установки нужна перезагрузка.",
                        "\nA restart is required to finish the installation.",
                        "\n需要重新启动以完成安装。")
                    : string.Empty),
            refreshAfterwards: true);
    }

    private async Task RunTransferAsync(
        string busyText,
        Func<CancellationToken, Task<DriverTransferResult>> operation,
        Func<DriverTransferResult, string> describe,
        bool refreshAfterwards)
    {
        var previousText = _updatesLabel.Text;
        var previousColor = _updatesLabel.ForeColor;
        if (_busy)
            return;
        SetBusy(true);
        _updatesLabel.Text = busyText;
        _updatesLabel.ForeColor = _eco;
        _progress.Visible = true;
        var succeeded = false;
        try
        {
            var result = await operation(_lifetime.Token);
            if (IsDisposed)
                return;
            succeeded = result.Succeeded;
            MessageBox.Show(this,
                result.Succeeded
                    ? describe(result)
                    : result.Error ?? L.T("Не удалось перенести драйверы.",
                        "The drivers could not be transferred.", "无法传输驱动程序。"),
                Text, MessageBoxButtons.OK,
                result.Succeeded ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            AppLog.Error("Driver transfer failed", exception);
            if (!IsDisposed)
                MessageBox.Show(this, exception.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!IsDisposed)
            {
                _progress.Visible = false;
                _updatesLabel.Text = previousText;
                _updatesLabel.ForeColor = previousColor;
                SetBusy(false);
            }
        }

        // Установленные версии изменились, поэтому список пересобирается
        // заново — иначе он показывал бы то, что было до импорта.
        if (succeeded && refreshAfterwards && !IsDisposed)
            await ScanAsync();
    }

    private Panel CreatePanel(TableLayoutPanel table)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(14, 4, 14, 12),
            BackColor = _background
        };
        table.BackColor = _background;
        table.ForeColor = _foreground;
        panel.Controls.Add(table);
        return panel;
    }

    private void ConfigureLegend()
    {
        _legend.Dock = DockStyle.Bottom;
        var legendRowHeight = Math.Max(50, Font.Height + 24);
        _legend.Height = legendRowHeight * 2 + 28;
        _legend.Padding = new Padding(14, 8, 14, 14);
        _legend.ColumnCount = 4;
        _legend.RowCount = 2;
        _legend.BackColor = _background;
        _legend.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16));
        _legend.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        _legend.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        _legend.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        _legend.RowStyles.Add(new RowStyle(SizeType.Absolute, legendRowHeight));
        _legend.RowStyles.Add(new RowStyle(SizeType.Absolute, legendRowHeight));
        _legend.Controls.Add(LegendLabel(L.T("Серийный номер", "Serial", "序列号"), true), 0, 0);
        _serialNumber.PlaceholderText = L.T("Скрыт", "Hidden", "已隐藏");
        _serialNumber.AccessibleName = L.T("Серийный номер", "Serial number", "序列号");
        _serialNumber.ReadOnly = true;
        _serialNumber.Dock = DockStyle.Fill;
        _serialNumber.BorderStyle = BorderStyle.FixedSingle;
        _serialNumber.BackColor = _background;
        _serialNumber.ForeColor = _foreground;
        _serialNumber.Margin = new Padding(4);
        _legend.Controls.Add(_serialNumber, 1, 0);
        _showSerial.Text = L.T("Показать", "Show", "显示");
        _showSerial.FlatStyle = FlatStyle.Flat;
        _showSerial.AutoSize = true;
        _showSerial.Anchor = AnchorStyles.Left;
        _showSerial.Click += async (_, _) =>
        {
            if (_serialNumber.TextLength != 0)
            {
                _serialNumber.Text = string.Empty;
                _showSerial.Text = L.T("Показать", "Show", "显示");
                return;
            }
            _showSerial.Enabled = false;
            await LoadSerialNumberAsync();
            if (!IsDisposed)
            {
                _showSerial.Text = L.T("Скрыть", "Hide", "隐藏");
                _showSerial.Enabled = true;
            }
        };
        _legend.Controls.Add(_showSerial, 2, 0);
        _legend.Controls.Add(LegendLabel(L.T("Легенда", "Legend", "图例"), true), 0, 1);
        _legend.Controls.Add(LegendLabel(L.T("Версия не проверена", "Version not verified", "未验证版本"), false, _muted), 1, 1);
        _legend.Controls.Add(LegendLabel(L.T("Актуально", "Updated", "已更新"), false, _eco), 2, 1);
        _legend.Controls.Add(LegendLabel(L.T("Доступно обновление", "Update Available", "有可用更新"), false, _turbo), 3, 1);
    }

    private Label LegendLabel(string text, bool bold, Color? backColor = null) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = bold ? LegendBoldFont : LegendFont,
        BackColor = backColor ?? _background,
        ForeColor = backColor is null ? _foreground : Color.White,
        Padding = new Padding(5, 0, 5, 0),
        Margin = new Padding(4)
    };

    private async Task ScanAsync()
    {
        if (_busy || IsDisposed)
            return;
        var cancellation = _lifetime.Token;
        SetBusy(true);
        _updatesLabel.Text = L.T("Проверка драйверов и BIOS…", "Checking drivers and BIOS…", "正在检查驱动程序和 BIOS…");
        _updatesLabel.ForeColor = _eco;
        try
        {
            _applicationScan?.Cancel();
            ShowApplicationVersion(null, checking: true);
            // Re-enumerate on every refresh, including after a driver import.
            // Neither the local inventory nor a failed network request is cached.
            IReadOnlyList<DriverComponent> components = [];
            var haveInventory = false;
            try
            {
                components = await _queries.Inventory(cancellation);
                haveInventory = true;
            }
            catch (Exception ex) when (!cancellation.IsCancellationRequested)
            {
                AppLog.Error("Driver device inventory failed", ex);
            }
            cancellation.ThrowIfCancellationRequested();
            RenderRows(components, []);
            if (_requestedApplicationUpdate != null)
            {
                _updatesLabel.Text = L.T("Драйверы не проверялись", "Drivers not checked", "未检查驱动程序");
                _updatesLabel.ForeColor = _muted;
                return;
            }

            // A slow GitHub request must not keep the HONOR results or refresh button waiting.
            _ = RefreshApplicationAsync(cancellation);
            DriverCheckResult? drivers = null;
            if (haveInventory)
            {
                try
                {
                    drivers = await Task.Run(() => _queries.Catalog(components, cancellation), cancellation);
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested)
                {
                    AppLog.Error("HONOR catalog unavailable", ex);
                }
            }
            cancellation.ThrowIfCancellationRequested();

            var updates = drivers?.Updates ?? [];
            if (drivers != null && drivers.Components.Any(c => c.Id > 0 && c.Id is not 87 and not 88
                && !_driverRows.ContainsKey(c.Id)))
                RenderRows(drivers.Components, updates);
            ApplyDriverUpdates(updates);

            var count = updates.Count(u => u.IsUpdate && _driverRows.ContainsKey(u.Component.Id));
            var complete = drivers is { IsComplete: true };
            _updatesLabel.Text = !haveInventory ? L.T("Нет списка устройств", "No device list", "无法获取设备列表")
                : !complete && count == 0 ? L.T("HONOR недоступен", "HONOR unavailable", "荣耀服务不可用")
                : !complete ? L.T($"Неполная проверка · найдено {count}", $"Partial scan · {count} found", $"检查未完成 · 已找到 {count} 个更新")
                : count > 0 ? L.T($"Обновления драйверов и BIOS ({count})", $"Driver and BIOS updates · {count}", $"驱动程序和 BIOS 更新 · {count}")
                : L.T("Обновлений драйверов и BIOS не найдено", "No driver or BIOS updates found", "未发现驱动程序或 BIOS 更新");
            _updatesLabel.ForeColor = count > 0 ? _turbo : complete ? _eco : _muted;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            AppLog.Error("Driver update check failed", ex);
            if (!IsDisposed)
            {
                _updatesLabel.Text = L.T("Ошибка проверки", "Check failed", "检查失败");
                _updatesLabel.ForeColor = _turbo;
            }
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private async Task RefreshApplicationAsync(CancellationToken cancellation)
    {
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _applicationScan = scan;
        try
        {
            var check = await _queries.Application(scan.Token);
            if (scan.IsCancellationRequested) return;
            ApplicationUpdateWatcher.Publish(check);
            ShowApplicationVersion(check);
        }
        catch (Exception ex)
        {
            if (scan.IsCancellationRequested) return;
            AppLog.Error("Application update check failed", ex);
            ShowApplicationVersion(null);
        }
        finally
        {
            if (_applicationScan == scan)
                _applicationScan = null;
        }
    }

    private async Task LoadSerialNumberAsync()
    {
        try
        {
            var serialNumber = await Task.Run(_queries.Serial, _lifetime.Token);
            if (!IsDisposed)
                _serialNumber.Text = serialNumber;
        }
        catch (Exception exception)
        {
            AppLog.Error("BIOS serial number lookup failed", exception);
            if (!IsDisposed)
                _serialNumber.Text = "—";
        }
    }

    private void RenderRows(IReadOnlyList<DriverComponent> components, IReadOnlyList<DriverUpdate> updates)
    {
        SuspendLayout();
        try
        {
            ClearTable(_biosTable);
            ClearTable(_driversTable);
            _driverRows.Clear();
            var updatesById = updates.GroupBy(update => update.Component.Id)
                .ToDictionary(group => group.Key, group => group.First());
            var bios = components.FirstOrDefault(component => component.Id == 23);
            if (bios is not null) AddRow(_biosTable, bios, updatesById.GetValueOrDefault(23));
            foreach (var component in components
                         .Where(c => c.Id > 0 && c.Id != 23 && c.Id is not 87 and not 88)
                         .OrderBy(Category).ThenBy(c => c.DisplayName))
                AddRow(_driversTable, component, updatesById.GetValueOrDefault(component.Id));
            Text = $"{L.T("BIOS и обновления драйверов", "BIOS and Driver Updates", "BIOS 和驱动程序更新")}: {ReadModel()} {bios?.CurrentVersion}";
            if (!_fitted)
            {
                FitWindowToRows();
                _fitted = true;
            }
        }
        finally { ResumeLayout(true); }
    }

    private void AddRow(TableLayoutPanel table, DriverComponent component, DriverUpdate? update)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, Math.Max(40, Font.Height + 16)));
        table.Controls.Add(Cell(Category(component)), 0, row);
        // Название строки берётся только из локальных данных об устройстве:
        // после проверки обновлений оно не меняется, поэтому список остаётся
        // тем же самым, а проверка лишь дополняет строки состоянием версий.
        var title = Cell(RowTitle(component));
        var date = Cell(FormatDate(update?.ReleaseDate));
        table.Controls.Add(title, 1, row);
        table.Controls.Add(date, 2, row);
        var version = new LinkLabel
        {
            Text = DisplayVersion(update, component),
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(2, 3, 3, 2),
            Font = LinkFont,
            LinkColor = update == null || component.CurrentVersion == "0"
                ? _muted
                : update?.IsUpdate == true ? _turbo : _eco,
            ActiveLinkColor = update == null || component.CurrentVersion == "0"
                ? _muted
                : update?.IsUpdate == true ? _turbo : _eco,
            Cursor = update is null ? Cursors.Default : Cursors.Hand,
            LinkBehavior = update is null ? LinkBehavior.NeverUnderline : LinkBehavior.AlwaysUnderline
        };
        version.Tag = update;
        if (update is not null)
            _toolTip.SetToolTip(version, L.T(
                $"Нажмите, чтобы скачать драйвер версии {update.Version}.",
                $"Click to download driver version {update.Version}.",
                $"点击下载驱动程序版本 {update.Version}。"));
        version.LinkClicked += async (_, _) =>
        {
            if (version.Tag is DriverUpdate driverUpdate)
                await DownloadDriverAsync(driverUpdate, version);
        };
        table.Controls.Add(version, 4, row);
        _driverRows[component.Id] = new DriverRow(component, date, version);
    }

    /// <summary>
    /// Обновление, запрошенное из меню трея. Строка приложения появляется
    /// только после первой отрисовки списка, поэтому запрос либо выполняется
    /// сразу, либо ждёт её.
    /// </summary>
    internal void RequestApplicationUpdate(ApplicationUpdate update)
    {
        if (!_applicationVersion.Enabled)
            return;
        _requestedApplicationUpdate = update;
        if (!_busy)
            StartRequestedApplicationUpdate();
    }

    private void StartRequestedApplicationUpdate()
    {
        if (_busy)
            return;
        var update = _requestedApplicationUpdate;
        _requestedApplicationUpdate = null;
        // Отключённая ссылка означает, что загрузка уже идёт.
        if (update is null || IsDisposed || !_applicationVersion.Enabled)
            return;
        _applicationScan?.Cancel();
        ShowApplicationVersion(new ApplicationUpdateCheck(update.Version, update));
        _ = DownloadApplicationUpdateAsync(update, _applicationVersion);
    }

    private void ConfigureApplicationRow()
    {
        _applicationTable.BackColor = _background;
        _applicationTable.ForeColor = _foreground;
        _applicationTable.RowCount = 1;
        _applicationTable.RowStyles.Add(new RowStyle(SizeType.Absolute, Math.Max(40, Font.Height + 16)));
        _applicationTable.Controls.Add(Cell(L.T("Программа", "Software", "软件")), 0, 0);
        _applicationTable.Controls.Add(Cell("Honor PC Helper"), 1, 0);
        _applicationTable.Controls.Add(_applicationStatus, 2, 0);
        _applicationStatus.AccessibleName = L.T("Обновление программы", "App update", "应用更新");
        _applicationVersion.AccessibleName = L.T("Версия программы", "App version", "应用版本");
        _applicationVersion.Dock = DockStyle.Fill;
        _applicationVersion.AutoEllipsis = true;
        _applicationVersion.TextAlign = ContentAlignment.MiddleLeft;
        _applicationVersion.Padding = new Padding(2, 3, 3, 2);
        _applicationVersion.Font = LinkFont;
        _applicationVersion.LinkClicked += async (_, _) =>
        {
            if (_applicationVersion.Tag is ApplicationUpdate update)
                await DownloadApplicationUpdateAsync(update, _applicationVersion);
        };
        _applicationTable.Controls.Add(_applicationVersion, 4, 0);
    }

    private void ShowApplicationVersion(ApplicationUpdateCheck? check, bool checking = false)
    {
        var installed = _applicationUpdateService.CurrentVersion.ToString(3);
        var update = check?.Update;
        var verified = check?.LatestVersion != null;
        var (status, hint) = check switch
        {
            null when checking => (L.T("Проверка…", "Checking…", "正在检查…"), string.Empty),
            null => (L.T("Не проверено", "Not checked", "未检查"),
                L.T("Не удалось проверить версию программы на GitHub.",
                    "Could not check the app version on GitHub.", "无法在 GitHub 上检查应用版本。")),
            { LatestVersion: null } => (L.T("Нет стабильного релиза", "No stable release", "暂无正式版"),
                L.T("GitHub не вернул стабильный релиз. Показана установленная версия.",
                    "No stable release was found on GitHub. Showing the installed version.", "GitHub 暂无正式版，显示已安装的版本。")),
            { Update: { } available } => (L.T("Доступно обновление", "Update available", "有可用更新"),
                L.T($"Установлено {installed}. Нажмите, чтобы обновить Honor PC Helper до {available.Version}.",
                    $"Installed {installed}. Click to update Honor PC Helper to {available.Version}.",
                    $"已安装 {installed}。点击将 Honor PC Helper 更新至 {available.Version}。")),
            _ => (L.T("Актуально", "Up to date", "已是最新版本"),
                L.T($"Установлено {installed}. Стабильная версия на GitHub {check.LatestVersion}.",
                    $"Installed {installed}. Stable version on GitHub {check.LatestVersion}.",
                    $"已安装 {installed}。GitHub 正式版为 {check.LatestVersion}。"))
        };
        _applicationStatus.Text = status;
        _applicationStatus.AccessibleDescription = hint;
        _applicationVersion.Text = update?.Version.ToString(3) ?? installed;
        _applicationVersion.LinkColor = !verified ? _muted : update == null ? _eco : _turbo;
        _applicationVersion.ActiveLinkColor = _applicationVersion.LinkColor;
        _applicationVersion.Cursor = update == null ? Cursors.Default : Cursors.Hand;
        _applicationVersion.LinkBehavior = update == null ? LinkBehavior.NeverUnderline : LinkBehavior.AlwaysUnderline;
        _applicationVersion.Tag = update;
        _toolTip.SetToolTip(_applicationStatus, hint);
        _toolTip.SetToolTip(_applicationVersion, hint);
    }

    private void ApplyDriverUpdates(IReadOnlyList<DriverUpdate> updates)
    {
        _biosTable.SuspendLayout();
        _driversTable.SuspendLayout();
        try
        {
            foreach (var update in updates)
            {
                if (!_driverRows.TryGetValue(update.Component.Id, out var row)) continue;
                row.Date.Text = FormatDate(update.ReleaseDate);
                row.Version.Text = DisplayVersion(update, row.Component);
                row.Version.LinkColor = row.Component.CurrentVersion == "0"
                    ? _muted
                    : update.IsUpdate ? _turbo : _eco;
                row.Version.ActiveLinkColor = row.Version.LinkColor;
                row.Version.Cursor = Cursors.Hand;
                row.Version.LinkBehavior = LinkBehavior.AlwaysUnderline;
                row.Version.Tag = update;
                var installedVersion = row.Component.CurrentVersion == "0" ? "—" : row.Component.CurrentVersion;
                _toolTip.SetToolTip(row.Version,
                    L.T($"Доступно: {update.Version}\nУстановлено: {installedVersion}",
                        $"Available: {update.Version}\nInstalled: {installedVersion}",
                        $"可用版本：{update.Version}\n已安装：{installedVersion}"));
            }
        }
        finally
        {
            _driversTable.ResumeLayout(true);
            _biosTable.ResumeLayout(true);
        }
    }

    private Task DownloadApplicationUpdateAsync(ApplicationUpdate update, LinkLabel link) =>
        DownloadAsync(link, L.T("Установка…", "Installing…", "正在安装…"),
            (progress, token) => _applicationUpdateService.DownloadAndRestartAsync(update, progress, token));

    private Task DownloadDriverAsync(DriverUpdate update, LinkLabel link) =>
        DownloadAsync(link, L.T("Проверка файла…", "Verifying file…", "正在验证文件…"),
            (progress, token) => _service.DownloadAsync(update, progress, token));

    private async Task DownloadAsync(LinkLabel link, string finalStep,
        Func<IProgress<int>, CancellationToken, Task> download)
    {
        if (_busy || IsDisposed || link.IsDisposed)
            return;
        SetBusy(true);
        var versionText = link.Text;
        link.Enabled = false;
        link.Text = L.T("Загрузка… 0%", "Downloading… 0%", "正在下载… 0%");
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Value = 0;
        var active = true;
        try
        {
            await download(new Progress<int>(percent =>
            {
                if (!active || IsDisposed || link.IsDisposed)
                    return;
                _progress.Value = Math.Clamp(percent, 0, 100);
                link.Text = percent < 100
                    ? L.T($"Загрузка… {percent}%", $"Downloading… {percent}%", $"正在下载… {percent}%")
                    : finalStep;
            }), _lifetime.Token);
        }
        catch (OperationCanceledException) when (IsDisposed || _lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException ex) when (ex.InnerException is not TimeoutException) { }
        catch (Exception ex)
        {
            AppLog.Error("Update download failed", ex);
            if (!IsDisposed)
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            active = false;
            if (!IsDisposed)
            {
                _progress.Style = ProgressBarStyle.Marquee;
                link.Text = versionText;
                link.Enabled = true;
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _refreshButton.Enabled = _importButton.Enabled = _exportButton.Enabled = !busy;
        _progress.Visible = busy;
        if (!busy && _requestedApplicationUpdate != null && IsHandleCreated)
            BeginInvoke(StartRequestedApplicationUpdate);
    }

    private void DrawTitleIcon(Graphics graphics, Rectangle bounds, bool bios)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(_foreground, Math.Max(2F, bounds.Width / 18F))
        {
            StartCap = LineCap.Square,
            EndCap = LineCap.Square
        };
        var size = Math.Min(bounds.Width, bounds.Height);
        var left = bounds.Left + (bounds.Width - size) / 2F;
        var top = bounds.Top + (bounds.Height - size) / 2F;

        if (bios)
        {
            var body = new RectangleF(left + size * .28F, top + size * .28F, size * .44F, size * .44F);
            graphics.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
            graphics.DrawRectangle(pen, left + size * .4F, top + size * .4F, size * .2F, size * .2F);
            for (var index = 0; index < 3; index++)
            {
                var offset = size * (.34F + index * .16F);
                graphics.DrawLine(pen, left + offset, top + size * .14F, left + offset, body.Top);
                graphics.DrawLine(pen, left + offset, body.Bottom, left + offset, top + size * .86F);
                graphics.DrawLine(pen, left + size * .14F, top + offset, body.Left, top + offset);
                graphics.DrawLine(pen, body.Right, top + offset, left + size * .86F, top + offset);
            }
            return;
        }

        var outer = new RectangleF(left + size * .2F, top + size * .2F, size * .6F, size * .6F);
        var inner = new RectangleF(left + size * .34F, top + size * .34F, size * .32F, size * .32F);
        graphics.DrawRectangle(pen, outer.X, outer.Y, outer.Width, outer.Height);
        graphics.DrawRectangle(pen, inner.X, inner.Y, inner.Width, inner.Height);
    }

    private static void DrawRefreshIcon(Graphics graphics, Rectangle bounds, Color color)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var size = Math.Min(bounds.Width, bounds.Height) * .48F;
        var left = bounds.Left + (bounds.Width - size) / 2F;
        var top = bounds.Top + (bounds.Height - size) / 2F;
        using var pen = new Pen(color, Math.Max(2F, size / 9F))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawArc(pen, left, top, size, size, 35, 285);
        var tip = new PointF(left + size * .96F, top + size * .4F);
        graphics.DrawLine(pen, tip, new PointF(left + size * .72F, top + size * .27F));
        graphics.DrawLine(pen, tip, new PointF(left + size * .82F, top + size * .64F));
    }

    private Label Cell(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = _foreground,
        Padding = new Padding(5, 3, 3, 2),
        Margin = Padding.Empty
    };

    private static TableLayoutPanel CreateUpdateTable()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 5,
            RowCount = 0,
            Margin = Padding.Empty
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        return table;
    }

    private void FitWindowToRows()
    {
        var desiredClientHeight = _biosTable.PreferredSize.Height + _driversTable.PreferredSize.Height + _applicationTable.PreferredSize.Height
            + 60 + DriversTitleHeight + _legend.Height + _progress.Height + 34;
        var area = Screen.FromControl(this).WorkingArea;
        var chrome = Height - ClientSize.Height;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Math.Max(680, desiredClientHeight) + chrome, area.Height));
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
    }

    private static void ClearTable(TableLayoutPanel table)
    {
        while (table.Controls.Count > 0) table.Controls[0].Dispose();
        table.RowCount = 0;
        table.RowStyles.Clear();
    }

    private static string Category(DriverComponent component) => component.Id switch
    {
        1 or 2 or 4 or 6 or 12 or 55 or 56 or 65 or 73 or 74 => L.T("Чипсет", "Chipset", "芯片组"),
        3 or 87 => L.T("Графика", "Graphics", "显卡"),
        14 => L.T("Аудио", "Audio", "音频"),
        15 => L.T("Сеть", "Networking", "网络"),
        16 => "Bluetooth",
        18 => L.T("Сканер отпечатка", "Fingerprint", "指纹识别"),
        41 => L.T("Монитор", "Monitor", "显示器"),
        52 => "NFC",
        // Windows Studio Effects processes the camera image; under "Graphics" the
        // row read as a display driver.
        76 or 78 => L.T("Камера", "Camera", "摄像头"),
        88 => L.T("Программы и утилиты", "Software and utilities", "软件和实用工具"),
        23 => "BIOS",
        _ => component.DisplayName
    };

    private static string RowTitle(DriverComponent component)
        => string.IsNullOrWhiteSpace(component.DeviceName)
            ? ComponentTitle(component)
            : component.DeviceName;

    private static string ComponentTitle(DriverComponent component) => component.Id switch
    {
        1 => L.T("Чипсет", "Chipset", "芯片组"),
        2 => "Intel Management Engine",
        3 => L.T("Графика", "Graphics", "显卡"),
        4 => "Serial IO",
        6 => L.T("Платформенная служба", "Platform framework", "平台框架"),
        12 => L.T("Сторожевой таймер", "Watchdog", "看门狗"),
        14 => L.T("Аудио", "Audio", "音频"),
        15 => "Wi-Fi",
        16 => "Bluetooth",
        18 => L.T("Сканер отпечатка", "Fingerprint", "指纹识别"),
        23 => "BIOS",
        41 => L.T("Монитор", "Monitor", "显示器"),
        52 => "NFC",
        55 => "Intel PPM",
        56 => "Intel TXT",
        65 => "Intel Smart Sound",
        73 => "Intel PMT",
        74 => "Intel NPU",
        76 => L.T("Камера", "Camera", "摄像头"),
        78 => "Windows Studio Effects",
        87 => L.T("Виртуальный дисплей", "Virtual Display", "虚拟显示器"),
        88 => L.T("Виртуальное HID-устройство", "Virtual HID", "虚拟 HID 设备"),
        _ => component.DisplayName
    };

    private static string FormatDate(string? value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date.ToString("d", CultureInfo.CurrentCulture)
            : string.Empty;

    private static string DisplayVersion(DriverUpdate? update, DriverComponent component)
        => update is null || !update.IsUpdate && component.CurrentVersion != "0"
            ? component.CurrentVersion == "0" ? "—" : component.CurrentVersion
            : update.Version;

    private static string ReadModel() => Convert.ToString(Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", "HONOR")) ?? "HONOR";

    private static string ReadSerialNumber()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BIOS");
            using var results = searcher.Get();
            return results.Cast<ManagementObject>().Select(i => Convert.ToString(i["SerialNumber"]))
                .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "—";
        }
        catch { return "—"; }
    }

    private static bool IsDarkTheme() => Convert.ToInt32(Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1)) == 0;
}
