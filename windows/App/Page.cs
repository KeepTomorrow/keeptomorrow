namespace KeepTomorrow.App;

/// <summary>
/// One screen: a title, text and controls that scroll, and buttons along the bottom. Text wraps
/// at the window's width.
/// </summary>
internal sealed class Page : Panel
{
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
            Padding = Scaled(24, 12, 24, 8),
        };
        buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = Scaled(20, 10, 20, 18), // With the buttons' margins, 24 at the sides.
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
        var heading = Paragraph(title);
        heading.Font = Theme.Title;
        heading.Margin = Scaled(0, 0, 0, 8);
    }

    /// <summary>Runs every 30 seconds while the page is shown, e.g. to count down.</summary>
    public Action? Tick = null;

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
        label.Font = Theme.Heading;
        label.Margin = Scaled(0, 10, 0, 4);
    }

    public void Bullets(IEnumerable<string> items)
    {
        foreach (var item in items) Paragraph("•  " + item, indent: 8);
    }

    /// <summary>A message in red, hidden while it's empty.</summary>
    public Label Error()
    {
        var label = Paragraph("");
        label.ForeColor = Theme.Error;
        label.Visible = false;
        label.TextChanged += (_, _) => label.Visible = label.Text.Length > 0;
        return label;
    }

    /// <summary>A code to copy by hand, in a font where every character is clear, on paper as on the website.</summary>
    public void Code(string code) =>
        Add(new Box(new Label { Text = code, Font = Theme.Code, AutoSize = true, UseMnemonic = false }, Scaled(16, 10, 16, 10), radius: 14, edged: false))
            .Margin = Scaled(0, 4, 0, 14);

    /// <summary>One of several options, with a line that explains it.</summary>
    public void Choice(string title, string text, bool selected, Action onChoose)
    {
        var radio = Add(new MarkRadio { Text = title, Font = Theme.Bold, AutoSize = true, Checked = selected, UseMnemonic = false, Margin = Scaled(0, 6, 0, 2) });
        radio.CheckedChanged += (_, _) =>
        {
            if (radio.Checked) onChoose();
        };
        Explanation(text);
    }

    /// <summary>Something optional to switch on or off, with a line that explains it.</summary>
    public CheckBox Toggle(string title, string text, bool on)
    {
        var box = Check(title, on);
        box.Font = Theme.Bold;
        Explanation(text);
        return box;
    }

    public CheckBox Check(string text, bool on = false) =>
        Add(new MarkBox { Text = text, AutoSize = true, Checked = on, UseMnemonic = false, Margin = Scaled(0, 6, 0, 2) });

    /// <summary>A line under an option, in line with its title and in the sky's colour, like the website's small print.</summary>
    private void Explanation(string text)
    {
        var label = Paragraph(text, indent: Theme.Colored ? 26 : 20);
        if (Theme.Colored) label.ForeColor = Theme.Sky;
    }

    /// <summary>A field for a PIN: digits only, hidden as they're typed.</summary>
    public TextBox PinField(string label)
    {
        var field = Field(label, new TextBox { UseSystemPasswordChar = true, MaxLength = 16, Width = LogicalToDeviceUnits(200) }, bottom: 8);
        field.KeyPress += (_, e) => e.Handled = !char.IsAsciiDigit(e.KeyChar) && !char.IsControl(e.KeyChar);
        return field;
    }

    /// <summary>A field for a line of text, such as an email address.</summary>
    public TextBox TextField(string label, string? text = null) =>
        Field(label, new TextBox { Text = text ?? "", MaxLength = 254, Width = LogicalToDeviceUnits(320) }, bottom: 4);

    /// <summary>A text field under its label, in a rounded box.</summary>
    private TextBox Field(string label, TextBox field, int bottom)
    {
        Paragraph(label).Margin = Scaled(0, 4, 0, 4);
        field.BorderStyle = BorderStyle.None;
        Add(new Box(field, Scaled(12, 8, 12, 8), radius: 10, edged: true)).Margin = Scaled(0, 0, 0, bottom);
        FirstField ??= field;
        return field;
    }

    /// <summary>Adds a custom control that stretches to the page's content width.</summary>
    public T FullWidth<T>(T control, Action<int> resize) where T : Control
    {
        control.Tag = resize;
        return Add(control);
    }

    /// <summary>
    /// A button along the bottom. The first one added sits on the right. The main one, which Enter presses, is
    /// filled, and so is one marked <paramref name="filled"/>: the step to take, but too big a step for Enter.
    /// </summary>
    public Button Button(string text, Action onClick, bool main = false, bool filled = false)
    {
        var button = NewButton(text, onClick, main, filled);
        button.Margin = Scaled(4, 0, 4, 0);
        buttons.Controls.Add(button);
        return button;
    }

    /// <summary>A button between the text, for an action that belongs to it.</summary>
    public Button ContentButton(string text, Action onClick, bool main = false)
    {
        var button = Add(NewButton(text, onClick, main, filled: false));
        button.Margin = Scaled(0, 4, 0, 12);
        return button;
    }

    private Button NewButton(string text, Action onClick, bool main, bool filled)
    {
        var button = new Pill(text, main || filled)
        {
            MinimumSize = new Size(LogicalToDeviceUnits(96), 0),
            Padding = Scaled(8, 3, 8, 3), // For Windows' own button, in a contrast theme.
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
        if (width <= 0) return false;
        if (control.Tag is Action<int> resize)
        {
            if (control.Width == width) return false;
            resize(width);
            return true;
        }
        if (control is not (Label or CheckBox or RadioButton) || control.MaximumSize.Width == width) return false;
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
