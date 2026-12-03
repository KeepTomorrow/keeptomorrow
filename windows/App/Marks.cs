using System.Drawing.Drawing2D;

namespace KeepTomorrow.App;

/// <summary>A check box in the website's colours, whose text wraps. A contrast theme gets Windows' own.</summary>
internal sealed class MarkBox : CheckBox
{
    public override Size GetPreferredSize(Size proposedSize) => Theme.Colored ? Marks.Size(this) : base.GetPreferredSize(proposedSize);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Theme.Colored) Marks.Paint(e.Graphics, this, Checked, round: false, Focused && ShowFocusCues);
        else base.OnPaint(e);
    }
}

/// <summary>A radio button in the website's colours, whose text wraps. A contrast theme gets Windows' own.</summary>
internal sealed class MarkRadio : RadioButton
{
    public override Size GetPreferredSize(Size proposedSize) => Theme.Colored ? Marks.Size(this) : base.GetPreferredSize(proposedSize);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Theme.Colored) Marks.Paint(e.Graphics, this, Checked, round: true, Focused && ShowFocusCues);
        else base.OnPaint(e);
    }
}

/// <summary>Draws both: a sky-green box or circle on paper, filled when on, beside the first line of text.</summary>
internal static class Marks
{
    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    public static Size Size(ButtonBase control)
    {
        var (glyph, gap) = (control.LogicalToDeviceUnits(18), control.LogicalToDeviceUnits(8));
        var width = control.MaximumSize.Width > 0 ? control.MaximumSize.Width - glyph - gap : int.MaxValue;
        var text = TextRenderer.MeasureText(control.Text, control.Font, new Size(width, 0), Wrap);
        return new Size(glyph + gap + text.Width, Math.Max(glyph, text.Height));
    }

    public static void Paint(Graphics g, ButtonBase control, bool on, bool round, bool focus)
    {
        var (glyph, gap, line) = (control.LogicalToDeviceUnits(18), control.LogicalToDeviceUnits(8), control.LogicalToDeviceUnits(2));
        var page = control.Parent?.BackColor ?? Theme.Morning;
        var fade = (Color color) => control.Enabled ? color : Color.FromArgb(
            (color.R * 6 + page.R * 4) / 10, (color.G * 6 + page.G * 4) / 10, (color.B * 6 + page.B * 4) / 10);
        g.Clear(page);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var top = (TextRenderer.MeasureText(g, "A", control.Font).Height - glyph) / 2f; // Beside the first line.
        var box = new RectangleF(line / 2f, top + line / 2f, glyph - line, glyph - line);
        using var sky = new SolidBrush(fade(Theme.Sky));
        using var edge = new Pen(fade(Theme.Sky), line);
        using var paper = new SolidBrush(fade(Theme.Paper));
        if (round)
        {
            g.FillEllipse(paper, box);
            g.DrawEllipse(edge, box);
            if (on) g.FillEllipse(sky, RectangleF.Inflate(box, -glyph / 4.5f, -glyph / 4.5f));
        }
        else
        {
            var corner = new SizeF(glyph / 4.5f, glyph / 4.5f);
            g.FillRoundedRectangle(on ? sky : paper, box, corner);
            g.DrawRoundedRectangle(edge, box, corner);
            using var tick = new Pen(fade(Theme.Morning), line) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (on) g.DrawLines(tick, [Point(box, 0.24f, 0.52f), Point(box, 0.42f, 0.7f), Point(box, 0.76f, 0.32f)]);
        }

        var text = new Rectangle(glyph + gap, 0, control.Width - glyph - gap, control.Height);
        TextRenderer.DrawText(g, control.Text, control.Font, text, fade(control.ForeColor), Wrap);
        if (focus) ControlPaint.DrawFocusRectangle(g, text);
    }

    private static PointF Point(RectangleF box, float x, float y) => new(box.X + box.Width * x, box.Y + box.Height * y);
}
