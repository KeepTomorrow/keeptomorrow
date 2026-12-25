namespace KeepTomorrow.App;

/// <summary>The sky band along the top with the name and optional flag language picker, as on the website.</summary>
internal sealed class Band : Control
{
    private readonly Action? onLanguage;
    private Rectangle buttonRect;
    private bool hover;

    public Band(Action? onLanguage = null)
    {
        this.onLanguage = onLanguage;
        Text = "KeepTomorrow";
        Dock = DockStyle.Top;
        Height = LogicalToDeviceUnits(56);
        Font = Theme.Name;
        BackColor = Theme.Colored ? Theme.Sky : SystemColors.Window;
        ForeColor = Theme.Colored ? Theme.Morning : SystemColors.WindowText;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (onLanguage is null) return;
        var inside = buttonRect.Contains(e.Location);
        if (inside != hover)
        {
            hover = inside;
            Cursor = inside ? Cursors.Hand : Cursors.Default;
            Invalidate(buttonRect);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hover)
        {
            hover = false;
            Cursor = Cursors.Default;
            Invalidate(buttonRect);
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (onLanguage is not null && buttonRect.Contains(e.Location)) onLanguage();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var bg = new SolidBrush(BackColor)) e.Graphics.FillRectangle(bg, ClientRectangle);
        var titleFont = Theme.Name;
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var k = TextRenderer.MeasureText(e.Graphics, "K", titleFont, Size.Empty, flags);
        var family = titleFont.FontFamily;
        var unit = k.Height / (float)(family.GetCellAscent(titleFont.Style) + family.GetCellDescent(titleFont.Style));
        var em = family.GetEmHeight(titleFont.Style) * unit;
        var baseline = Height / 2f + 0.28f * em;
        var left = LogicalToDeviceUnits(24);
        var x = left + (int)MathF.Round(0.08f * em);
        TextRenderer.DrawText(e.Graphics, Text, titleFont, new Point(x, (int)MathF.Round(baseline - family.GetCellAscent(titleFont.Style) * unit)), ForeColor, flags);
        using var bar = new SolidBrush(ForeColor);
        e.Graphics.FillRectangle(bar, left, (int)MathF.Round(baseline - 0.01f * em), x + k.Width - left, (int)MathF.Round(0.2f * em));

        if (onLanguage is null)
        {
            buttonRect = Rectangle.Empty;
            return;
        }
        var lang = LanguagePicker.Current();
        var bw = LogicalToDeviceUnits(78);
        var bh = LogicalToDeviceUnits(30);
        buttonRect = new Rectangle(Width - left - bw, (Height - bh) / 2, bw, bh);
        var pillBg = hover ? (Theme.Colored ? Theme.Morning : SystemColors.Highlight) : BackColor;
        var pillFg = hover ? (Theme.Colored ? Theme.Ink : SystemColors.HighlightText) : ForeColor;
        using var path = Rounded(buttonRect, bh / 2);
        using (var b = new SolidBrush(pillBg)) e.Graphics.FillPath(b, path);
        using (var p = new Pen(hover ? pillBg : Color.FromArgb(140, ForeColor), 1.5f)) e.Graphics.DrawPath(p, path);

        var fw = LogicalToDeviceUnits(20);
        var fh = LogicalToDeviceUnits(14);
        var fx = buttonRect.X + LogicalToDeviceUnits(10);
        var fy = buttonRect.Y + (buttonRect.Height - fh) / 2;
        LanguagePicker.DrawFlag(e.Graphics, lang.Code, new Rectangle(fx, fy, fw, fh));

        var labelRect = new Rectangle(fx + fw + LogicalToDeviceUnits(5), buttonRect.Y, buttonRect.Right - (fx + fw + LogicalToDeviceUnits(12)), buttonRect.Height);
        TextRenderer.DrawText(e.Graphics, lang.Label + " ▾", Theme.SmallBold, labelRect, pillFg,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }

    private static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int radius)
    {
        var d = radius * 2;
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
