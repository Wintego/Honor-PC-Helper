using System.Drawing.Drawing2D;
using static HonorPCHelper.L;

namespace HonorPCHelper;

internal sealed partial class ControlCenterForm
{
    private Metric _metric = Metric.Cpu;

    private void Overview()
    {
        var summary = Card(126);
        summary.Paint += (_, e) => DrawSummary(e.Graphics, summary.ClientSize);
        var enable = ApplyButton(summary, T("Включить датчики", "Enable sensors", "启用传感器"),
            -201, 43, 183, () => SampleAsync(true));
        _refresh.Add(() =>
        {
            enable.Visible = _history.LastUpdate != default && !_history.Latest.TaskInstalled;
            summary.Invalidate();
        });

        var quick = Card(111);
        Title(quick, T("Быстрый выбор профиля", "Quick profiles", "快捷配置"));
        ProfileButtons(quick, 52);

        var graph = Card(335);
        Title(graph, T("Мониторинг", "Live readings", "实时监控"), right: 235);
        var period = LabelAt(graph, T("Последние 5 минут", "Last 5 minutes", "最近 5 分钟"),
            -232, 13, 214, 27, 13, false, _theme.Subtle);
        period.TextAlign = ContentAlignment.MiddleRight;
        var metrics = Enum.GetValues<Metric>();
        var buttons = metrics.Select(m => new MetricButton(_theme, m, _history)).ToArray();
        void SelectMetric(Metric metric)
        {
            _metric = metric;
            foreach (var b in buttons)
                b.Active = b.Metric == metric;
            graph.Invalidate(true);
        }
        foreach (var b in buttons)
            b.Click += (_, _) => SelectMetric(b.Metric);
        Row(graph, 54, 74, buttons);
        graph.Paint += (_, e) => DrawChart(e.Graphics, graph.ClientSize);
        var hasSamples = false;
        _refresh.Add(() =>
        {
            if (!hasSamples && _history.LastUpdate != default)
            {
                hasSamples = true;
                if (_history.Latest.Value(_metric) == null)
                    SelectMetric(metrics.FirstOrDefault(m => _history.Latest.Value(m) != null, Metric.Power));
            }
            foreach (var button in buttons)
                button.UpdateName();
            graph.Invalidate(true);
        });
        SelectMetric(_metric);
    }

    private void ProfileButtons(Surface card, int y)
    {
        var buttons = Enum.GetValues<Profile>().Select(profile =>
        {
            var button = new CenterButton(_theme, ProfileService.Name(profile));
            button.Click += async (_, _) => await RunAsync(() => _host.ApplyProfileAsync(profile));
            return button;
        }).ToArray();
        Row(card, y, 40, buttons);
        _refresh.Add(() =>
        {
            var selected = _host.LastProfile;
            foreach (var id in Enum.GetValues<Profile>())
                buttons[(int)id].Selected = selected == id;
        });
    }

    private void DrawSummary(Graphics g, Size size)
    {
        var data = _history.Latest;
        var pct = data.Percent;
        var ring = new Rectangle(U(26), U(23), U(80), U(80));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var track = new Pen(_theme.Border, U(7));
        g.DrawEllipse(track, ring);
        if (pct > 0)
        {
            using var fill = new Pen(_theme.Good, U(7)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(fill, ring, -90, 3.6f * pct.Value);
        }
        _theme.Text(g, pct is null ? "—" : $"{pct}%", ring, 19, _theme.Ink, true, TextFormatFlags.HorizontalCenter);

        var cols = data.TaskInstalled ? 3 : size.Width < U(620) ? 1 : 2;
        var span = (size.Width - U(146) - (data.TaskInstalled ? 0 : U(190))) / cols;
        void Info(int column, string caption, string value, string? detail = null)
        {
            var x = U(132) + span * column;
            var w = span - U(8);
            _theme.Text(g, caption, new(x, U(22), w, U(23)), 13, _theme.Subtle);
            _theme.Text(g, value, new(x, U(46), w, U(31)), 19, _theme.Ink, true);
            if (detail != null)
                _theme.Text(g, detail, new(x, U(80), w, U(23)), 13, _theme.Subtle);
        }

        var watts = data.Watts;
        Info(0, T("Аккумулятор", "Battery", "电池"),
            watts is null ? "—" : watts > 0.05 ? T("Зарядка", "Charging", "正在充电")
                : watts < -0.05 ? T("Разрядка", "Discharging", "正在放电") : T("Без тока", "Idle", "待机"),
            FormatValue(Metric.Power, watts));
        if (cols >= 2)
            Info(1, T("Режим", "Mode", "模式"),
            data.Hunter ? "HUNTER" : data.Performance ? T("Турбо", "Performance", "高性能")
                : data.Sensors?.PerformanceMode == 0 ? T("Умный", "Smart", "智能") : "—",
            data.Hertz is uint rate ? $"{rate} {T("Гц", "Hz", "Hz")}" : "—");
        if (cols == 3)
        {
            var range = data.Sensors is { ChargeStart: int a, ChargeEnd: int b }
                && new ChargeRange(a, b).IsValid ? $"{a}–{b}%" : "—";
            Info(2, T("Лимит заряда", "Charge range", "充电范围"), range,
                range == "—" ? T("Нет показаний", "No readings", "无数据") : T("По данным BIOS", "Reported by BIOS", "来自 BIOS"));
        }
    }

    private static string Caption(Metric metric) => metric switch
    {
        Metric.Cpu => T("Процессор", "CPU", "处理器"),
        Metric.Power => T("Мощность", "Battery power", "电池功率"),
        Metric.Battery => T("Батарея", "Battery temp.", "电池温度"),
        Metric.Fan1 => T("Вентилятор 1", "Fan 1", "风扇 1"),
        _ => T("Вентилятор 2", "Fan 2", "风扇 2")
    };

    private static string FormatValue(Metric metric, double? value) => value is null ? "—" : metric switch
    {
        Metric.Power => $"{value:+0.0;-0.0;0.0} {T("Вт", "W", "瓦")}",
        Metric.Fan1 or Metric.Fan2 => $"{value:0} {T("об/мин", "RPM", "转/分")}",
        _ => $"{value:0} °C"
    };

    private sealed class MetricButton : Button
    {
        private readonly Design _style;
        private readonly History _data;
        internal Metric Metric { get; }
        [System.ComponentModel.DefaultValue(false)]
        internal bool Active { get; set; }

        internal MetricButton(Design style, Metric metric, History data)
        {
            _style = style;
            Metric = metric;
            _data = data;
            DoubleBuffered = true;
            ResizeRedraw = true;
            FlatStyle = FlatStyle.Flat;
            BackColor = style.Surface;
            Cursor = Cursors.Hand;
            UpdateName();
        }

        internal void UpdateName() => AccessibleName = $"{Caption(Metric)} {FormatValue(Metric, _data.Latest.Value(Metric))}";

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = _style;
            var area = ClientRectangle;
            var g = e.Graphics;
            g.Clear(t.Surface);
            Design.Box(g, area, t.Px(8), Active ? t.Selected : t.Canvas, Active ? t.Accent : t.Border);
            var bounds = new Rectangle(t.Px(8), t.Px(8), Width - t.Px(16), t.Px(23));
            var compact = Width < t.Px(131);
            var title = !compact ? Caption(Metric) : Metric switch
            {
                Metric.Fan1 => T("Вент. 1", "Fan 1", "风扇 1"),
                Metric.Fan2 => T("Вент. 2", "Fan 2", "风扇 2"),
                Metric.Battery => T("Батарея", "Battery", "电池"),
                Metric.Power => T("Мощность", "Power", "功率"),
                _ => Caption(Metric)
            };
            t.Text(g, title, bounds, compact ? 12 : 13, Active ? t.Accent : t.Subtle);
            bounds.Y = t.Px(32);
            bounds.Height = t.Px(31);
            var value = _data.Latest.Value(Metric);
            var text = compact && Metric is (Metric.Fan1 or Metric.Fan2) && value != null
                ? $"{value:0} RPM" : FormatValue(Metric, value);
            t.Text(g, text, bounds, compact ? 13 : 17, Active ? t.Accent : t.Ink, true);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(area, -4, -4));
        }
    }

    private void DrawChart(Graphics g, Size size)
    {
        var chart = new Rectangle(U(65), U(154), size.Width - U(90), size.Height - U(197));
        var points = _history.Samples.Select(s => (s.Time, Value: s.Data.Value(_metric))).ToList();
        var values = points.Where(p => p.Value != null).Select(p => p.Value!.Value).ToArray();
        if (values.Length == 0)
        {
            _theme.Text(g, T("Нет показаний этого датчика", "No readings for this sensor", "此传感器暂无数据"),
                chart, 14, _theme.Subtle, false, TextFormatFlags.HorizontalCenter);
            return;
        }
        var quantum = _metric is Metric.Fan1 or Metric.Fan2 ? 250d : 2d;
        var low = values.Min();
        var high = values.Max();
        var step = Math.Max(quantum, Math.Ceiling((high - low) / 3 / quantum) * quantum);
        var min = Math.Floor(low / step) * step;
        if (high <= min + 2 * step)
            min -= step;
        if (_metric != Metric.Power)
            min = Math.Max(0, min);
        var max = min + step * 4;
        using var grid = new Pen(_theme.Border);
        for (var i = 0; i < 5; i++)
        {
            var y = chart.Top + chart.Height * i / 4;
            g.DrawLine(grid, chart.Left, y, chart.Right, y);
            _theme.Text(g, (max - i * (max - min) / 4).ToString("0.##"),
                new(0, y - U(12), chart.Left - U(12), U(24)), 12, _theme.Subtle, false, TextFormatFlags.Right);
            var moment = _history.LastUpdate.ToLocalTime().AddMinutes((i - 4) * 1.25);
            _theme.Text(g, moment.ToString("HH:mm:ss"),
                new(chart.Left + chart.Width * i / 4 - U(34) - (i == 4 ? U(12) : 0), chart.Bottom + U(7), U(68), U(24)),
                12, _theme.Subtle, false, TextFormatFlags.HorizontalCenter);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var line = new Pen(_theme.Accent, U(2)) { LineJoin = LineJoin.Round };
        using var dot = new SolidBrush(_theme.Accent);
        using var area = new LinearGradientBrush(chart, Color.FromArgb(57, _theme.Accent), Color.FromArgb(0, _theme.Accent), 90f);
        var segment = new List<PointF>();
        void Flush()
        {
            if (segment.Count == 0) return;
            var last = segment[^1];
            if (segment.Count > 1)
            {
                g.FillPolygon(area, [.. segment, new PointF(last.X, chart.Bottom), new PointF(segment[0].X, chart.Bottom)]);
                g.DrawLines(line, segment.ToArray());
            }
            var r = U(4);
            g.FillEllipse(dot, last.X - r, last.Y - r, r * 2, r * 2);
            segment.Clear();
        }
        DateTime? previous = null;
        foreach (var (time, value) in points)
        {
            if (value == null || (time - previous)?.TotalSeconds > History.IntervalSeconds * 2)
                Flush();
            if (value != null)
            {
                var x = chart.Right - chart.Width * (_history.LastUpdate - time) / History.Window;
                var y = chart.Bottom - chart.Height * (value.Value - min) / (max - min);
                segment.Add(new((float)x, (float)y));
            }
            previous = time;
        }
        Flush();
    }
}
