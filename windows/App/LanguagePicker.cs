using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

namespace KeepTomorrow.App;

internal sealed record LanguageInfo(string Code, string Label, string NativeName, string SearchTerms);

/// <summary>Searchable language picker with crisp GDI+ flags, shared by KeepTomorrow and Phone Setup.</summary>
internal static class LanguagePicker
{
    public static readonly LanguageInfo[] All =
    [
        new("en", "EN", "English", "English en uk gb us"),
        new("de", "DE", "Deutsch", "Deutsch German de"),
        new("da", "DA", "Dansk", "Dansk Danish da dk"),
        new("es", "ES", "Español", "Español Spanish Espanol es"),
        new("fr", "FR", "Français", "Français French Francais fr"),
        new("it", "IT", "Italiano", "Italiano Italian it"),
        new("pt", "PT", "Português", "Português Portuguese Portugues pt br"),
        new("nl", "NL", "Nederlands", "Nederlands Dutch Holland nl"),
        new("sv", "SV", "Svenska", "Svenska Swedish sv se"),
        new("nb", "NB", "Norsk bokmål", "Norsk bokmål Norwegian bokmal nb no"),
        new("fi", "FI", "Suomi", "Suomi Finnish fi"),
        new("pl", "PL", "Polski", "Polski Polish pl"),
        new("cs", "CS", "Čeština", "Čeština Czech Cestina cs cz"),
        new("tr", "TR", "Türkçe", "Türkçe Turkish Turkce tr"),
        new("ru", "RU", "Русский", "Русский Russian Russkiy ru"),
        new("uk", "UK", "Українська", "Українська Ukrainian Ukrainska uk ua"),
    ];

    public static LanguageInfo Current()
    {
        var code = Strings.ResolveLanguage();
        return All.FirstOrDefault(l => l.Code == code) ?? All[0];
    }

    internal static string Fold(string input)
    {
        var normalized = input.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        }
        return sb.ToString();
    }

    internal static LanguageInfo[] Filter(string query)
    {
        var q = Fold(query.Trim());
        if (q.Length == 0) return All;
        return All.Where(l => Fold($"{l.SearchTerms} {l.NativeName}").Contains(q, StringComparison.Ordinal)).ToArray();
    }

    public static string? ShowDialog(IWin32Window owner)
    {
        using var dialog = new PickerDialog();
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Chosen : null;
    }

    public static void DrawFlag(Graphics g, string code, Rectangle rect)
    {
        var state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.SetClip(rect);
            float x = rect.X, y = rect.Y, w = rect.Width, h = rect.Height;
            switch (code)
            {
                case "en":
                    Fill(g, Color.FromArgb(0x01, 0x21, 0x69), x, y, w, h);
                    using (var wp = new Pen(Color.White, h * 0.22f))
                    {
                        g.DrawLine(wp, x, y, x + w, y + h);
                        g.DrawLine(wp, x + w, y, x, y + h);
                    }
                    using (var rp = new Pen(Color.FromArgb(0xC8, 0x10, 0x2E), h * 0.11f))
                    {
                        g.DrawLine(rp, x, y, x + w, y + h);
                        g.DrawLine(rp, x + w, y, x, y + h);
                    }
                    Fill(g, Color.White, x + w * 0.40f, y, w * 0.20f, h);
                    Fill(g, Color.White, x, y + h * 0.35f, w, h * 0.30f);
                    Fill(g, Color.FromArgb(0xC8, 0x10, 0x2E), x + w * 0.44f, y, w * 0.12f, h);
                    Fill(g, Color.FromArgb(0xC8, 0x10, 0x2E), x, y + h * 0.41f, w, h * 0.18f);
                    break;
                case "de":
                    HStripes(g, rect, Color.Black, Color.FromArgb(0xDD, 0x00, 0x00), Color.FromArgb(0xFF, 0xCE, 0x00));
                    break;
                case "da":
                    Nordic(g, rect, Color.FromArgb(0xC6, 0x0C, 0x30), Color.White);
                    break;
                case "es":
                    Fill(g, Color.FromArgb(0xAA, 0x15, 0x1B), x, y, w, h);
                    Fill(g, Color.FromArgb(0xF1, 0xBF, 0x00), x, y + h * 0.25f, w, h * 0.50f);
                    Fill(g, Color.FromArgb(0xAA, 0x15, 0x1B), x + w * 0.23f, y + h * 0.38f, w * 0.12f, h * 0.24f);
                    break;
                case "fr":
                    VStripes(g, rect, Color.FromArgb(0x00, 0x23, 0x95), Color.White, Color.FromArgb(0xED, 0x29, 0x39));
                    break;
                case "it":
                    VStripes(g, rect, Color.FromArgb(0x00, 0x92, 0x46), Color.White, Color.FromArgb(0xCE, 0x2B, 0x37));
                    break;
                case "pt":
                    Fill(g, Color.FromArgb(0x00, 0x66, 0x00), x, y, w * 0.40f, h);
                    Fill(g, Color.FromArgb(0xFF, 0x00, 0x00), x + w * 0.40f, y, w * 0.60f, h);
                    using (var yb = new SolidBrush(Color.FromArgb(0xFF, 0xCC, 0x00)))
                        g.FillEllipse(yb, x + w * 0.40f - h * 0.20f, y + h * 0.30f, h * 0.40f, h * 0.40f);
                    using (var rb = new SolidBrush(Color.FromArgb(0xFF, 0x00, 0x00)))
                        g.FillEllipse(rb, x + w * 0.40f - h * 0.12f, y + h * 0.38f, h * 0.24f, h * 0.24f);
                    break;
                case "nl":
                    HStripes(g, rect, Color.FromArgb(0xAE, 0x1C, 0x28), Color.White, Color.FromArgb(0x21, 0x46, 0x8B));
                    break;
                case "sv":
                    Nordic(g, rect, Color.FromArgb(0x00, 0x6A, 0xA7), Color.FromArgb(0xFE, 0xCC, 0x00));
                    break;
                case "nb":
                    Fill(g, Color.FromArgb(0xBA, 0x0C, 0x2F), x, y, w, h);
                    Fill(g, Color.White, x + w * 0.26f, y, w * 0.18f, h);
                    Fill(g, Color.White, x, y + h * 0.36f, w, h * 0.28f);
                    Fill(g, Color.FromArgb(0x00, 0x20, 0x5B), x + w * 0.305f, y, w * 0.09f, h);
                    Fill(g, Color.FromArgb(0x00, 0x20, 0x5B), x, y + h * 0.43f, w, h * 0.14f);
                    break;
                case "fi":
                    Nordic(g, rect, Color.White, Color.FromArgb(0x00, 0x35, 0x80));
                    break;
                case "pl":
                    HStripes(g, rect, Color.White, Color.FromArgb(0xDC, 0x14, 0x3C));
                    break;
                case "cs":
                    HStripes(g, rect, Color.White, Color.FromArgb(0xD7, 0x14, 0x1A));
                    using (var b = new SolidBrush(Color.FromArgb(0x11, 0x45, 0x7E)))
                        g.FillPolygon(b, [new PointF(x, y), new PointF(x + w * 0.46f, y + h * 0.50f), new PointF(x, y + h)]);
                    break;
                case "tr":
                    Fill(g, Color.FromArgb(0xE3, 0x0A, 0x17), x, y, w, h);
                    using (var wb = new SolidBrush(Color.White))
                        g.FillEllipse(wb, x + w * 0.39f - h * 0.25f, y + h * 0.25f, h * 0.50f, h * 0.50f);
                    using (var rb = new SolidBrush(Color.FromArgb(0xE3, 0x0A, 0x17)))
                        g.FillEllipse(rb, x + w * 0.44f - h * 0.20f, y + h * 0.30f, h * 0.40f, h * 0.40f);
                    var star = new PointF[10];
                    float cx = x + w * 0.62f, cy = y + h * 0.50f, outer = h * 0.15f, inner = outer * 0.42f;
                    for (var i = 0; i < 10; i++)
                    {
                        var r = i % 2 == 0 ? outer : inner;
                        var a = -Math.PI / 2.0 + i * Math.PI / 5.0;
                        star[i] = new PointF(cx + (float)(r * Math.Cos(a)), cy + (float)(r * Math.Sin(a)));
                    }
                    using (var sb = new SolidBrush(Color.White)) g.FillPolygon(sb, star);
                    break;
                case "ru":
                    HStripes(g, rect, Color.White, Color.FromArgb(0x00, 0x39, 0xA6), Color.FromArgb(0xD5, 0x2B, 0x1E));
                    break;
                case "uk":
                    HStripes(g, rect, Color.FromArgb(0x00, 0x57, 0xB7), Color.FromArgb(0xFF, 0xD7, 0x00));
                    break;
                default:
                    Fill(g, Theme.Sky, x, y, w, h);
                    break;
            }
        }
        finally
        {
            g.Restore(state);
        }
        using var border = new Pen(Color.FromArgb(70, 0, 0, 0), 1f);
        g.DrawRectangle(border, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
    }

    private static void Fill(Graphics g, Color c, float x, float y, float w, float h)
    {
        using var b = new SolidBrush(c);
        g.FillRectangle(b, x, y, w, h);
    }

    private static void HStripes(Graphics g, Rectangle r, params Color[] colors)
    {
        var sh = (float)r.Height / colors.Length;
        for (var i = 0; i < colors.Length; i++) Fill(g, colors[i], r.X, r.Y + i * sh, r.Width, sh + 0.6f);
    }

    private static void VStripes(Graphics g, Rectangle r, params Color[] colors)
    {
        var sw = (float)r.Width / colors.Length;
        for (var i = 0; i < colors.Length; i++) Fill(g, colors[i], r.X + i * sw, r.Y, sw + 0.6f, r.Height);
    }

    private static void Nordic(Graphics g, Rectangle r, Color bg, Color cross)
    {
        Fill(g, bg, r.X, r.Y, r.Width, r.Height);
        Fill(g, cross, r.X + r.Width * 0.29f, r.Y, r.Width * 0.13f, r.Height);
        Fill(g, cross, r.X, r.Y + r.Height * 0.41f, r.Width, r.Height * 0.18f);
    }

    private sealed class PickerDialog : Form
    {
        private readonly TextBox search = new() { Dock = DockStyle.Top };
        private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, BorderStyle = BorderStyle.FixedSingle };
        private readonly Label empty = new() { Dock = DockStyle.Top, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
        public string? Chosen { get; private set; }

        public PickerDialog()
        {
            Text = Strings.Get("lang.title");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = LogicalToDeviceUnits(new Size(340, 420));
            Padding = new Padding(LogicalToDeviceUnits(14));
            Font = Theme.Body;
            if (Theme.Colored)
            {
                BackColor = Theme.Paper;
                ForeColor = Theme.Ink;
                list.BackColor = Color.White;
            }
            search.PlaceholderText = Strings.Get("lang.search");
            search.Font = Theme.Body;
            empty.Text = Strings.Get("lang.empty");
            empty.Height = LogicalToDeviceUnits(42);
            list.ItemHeight = LogicalToDeviceUnits(34);
            list.IntegralHeight = false;
            list.DrawItem += OnDrawItem;
            list.DoubleClick += (_, _) => CommitSelected();
            list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitSelected(); } };
            search.TextChanged += (_, _) => Populate();
            search.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitSelected(); }
                else if (e.KeyCode == Keys.Down && list.Items.Count > 0) { list.Focus(); }
            };

            var spacer = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(8) };
            var cancel = new Button { Text = Strings.Get("common.cancel"), DialogResult = DialogResult.Cancel, AutoSize = true, Dock = DockStyle.Right };
            var footer = new Panel { Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(40), Padding = new Padding(0, LogicalToDeviceUnits(8), 0, 0) };
            footer.Controls.Add(cancel);

            Controls.Add(list);
            Controls.Add(empty);
            Controls.Add(spacer);
            Controls.Add(search);
            Controls.Add(footer);
            CancelButton = cancel;
            Populate();
            Shown += (_, _) => search.Focus();
        }

        private void Populate()
        {
            var items = Filter(search.Text);
            var current = Strings.ResolveLanguage();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var item in items) list.Items.Add(item);
            if (items.Length > 0)
            {
                var idx = Array.FindIndex(items, l => l.Code == current);
                list.SelectedIndex = idx >= 0 ? idx : 0;
            }
            list.EndUpdate();
            empty.Visible = items.Length == 0;
            list.Visible = items.Length > 0;
        }

        private void CommitSelected()
        {
            if (list.SelectedItem is not LanguageInfo info) return;
            Chosen = info.Code;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void OnDrawItem(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            var info = (LanguageInfo)list.Items[e.Index];
            var selected = (e.State & DrawItemState.Selected) != 0;
            var bg = selected ? (Theme.Colored ? Theme.Sky : SystemColors.Highlight) : (Theme.Colored ? Color.White : SystemColors.Window);
            var fg = selected ? (Theme.Colored ? Theme.Morning : SystemColors.HighlightText) : (Theme.Colored ? Theme.Ink : SystemColors.WindowText);
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);

            var fw = LogicalToDeviceUnits(22);
            var fh = LogicalToDeviceUnits(15);
            var fx = e.Bounds.X + LogicalToDeviceUnits(10);
            var fy = e.Bounds.Y + (e.Bounds.Height - fh) / 2;
            DrawFlag(e.Graphics, info.Code, new Rectangle(fx, fy, fw, fh));

            var textX = fx + fw + LogicalToDeviceUnits(10);
            var codeW = LogicalToDeviceUnits(34);
            var nameRect = new Rectangle(textX, e.Bounds.Y, e.Bounds.Right - textX - codeW - LogicalToDeviceUnits(6), e.Bounds.Height);
            var codeRect = new Rectangle(e.Bounds.Right - codeW - LogicalToDeviceUnits(8), e.Bounds.Y, codeW, e.Bounds.Height);
            var font = info.Code == Strings.ResolveLanguage() ? Theme.Bold : Theme.Body;
            TextRenderer.DrawText(e.Graphics, info.NativeName, font, nameRect, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, info.Label, Theme.SmallBold, codeRect, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }
    }
}
