using System.Drawing.Drawing2D;

namespace HonorPCHelper;

internal enum CenterPage { Overview, Battery, Profiles, Devices, Keys, Preferences }

internal sealed class Design(bool dark, int dpi) : IDisposable
{
    private readonly Dictionary<(int, bool), Font> _fonts = [];
    internal int Px(int value) => (int)Math.Round(value * dpi / 96d);
    internal Color ColorOf(int light, int night) => Color.FromArgb((dark ? night : light) | unchecked((int)0xff000000));
    internal Color Canvas => ColorOf(0xf4f6fa, 0x161a22);
    internal Color Surface => ColorOf(0xffffff, 0x212733);
    internal Color Rail => ColorOf(0xeef1f7, 0x1b202a);
    internal Color Ink => ColorOf(0x172234, 0xf3f6fc);
    internal Color Subtle => ColorOf(0x53637b, 0xb2bed1);
    internal Color Border => ColorOf(0xd9e0ec, 0x364050);
    internal Color Accent => ColorOf(0x195fd4, 0x89baff);
    internal Color Selected => ColorOf(0xdce9ff, 0x263e62);
    internal Color Good => ColorOf(0x087662, 0x62d8bf);

    internal Font Font(int pixels = 14, bool bold = false)
    {
        if (!_fonts.TryGetValue((pixels, bold), out var font))
        {
            font = new Font(L.T("Segoe UI", "Segoe UI", "Microsoft YaHei UI"), Px(pixels), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            _fonts.Add((pixels, bold), font);
        }
        return font;
    }

    internal void Text(Graphics g, string value, Rectangle bounds, int size, Color color, bool bold = false,
        TextFormatFlags align = TextFormatFlags.Left)
        => TextRenderer.DrawText(g, value, Font(size, bold), bounds, color, align | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

    internal static void Box(Graphics g, Rectangle area, int radius, Color background, Color? border = null)
    {
        if (area.Width <= 2 || area.Height <= 2)
            return;
        area.Width--;
        area.Height--;
        var diameter = Math.Min(2 * radius, Math.Min(area.Width, area.Height));
        using var path = new GraphicsPath();
        path.AddArc(area.Left, area.Top, diameter, diameter, 180, 90);
        path.AddArc(area.Right - diameter, area.Top, diameter, diameter, 270, 90);
        path.AddArc(area.Right - diameter, area.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(area.Left, area.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(background);
        g.FillPath(fill, path);
        if (border is Color edge)
        {
            using var stroke = new Pen(edge);
            g.DrawPath(stroke, path);
        }
    }

    public void Dispose()
    {
        foreach (var font in _fonts.Values)
            font.Dispose();
    }
}

internal class Surface : Panel
{
    protected readonly Design Theme;
    internal Surface(Design design)
    {
        Theme = design;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = design.Canvas;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Design.Box(e.Graphics, ClientRectangle, Theme.Px(12), Theme.Surface, Theme.Border);
        base.OnPaint(e);
    }
}

internal class CenterButton : Button
{
    private readonly Design _theme;
    private readonly bool _primary;
    private readonly CenterPage? _page;
    private bool _over;
    private bool _selected;

    [System.ComponentModel.DefaultValue(false)]
    internal bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    internal CenterButton(Design theme, string text, bool primary = false, CenterPage? page = null)
    {
        _theme = theme;
        _primary = primary;
        _page = page;
        Text = text;
        AccessibleName = text;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = theme.Font(14, primary);
        BackColor = page.HasValue ? theme.Rail : theme.Surface;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { _over = false; base.OnMouseLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = _theme;
        var g = e.Graphics;
        g.Clear(BackColor);
        var hot = Enabled && (_over || Selected);
        var fill = !Enabled ? t.Rail : _primary ? (_over ? Color.FromArgb(23, 78, 173) : Color.FromArgb(27, 99, 215))
            : hot ? t.Selected : BackColor;
        var ink = !Enabled ? t.Subtle : _primary ? Color.White : hot ? t.Accent : t.Ink;
        Design.Box(g, ClientRectangle, t.Px(8), fill, _page.HasValue || _primary ? null : hot ? t.Accent : t.Border);
        var area = ClientRectangle;
        area.Inflate(-t.Px(6), 0);
        if (_page is { } page)
        {
            DrawIcon(g, page, ink);
            area.X = t.Px(46);
            area.Width = Width - area.X - t.Px(5);
        }
        t.Text(g, Text, area, 14, ink, Selected || _primary,
            _page.HasValue ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter);
        if (Focused && ShowFocusCues)
        {
            var focus = ClientRectangle;
            focus.Inflate(-4, -4);
            ControlPaint.DrawFocusRectangle(g, focus, ink, fill);
        }
    }

    private void DrawIcon(Graphics g, CenterPage page, Color color)
    {
        var state = g.Save();
        g.TranslateTransform(_theme.Px(13), (Height - _theme.Px(20)) / 2f);
        g.ScaleTransform(_theme.Px(20) / 20f, _theme.Px(20) / 20f);
        using var pen = new Pen(color, 1.65f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        switch (page)
        {
            case CenterPage.Overview:
                g.DrawRectangle(pen, 1, 1, 7, 7);
                g.DrawRectangle(pen, 12, 1, 7, 7);
                g.DrawRectangle(pen, 1, 12, 7, 7);
                g.DrawRectangle(pen, 12, 12, 7, 7);
                break;
            case CenterPage.Battery:
                g.DrawRectangle(pen, 1, 5, 16, 10);
                g.DrawLine(pen, 19, 8, 19, 12);
                g.DrawLine(pen, 5, 8, 5, 12);
                g.DrawLine(pen, 9, 8, 9, 12);
                break;
            case CenterPage.Profiles:
                g.DrawLines(pen, new Point[] { new(1, 12), new(5, 12), new(8, 3), new(12, 18), new(15, 9), new(19, 9) });
                break;
            case CenterPage.Devices:
                g.DrawRectangle(pen, 1, 3, 18, 12);
                g.DrawLine(pen, 6, 18, 14, 18);
                break;
            case CenterPage.Keys:
                g.DrawRectangle(pen, 1, 4, 18, 12);
                for (int i = 4; i <= 16; i += 4)
                    g.DrawLine(pen, i, 8, i, 9);
                g.DrawLine(pen, 6, 12, 14, 12);
                break;
            case CenterPage.Preferences:
                for (var y = 4; y <= 16; y += 6)
                {
                    var x = y == 10 ? 13 : 6;
                    g.DrawLine(pen, 1, y, x - 2, y);
                    g.DrawEllipse(pen, x - 2, y - 2, 4, 4);
                    g.DrawLine(pen, x + 2, y, 19, y);
                }
                break;
        }
        g.Restore(state);
    }
}
