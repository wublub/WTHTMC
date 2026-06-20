namespace WTHTMC;

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(18, 22, 28);
    public static readonly Color Surface = Color.FromArgb(31, 37, 46);
    public static readonly Color MutedSurface = Color.FromArgb(47, 56, 68);
    public static readonly Color Border = Color.FromArgb(68, 78, 92);
    public static readonly Color Text = Color.FromArgb(237, 242, 247);
    public static readonly Color SubtleText = Color.FromArgb(162, 174, 190);
    public static readonly Color Accent = Color.FromArgb(39, 127, 245);
    public static readonly Color Success = Color.FromArgb(31, 166, 113);
    public static readonly Color Warning = Color.FromArgb(226, 162, 40);
    public static readonly Color Danger = Color.FromArgb(238, 91, 91);

    public static readonly Font UiFont = new("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font TitleFont = new("Microsoft YaHei UI", 14F, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font SectionFont = new("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font MetricFont = new("Microsoft YaHei UI", 20F, FontStyle.Bold, GraphicsUnit.Point);

    public static Button CreateButton(string text, Color backColor)
    {
        return new Button
        {
            Text = text,
            Size = new Size(90, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = backColor,
            ForeColor = Color.White,
            Font = UiFont,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        }.WithFlatBorder(backColor);
    }

    public static Label CreateFieldLabel(string text, int x, int y)
    {
        return new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(160, 22),
            ForeColor = SubtleText,
            Font = UiFont
        };
    }

    public static Panel CreateCard(int x, int y, int width, int height)
    {
        return new BorderPanel
        {
            Location = new Point(x, y),
            Size = new Size(width, height),
            BackColor = Surface,
            BorderColor = Border
        };
    }

    private static Button WithFlatBorder(this Button button, Color borderColor)
    {
        button.FlatAppearance.BorderColor = borderColor;
        button.FlatAppearance.MouseOverBackColor = ControlPaint.Light(borderColor, 0.10F);
        button.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(borderColor, 0.10F);
        return button;
    }
}

internal sealed class BorderPanel : Panel
{
    public Color BorderColor { get; set; } = Theme.Border;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(BorderColor);
        var rect = ClientRectangle;
        rect.Width -= 1;
        rect.Height -= 1;
        e.Graphics.DrawRectangle(pen, rect);
    }
}
