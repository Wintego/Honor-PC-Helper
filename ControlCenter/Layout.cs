using static HonorPCHelper.L;

namespace HonorPCHelper;

internal sealed partial class ControlCenterForm
{
    // Negative offsets anchor an edge to the right or the bottom. Keep the
    // native controls while the window is resized, including uncommitted edits.
    private void Place(Control parent, Control child, int x, int y, int w, int h)
    {
        void Arrange(object? sender, EventArgs args)
        {
            var left = x < 0 ? parent.ClientSize.Width + U(x) : U(x);
            var top = y < 0 ? parent.ClientSize.Height + U(y) : U(y);
            var width = w <= 0 ? parent.ClientSize.Width + U(w) - left : U(w);
            child.SetBounds(left, top, Math.Max(1, width), U(h));
        }
        parent.Controls.Add(child);
        parent.Resize += Arrange;
        child.Disposed += (_, _) => parent.Resize -= Arrange;
        Arrange(null, EventArgs.Empty);
    }

    private void Row(Control parent, int y, int height, Control[] cells, int inset = 18, int gap = 10)
    {
        void Arrange(object? sender, EventArgs args)
        {
            var space = parent.ClientSize.Width - U(inset) * 2 + U(gap);
            for (var i = 0; i < cells.Length; i++)
            {
                var start = i * space / cells.Length;
                var end = (i + 1) * space / cells.Length;
                cells[i].SetBounds(U(inset) + start, U(y), Math.Max(1, end - start - U(gap)), U(height));
            }
        }
        parent.Controls.AddRange(cells);
        parent.Resize += Arrange;
        cells[0].Disposed += (_, _) => parent.Resize -= Arrange;
        Arrange(null, EventArgs.Empty);
    }

    private Surface Card(int height)
    {
        var card = new Surface(_theme);
        Place(_page, card, 0, _nextY, 0, height);
        _nextY += height + 14;
        return card;
    }

    private Label LabelAt(Control parent, string text, int x, int y, int w, int h = 26,
        int size = 14, bool bold = false, Color? ink = null)
    {
        var label = new Label
        {
            Text = text,
            UseMnemonic = false,
            AutoEllipsis = true,
            BackColor = parent is Surface ? _theme.Surface : parent.BackColor,
            ForeColor = ink ?? _theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = _theme.Font(size, bold)
        };
        Place(parent, label, x, y, w, h);
        return label;
    }

    private void Title(Surface card, string title, string? caption = null, int right = 18)
    {
        LabelAt(card, title, 18, 12, -right, 28, 17, true);
        if (caption != null)
            LabelAt(card, caption, 18, 40, -right, 26, 13, false, _theme.Subtle);
    }

    private CenterButton ButtonAt(Control parent, string text, int x, int y, int width, Action action,
        bool primary = false)
    {
        var button = new CenterButton(_theme, text, primary);
        Place(parent, button, x, y, width, 38);
        button.Click += (_, _) => action();
        return button;
    }

    private CenterButton ApplyButton(Control parent, string text, int x, int y, int width,
        Func<Task> action, bool primary = true)
        => ButtonAt(parent, text, x, y, width, async () => await RunAsync(action), primary);

    private CenterButton SaveButton(Control parent, int y, Action action)
        => ApplyButton(parent, T("Сохранить", "Save", "保存"), -158, y, 140,
            () => { action(); return Task.CompletedTask; });

    private CheckBox Check(Control parent, string caption, bool value, int x, int y, int w)
    {
        var control = new CheckBox
        {
            Text = caption, Checked = value, Font = _theme.Font(), ForeColor = _theme.Ink,
            BackColor = _theme.Surface, Cursor = Cursors.Hand, UseMnemonic = false, AutoEllipsis = true
        };
        Place(parent, control, x, y, w, 32);
        return control;
    }

    private NumericUpDown Number(Control parent, int x, int y, int w, int min, int max, int value, string name)
    {
        var control = new NumericUpDown
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max),
            AccessibleName = name, BackColor = _theme.Rail, ForeColor = _theme.Ink,
            Font = _theme.Font(16), BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center
        };
        Place(parent, control, x, y, w, 32);
        return control;
    }

    private sealed record Option<T>(T Value, string Caption)
    {
        public override string ToString() => Caption;
    }

    private ComboBox Pick<T>(Control parent, int x, int y, int w, string name,
        IEnumerable<T> values, T selected, Func<T, string> caption)
    {
        var control = new ComboBox
        {
            AccessibleName = name, Font = _theme.Font(), DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat, BackColor = _theme.Rail, ForeColor = _theme.Ink,
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = U(26), IntegralHeight = false,
            DropDownHeight = U(270)
        };
        control.DrawItem += (_, args) =>
        {
            if (args.Index < 0)
                return;
            var highlighted = args.State.HasFlag(DrawItemState.Selected)
                && !args.State.HasFlag(DrawItemState.ComboBoxEdit);
            using var brush = new SolidBrush(highlighted ? _theme.Selected : _theme.Rail);
            args.Graphics.FillRectangle(brush, args.Bounds);
            var area = args.Bounds;
            area.Inflate(-U(7), 0);
            _theme.Text(args.Graphics, control.Items[args.Index]?.ToString() ?? "", area, 14,
                control.Enabled ? _theme.Ink : _theme.Subtle);
            args.DrawFocusRectangle();
        };
        foreach (var value in values)
        {
            var index = control.Items.Add(new Option<T>(value, caption(value)));
            if (EqualityComparer<T>.Default.Equals(value, selected))
                control.SelectedIndex = index;
        }
        if (control.SelectedIndex < 0 && control.Items.Count > 0)
            control.SelectedIndex = 0;
        Place(parent, control, x, y, w, 32);
        return control;
    }

    private static T Chosen<T>(ComboBox combo) => ((Option<T>)combo.SelectedItem!).Value;
}
