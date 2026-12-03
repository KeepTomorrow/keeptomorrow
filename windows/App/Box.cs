using System.Drawing.Drawing2D;

namespace KeepTomorrow.App;

/// <summary>
/// A rounded paper box around one control, like the website's panels. An edged box, for a text field, has a sky-green
/// edge that turns ink green while the field has the focus.
/// </summary>
internal sealed class Box : Panel
{
    private readonly Control inside;
    private readonly int radius;
    private readonly bool edged;

    public Box(Control inside, Padding padding, int radius, bool edged)
    {
        this.inside = inside;
        this.radius = radius;
        this.edged = edged;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Padding = padding;
        Cursor = inside.Cursor;
        inside.BackColor = Fill;
        if (Theme.Colored) inside.ForeColor = Theme.Ink; // A text box doesn't take the page's.
        inside.Location = new Point(padding.Left, padding.Top);
        Controls.Add(inside);
        Fit();
        inside.SizeChanged += (_, _) => Fit();
        inside.Enter += (_, _) => Invalidate();
        inside.Leave += (_, _) => Invalidate();
        Click += (_, _) => inside.Focus();
    }

    private static Color Fill => Theme.Colored ? Theme.Paper : SystemColors.Window;

    private void Fit() => Size = new Size(inside.Width + Padding.Horizontal, inside.Height + Padding.Vertical);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Morning);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var line = edged ? LogicalToDeviceUnits(2) : 0;
        var bounds = new RectangleF(line / 2f, line / 2f, Width - 1 - line, Height - 1 - line);
        var corner = new SizeF(LogicalToDeviceUnits(radius), LogicalToDeviceUnits(radius));
        using var fill = new SolidBrush(Fill);
        g.FillRoundedRectangle(fill, bounds, corner);
        if (!edged) return;
        var edge = Theme.Colored ? (inside.Focused ? Theme.Ink : Theme.Sky) : inside.Focused ? SystemColors.Highlight : SystemColors.WindowText;
        using var pen = new Pen(edge, line);
        g.DrawRoundedRectangle(pen, bounds, corner);
    }
}
