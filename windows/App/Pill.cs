using System.Drawing.Drawing2D;

namespace KeepTomorrow.App;

/// <summary>
/// The website's button: a pill, filled for a page's main step and outlined for the rest. It turns ink green under
/// the mouse or the keyboard focus. A contrast theme gets Windows' own button.
/// </summary>
internal sealed class Pill : Button
{
    private readonly bool filled;
    private bool hot;

    public Pill(string text, bool filled)
    {
        this.filled = filled;
        Text = text;
        UseMnemonic = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = Theme.Bold;
        if (Theme.Colored) SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (!Theme.Colored) return base.GetPreferredSize(proposedSize);
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(Math.Max(text.Width + LogicalToDeviceUnits(32), LogicalToDeviceUnits(96)), text.Height + LogicalToDeviceUnits(18));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hot = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hot = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!Theme.Colored)
        {
            base.OnPaint(e);
            return;
        }
        var page = Parent?.BackColor ?? Theme.Morning;
        var active = Enabled && (hot || Focused && ShowFocusCues);
        var fill = active ? Theme.Ink : filled ? Theme.Sky : page;
        var edge = active ? Theme.Ink : Theme.Sky;
        var text = active || filled ? Theme.Morning : Theme.Ink;
        if (!Enabled) (fill, edge, text) = (Fade(fill, page), Fade(edge, page), Fade(text, page));

        var g = e.Graphics;
        g.Clear(page);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var border = LogicalToDeviceUnits(2);
        using (var outside = Shape(new RectangleF(0, 0, Width - 1, Height - 1)))
        using (var edgeBrush = new SolidBrush(edge)) g.FillPath(edgeBrush, outside);
        using (var inside = Shape(new RectangleF(border, border, Width - 1 - 2 * border, Height - 1 - 2 * border)))
        using (var fillBrush = new SolidBrush(fill)) g.FillPath(fillBrush, inside);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private static GraphicsPath Shape(RectangleF r)
    {
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, r.Height, r.Height, 90, 180);
        path.AddArc(r.Right - r.Height, r.Y, r.Height, r.Height, 270, 180);
        path.CloseFigure();
        return path;
    }

    /// <summary>A disabled button at 60%, like on the website.</summary>
    private static Color Fade(Color color, Color under) => Color.FromArgb(
        (color.R * 6 + under.R * 4) / 10, (color.G * 6 + under.G * 4) / 10, (color.B * 6 + under.B * 4) / 10);
}
