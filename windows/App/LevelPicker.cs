using System.Drawing.Drawing2D;
using KeepTomorrow.Lock;

namespace KeepTomorrow.App;

/// <summary>
/// A three-stop level slider (Light, Standard, Strict) above a plan-style comparison table.
/// Every level is free; the user chooses how much control to hand over.
/// </summary>
internal sealed class LevelPicker : Panel
{
    private static readonly RestrictionLevel[] All = Enum.GetValues<RestrictionLevel>();

    private static readonly (string Key, bool Light, bool Standard, bool Strict)[] Rows =
    [
        ("picker.row.sites", true, true, true),
        ("picker.row.categories", true, true, true),
        ("picker.row.bypasses", false, true, true),
        ("picker.row.barrier", false, true, true),
        ("picker.row.alerts", false, true, true),
        ("picker.row.standard_account", false, false, true),
        ("picker.row.keep_admin", true, true, false),
    ];

    private readonly RestrictionLevel minLevel;
    private readonly RestrictionLevel maxLevel;
    private readonly LevelSlider slider;
    private readonly Label summary;
    private readonly ComparisonTable table;

    public LevelPicker(RestrictionLevel initial, RestrictionLevel minLevel = RestrictionLevel.Light, RestrictionLevel maxLevel = RestrictionLevel.Strict)
    {
        this.minLevel = minLevel;
        this.maxLevel = maxLevel;
        Selected = (RestrictionLevel)Math.Clamp((int)initial, (int)minLevel, (int)maxLevel);
        AutoSize = false;
        Margin = new Padding(0, 4, 0, 12);

        slider = new LevelSlider(Selected, minLevel, maxLevel);
        summary = new Label
        {
            Text = Texts.LevelSummary(Selected),
            Font = Theme.Body,
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = Theme.Colored ? Theme.Sky : SystemColors.ControlText,
        };
        table = new ComparisonTable(Selected, minLevel, maxLevel);

        slider.LevelChanged += SetLevel;
        table.LevelClicked += SetLevel;

        Controls.Add(slider);
        Controls.Add(summary);
        Controls.Add(table);
        LayoutChildren();
    }

    public RestrictionLevel Selected { get; private set; }

    public event Action<RestrictionLevel>? LevelChanged;

    private void SetLevel(RestrictionLevel level)
    {
        if (level < minLevel || level > maxLevel || level == Selected) return;
        Selected = level;
        slider.SetSelected(level);
        summary.Text = Texts.LevelSummary(level);
        table.SetSelected(level);
        LayoutChildren();
        LevelChanged?.Invoke(level);
    }

    public void ResizeTo(int width)
    {
        if (width <= 0) return;
        Width = width;
        LayoutChildren();
    }

    private void LayoutChildren()
    {
        var w = Math.Max(Width, LogicalToDeviceUnits(380));
        slider.Bounds = new Rectangle(0, 0, w, LogicalToDeviceUnits(64));
        summary.MaximumSize = new Size(w, 0);
        summary.Location = new Point(0, slider.Bottom + LogicalToDeviceUnits(8));
        var summarySize = summary.GetPreferredSize(new Size(w, 0));
        summary.Size = summarySize;
        var tableTop = summary.Bottom + LogicalToDeviceUnits(12);
        var tableHeight = table.PreferredHeightFor(w);
        table.Bounds = new Rectangle(0, tableTop, w, tableHeight);
        Height = table.Bottom;
    }

    /// <summary>A three-stop rounded slider with click, drag and arrow-key support.</summary>
    private sealed class LevelSlider : Control
    {
        private readonly RestrictionLevel min;
        private readonly RestrictionLevel max;
        private RestrictionLevel selected;
        private bool dragging;

        public LevelSlider(RestrictionLevel initial, RestrictionLevel min, RestrictionLevel max)
        {
            selected = initial;
            this.min = min;
            this.max = max;
            TabStop = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        }

        public void SetSelected(RestrictionLevel value)
        {
            selected = value;
            Invalidate();
        }

        public event Action<RestrictionLevel>? LevelChanged;

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var next = e.KeyCode switch
            {
                Keys.Left => (RestrictionLevel)Math.Max((int)min, (int)selected - 1),
                Keys.Right => (RestrictionLevel)Math.Min((int)max, (int)selected + 1),
                _ => selected,
            };
            if (next != selected)
            {
                SelectLevel(next);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            dragging = true;
            PickFromX(e.X);
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) PickFromX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            base.OnMouseUp(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        private void PickFromX(int x)
        {
            var pad = LogicalToDeviceUnits(48);
            var span = Math.Max(1, Width - 2 * pad);
            var index = (int)Math.Round(Math.Clamp((x - pad) / (double)span, 0, 1) * 2);
            SelectLevel((RestrictionLevel)Math.Clamp(index, (int)min, (int)max));
        }

        private void SelectLevel(RestrictionLevel next)
        {
            if (next == selected) return;
            selected = next;
            Invalidate();
            LevelChanged?.Invoke(next);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? (Theme.Colored ? Theme.Morning : SystemColors.Window));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var pad = LogicalToDeviceUnits(48);
            var trackY = LogicalToDeviceUnits(22);
            var trackH = LogicalToDeviceUnits(8);
            var dotR = LogicalToDeviceUnits(7);
            var thumbR = LogicalToDeviceUnits(12);
            var left = pad;
            var right = Math.Max(left + 10, Width - pad);
            var span = right - left;

            var trackBg = Theme.Colored ? Color.FromArgb(40, Theme.Ink) : SystemColors.ControlDark;
            var fillCol = Theme.Colored ? Theme.Sky : SystemColors.Highlight;
            var inkCol = Theme.Colored ? Theme.Ink : SystemColors.WindowText;
            var paperCol = Theme.Colored ? Theme.Paper : SystemColors.Window;
            var mutedCol = Theme.Colored ? Color.FromArgb(120, Theme.Ink) : SystemColors.GrayText;

            // Track background
            using (var trackBrush = new SolidBrush(trackBg))
                g.FillRoundedRectangle(trackBrush, new RectangleF(left, trackY - trackH / 2f, span, trackH), new SizeF(trackH / 2f, trackH / 2f));

            // Active segment from left to selected stop
            var selX = left + span * (int)selected / 2f;
            if (selX > left)
            {
                using var activeBrush = new SolidBrush(fillCol);
                g.FillRoundedRectangle(activeBrush, new RectangleF(left, trackY - trackH / 2f, selX - left, trackH), new SizeF(trackH / 2f, trackH / 2f));
            }

            // Stops & labels
            for (var i = 0; i < All.Length; i++)
            {
                var level = All[i];
                var cx = left + span * i / 2f;
                var allowed = level >= min && level <= max;
                var isSelected = level == selected;

                if (isSelected)
                {
                    if (Focused && ShowFocusCues)
                    {
                        using var ring = new Pen(inkCol, LogicalToDeviceUnits(2));
                        g.DrawEllipse(ring, cx - thumbR - 4, trackY - thumbR - 4, (thumbR + 4) * 2, (thumbR + 4) * 2);
                    }
                    using var thumbBrush = new SolidBrush(inkCol);
                    g.FillEllipse(thumbBrush, cx - thumbR, trackY - thumbR, thumbR * 2, thumbR * 2);
                    using var innerBrush = new SolidBrush(paperCol);
                    var innerR = thumbR * 0.42f;
                    g.FillEllipse(innerBrush, cx - innerR, trackY - innerR, innerR * 2, innerR * 2);
                }
                else
                {
                    using var dotFill = new SolidBrush(paperCol);
                    using var dotPen = new Pen(allowed ? fillCol : trackBg, LogicalToDeviceUnits(2));
                    g.FillEllipse(dotFill, cx - dotR, trackY - dotR, dotR * 2, dotR * 2);
                    g.DrawEllipse(dotPen, cx - dotR, trackY - dotR, dotR * 2, dotR * 2);
                }

                var label = Texts.LevelTitle(level);
                var font = isSelected ? Theme.Bold : Theme.Small;
                var color = !allowed ? mutedCol : isSelected ? inkCol : (Theme.Colored ? Theme.Sky : SystemColors.WindowText);
                var size = TextRenderer.MeasureText(label, font);
                var lx = (int)Math.Clamp(cx - size.Width / 2f, 0, Math.Max(0, Width - size.Width));
                TextRenderer.DrawText(g, label, font, new Point(lx, trackY + thumbR + LogicalToDeviceUnits(6)), color, TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>Side-by-side plan comparison card for Light, Standard and Strict, all marked Free.</summary>
    private sealed class ComparisonTable : Control
    {
        private readonly RestrictionLevel min;
        private readonly RestrictionLevel max;
        private RestrictionLevel selected;

        public ComparisonTable(RestrictionLevel initial, RestrictionLevel min, RestrictionLevel max)
        {
            selected = initial;
            this.min = min;
            this.max = max;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetSelected(RestrictionLevel value)
        {
            selected = value;
            Invalidate();
        }

        public event Action<RestrictionLevel>? LevelClicked;

        public int PreferredHeightFor(int width) => HeaderHeight() + Rows.Length * RowHeight() + LogicalToDeviceUnits(8);

        private int HeaderHeight() => LogicalToDeviceUnits(48);
        private int RowHeight() => LogicalToDeviceUnits(30);

        private (int FeatureW, int ColW) Columns()
        {
            var headerMin = Math.Max(
                All.Max(level => TextRenderer.MeasureText(Texts.LevelTitle(level), Theme.SmallBold).Width),
                Math.Max(
                    TextRenderer.MeasureText(Strings.Get("picker.free"), Theme.Small).Width,
                    TextRenderer.MeasureText(Strings.Get("picker.locked"), Theme.Small).Width)) + LogicalToDeviceUnits(12);
            var maxCol = Math.Max(LogicalToDeviceUnits(74), (Width - LogicalToDeviceUnits(150)) / 3);
            var colW = Math.Clamp(Math.Max(headerMin, (int)(Width * 0.165)), LogicalToDeviceUnits(74), Math.Max(LogicalToDeviceUnits(74), maxCol));
            var featureW = Math.Max(LogicalToDeviceUnits(140), Width - colW * 3);
            return (featureW, colW);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var (featureW, colW) = Columns();
            if (e.X >= featureW)
            {
                var idx = Math.Clamp((e.X - featureW) / Math.Max(1, colW), 0, 2);
                var picked = (RestrictionLevel)idx;
                if (picked >= min && picked <= max) LevelClicked?.Invoke(picked);
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? (Theme.Colored ? Theme.Morning : SystemColors.Window));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var radius = LogicalToDeviceUnits(14);
            var headerH = HeaderHeight();
            var rowH = RowHeight();
            var (featureW, colW) = Columns();

            var paper = Theme.Colored ? Theme.Paper : SystemColors.Window;
            var ink = Theme.Colored ? Theme.Ink : SystemColors.WindowText;
            var sky = Theme.Colored ? Theme.Sky : SystemColors.Highlight;
            var border = Theme.Colored ? Color.FromArgb(40, Theme.Ink) : SystemColors.ControlDark;
            var highlightFill = Theme.Colored ? Color.FromArgb(24, Theme.Sky) : SystemColors.ControlLight;
            var muted = Theme.Colored ? Color.FromArgb(110, Theme.Ink) : SystemColors.GrayText;

            var outer = new RectangleF(1, 1, Width - 2, Height - 2);
            using (var bg = new SolidBrush(paper))
                g.FillRoundedRectangle(bg, outer, new SizeF(radius, radius));

            // Highlight selected column
            var selIdx = (int)selected;
            var selRect = new Rectangle(featureW + selIdx * colW, LogicalToDeviceUnits(4), colW - LogicalToDeviceUnits(4), Height - LogicalToDeviceUnits(8));
            using (var selBrush = new SolidBrush(highlightFill))
                g.FillRoundedRectangle(selBrush, selRect, new SizeF(LogicalToDeviceUnits(10), LogicalToDeviceUnits(10)));
            using (var selPen = new Pen(sky, LogicalToDeviceUnits(2)))
                g.DrawRoundedRectangle(selPen, selRect, new SizeF(LogicalToDeviceUnits(10), LogicalToDeviceUnits(10)));

            // Column headers
            var padX = LogicalToDeviceUnits(12);
            TextRenderer.DrawText(g, Strings.Get("picker.header"), Theme.SmallBold, new Rectangle(padX, 0, featureW - padX, headerH),
                sky, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);

            for (var i = 0; i < All.Length; i++)
            {
                var level = All[i];
                var allowed = level >= min && level <= max;
                var colX = featureW + i * colW;
                var titleColor = !allowed ? muted : level == selected ? ink : sky;
                TextRenderer.DrawText(g, Texts.LevelTitle(level), Theme.SmallBold,
                    new Rectangle(colX, LogicalToDeviceUnits(6), colW - LogicalToDeviceUnits(4), LogicalToDeviceUnits(20)),
                    titleColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, Strings.Get(allowed ? "picker.free" : "picker.locked"), Theme.Small,
                    new Rectangle(colX, LogicalToDeviceUnits(25), colW - LogicalToDeviceUnits(4), LogicalToDeviceUnits(18)),
                    allowed ? sky : muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            // Rows
            using var rowLine = new Pen(border, 1);
            var yesText = Strings.Get("picker.yes");
            for (var r = 0; r < Rows.Length; r++)
            {
                var y = headerH + r * rowH;
                g.DrawLine(rowLine, padX, y, Width - padX, y);
                var row = Rows[r];
                TextRenderer.DrawText(g, Strings.Get(row.Key), Theme.Small, new Rectangle(padX, y, featureW - padX - LogicalToDeviceUnits(4), rowH),
                    ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                bool[] values = [row.Light, row.Standard, row.Strict];
                for (var c = 0; c < 3; c++)
                {
                    var allowed = (RestrictionLevel)c >= min && (RestrictionLevel)c <= max;
                    var text = values[c] ? yesText : "-";
                    var color = !allowed ? muted : values[c] ? ink : muted;
                    var font = values[c] && c == selIdx ? Theme.SmallBold : Theme.Small;
                    TextRenderer.DrawText(g, text, font, new Rectangle(featureW + c * colW, y, colW - LogicalToDeviceUnits(4), rowH),
                        color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }

            using var outerPen = new Pen(border, 1);
            g.DrawRoundedRectangle(outerPen, outer, new SizeF(radius, radius));
        }
    }
}
