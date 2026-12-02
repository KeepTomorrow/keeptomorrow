namespace KeepTomorrow.App;

/// <summary>
/// One screen: a title, text and controls that scroll, and buttons along the bottom. Text wraps
/// at the window's width.
/// </summary>
internal sealed class Page : Panel
{
    private static readonly Font TitleFont = new("Segoe UI Semibold", 16f);
    private static readonly Font HeadingFont = new("Segoe UI Semibold", 11f);
    private static readonly Font CodeFont = new("Consolas", 18f);

    private readonly FlowLayoutPanel content;
    private readonly FlowLayoutPanel buttons;

    public Page(string title, bool unlocked = false)
    {
        Unlocked = unlocked;
        Dock = DockStyle.Fill;
        content = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = Scaled(24, 16, 24, 8),
        };
        buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = Scaled(20, 8, 20, 16),
        };
        Controls.Add(content); // Fill first, so it gets what the buttons leave.
        Controls.Add(buttons);
        content.SizeChanged += (_, _) =>
        {
            var changed = false;
            foreach (Control control in content.Controls) changed |= Fit(control);
            // The scroll range only shrinks to the new height when reset, after the labels have their new size.
            if (changed && content.IsHandleCreated) content.BeginInvoke(ResetScroll);
        };
        Paragraph(title).Font = TitleFont;
    }

    /// <summary>Runs every 30 seconds while the page is shown, e.g. to count down.</summary>
    public Action? Tick;

    /// <summary>The page acts on an unlock, which ends when the user leaves the window.</summary>
    public bool Unlocked { get; }

    /// <summary>The button that Enter presses.</summary>
    public Button? Main { get; private set; }

    /// <summary>The first text field, which gets the focus.</summary>
    public TextBox? FirstField { get; private set; }

    public Label Paragraph(string text, int indent = 0) =>
        Add(new Label { Text = text, AutoSize = true, UseMnemonic = false, Margin = Scaled(indent, 0, 0, 10) });

    public void Heading(string text)
    {
        var label = Paragraph(text);
        label.Font = HeadingFont;
        label.Margin = Scaled(0, 8, 0, 6);
    }

    public void Bullets(IEnumerable<string> items)
    {
        foreach (var item in items) Paragraph("•  " + item, indent: 8);
    }

    /// <summary>A message in red, hidden while it's empty.</summary>
    public Label Error()
    {
        var label = Paragraph("");
        label.ForeColor = Color.Firebrick;
        label.Visible = false;
        label.TextChanged += (_, _) => label.Visible = label.Text.Length > 0;
        return label;
    }

    /// <summary>A code to copy by hand, in a font where every character is clear.</summary>
    public void Code(string code) => Paragraph(code).Font = CodeFont;

    /// <summary>One of several options, with a line that explains it.</summary>
    public void Choice(string title, string text, bool selected, Action onChoose)
    {
        var radio = Add(new RadioButton { Text = title, Font = HeadingFont, AutoSize = true, Checked = selected, Margin = Scaled(0, 6, 0, 2) });
        radio.CheckedChanged += (_, _) =>
        {
            if (radio.Checked) onChoose();
        };
        Paragraph(text, indent: 20);
    }

    /// <summary>Something optional to switch on or off, with a line that explains it.</summary>
    public CheckBox Toggle(string title, string text, bool on)
    {
        var box = Check(title, on);
        box.Font = HeadingFont;
        Paragraph(text, indent: 20);
        return box;
    }

    public CheckBox Check(string text, bool on = false) =>
        Add(new CheckBox { Text = text, AutoSize = true, Checked = on, UseMnemonic = false, Margin = Scaled(0, 6, 0, 2) });

    /// <summary>A field for a PIN: digits only, hidden as they're typed.</summary>
    public TextBox PinField(string label)
    {
        Paragraph(label).Margin = Scaled(0, 4, 0, 2);
        var field = Add(new TextBox { UseSystemPasswordChar = true, MaxLength = 16, Width = LogicalToDeviceUnits(200), Margin = Scaled(0, 0, 0, 8) });
        field.KeyPress += (_, e) => e.Handled = !char.IsAsciiDigit(e.KeyChar) && !char.IsControl(e.KeyChar);
        FirstField ??= field;
        return field;
    }

    /// <summary>A field for a line of text, such as an email address.</summary>
    public TextBox TextField(string label, string? text = null)
    {
        Paragraph(label).Margin = Scaled(0, 4, 0, 2);
        var field = Add(new TextBox { Text = text ?? "", MaxLength = 254, Width = LogicalToDeviceUnits(320), Margin = Scaled(0, 0, 0, 4) });
        FirstField ??= field;
        return field;
    }

    /// <summary>A button along the bottom. The first one added sits on the right.</summary>
    public Button Button(string text, Action onClick, bool main = false)
    {
        var button = NewButton(text, onClick, main);
        buttons.Controls.Add(button);
        return button;
    }

    /// <summary>A button between the text, for an action that belongs to it.</summary>
    public Button ContentButton(string text, Action onClick, bool main = false)
    {
        var button = Add(NewButton(text, onClick, main));
        button.Margin = Scaled(0, 2, 0, 12);
        return button;
    }

    private Button NewButton(string text, Action onClick, bool main)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            UseMnemonic = false,
            MinimumSize = new Size(LogicalToDeviceUnits(96), 0),
            Padding = Scaled(8, 3, 8, 3),
        };
        button.Click += (_, _) => onClick();
        if (main) Main = button;
        return button;
    }

    private T Add<T>(T control) where T : Control
    {
        content.Controls.Add(control);
        Fit(control);
        return control;
    }

    /// <summary>
    /// Wraps a text at the page's width, always leaving room for a scroll bar, so the scroll bar
    /// coming or going doesn't change it. True if that changed it.
    /// </summary>
    private bool Fit(Control control)
    {
        var width = content.Width - SystemInformation.VerticalScrollBarWidth - content.Padding.Horizontal - control.Margin.Horizontal;
        if (control is not Label || width <= 0 || control.MaximumSize.Width == width) return false;
        control.MaximumSize = new Size(width, 0);
        return true;
    }

    private void ResetScroll()
    {
        content.AutoScroll = false;
        content.AutoScroll = true;
    }

    private Padding Scaled(int left, int top, int right, int bottom) =>
        new(LogicalToDeviceUnits(left), LogicalToDeviceUnits(top), LogicalToDeviceUnits(right), LogicalToDeviceUnits(bottom));
}
