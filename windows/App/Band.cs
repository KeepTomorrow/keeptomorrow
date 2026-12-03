namespace KeepTomorrow.App;

/// <summary>The sky band along the top with the name, as on the website: the K stands on a bar, like in the icon.</summary>
internal sealed class Band : Label
{
    public Band()
    {
        Text = "KeepTomorrow";
        Dock = DockStyle.Top;
        Height = LogicalToDeviceUnits(56);
        Font = Theme.Name;
        BackColor = Theme.Colored ? Theme.Sky : SystemColors.Window;
        ForeColor = Theme.Colored ? Theme.Morning : SystemColors.WindowText;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // The website's measures, in em: the K starts 0.08em in, and its bar runs from there to the K's
        // end, 0.2em high, with its top 0.01em above the baseline.
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var k = TextRenderer.MeasureText(e.Graphics, "K", Font, Size.Empty, flags);
        var family = Font.FontFamily;
        var unit = k.Height / (float)(family.GetCellAscent(Font.Style) + family.GetCellDescent(Font.Style)); // Pixels per font unit.
        var em = family.GetEmHeight(Font.Style) * unit;
        var baseline = Height / 2f + 0.28f * em; // Centres the capitals and the bar.
        var left = LogicalToDeviceUnits(24);
        var x = left + (int)MathF.Round(0.08f * em);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Point(x, (int)MathF.Round(baseline - family.GetCellAscent(Font.Style) * unit)), ForeColor, flags);
        using var bar = new SolidBrush(ForeColor);
        e.Graphics.FillRectangle(bar, left, (int)MathF.Round(baseline - 0.01f * em), x + k.Width - left, (int)MathF.Round(0.2f * em));
    }
}
