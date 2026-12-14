using Godot;

// Shared look for every menu: a building-site board. Chalk board, graphite ink, steel for secondary text,
// and surveyor's marking orange used only for "now" and keyboard focus.
public static class Ui
{
    public static readonly Color Chalk = new("ECEEEA"),
        Graphite = new("2A2E31"),
        Steel = new("6E7780"),
        Rule = new("C9CDC8"),
        Orange = new("FF6B1A");

    public static readonly FontFile Body = Font("Barlow-Regular"),
        BodyMedium = Font("Barlow-Medium"),
        Display = Font("BarlowCondensed-SemiBold"),
        Condensed = Font("BarlowCondensed-Medium");

    static FontFile Font(string name) => GD.Load<FontFile>($"res://fonts/{name}.ttf");

    public static Label Text(string text, Font font, int size, Color color) => new()
    {
        Text = text,
        LabelSettings = new LabelSettings { Font = font, FontSize = size, FontColor = color, LineSpacing = 0 },
    };

    public static StyleBoxFlat Box(Color bg, float padX = 0, float padY = 0) => new()
    {
        BgColor = bg, ContentMarginLeft = padX, ContentMarginRight = padX, ContentMarginTop = padY,
        ContentMarginBottom = padY,
    };

    static Theme _theme;
    public static Theme Theme => _theme ??= BuildTheme();

    static Theme BuildTheme()
    {
        var t = new Theme { DefaultFont = Body, DefaultFontSize = 17 };
        t.SetColor("font_color", "Label", Graphite);
        t.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = Rule, Thickness = 1 });

        // Primary action: a solid graphite plate.
        t.SetFont("font", "Button", Condensed);
        t.SetFontSize("font_size", "Button", 22);
        t.SetStylebox("normal", "Button", Box(Graphite, 20, 8));
        t.SetStylebox("hover", "Button", Box(new Color("3B4146"), 20, 8));
        t.SetStylebox("pressed", "Button", Box(Steel, 20, 8));
        var ring = new StyleBoxFlat { DrawCenter = false, BorderColor = Orange };
        ring.SetBorderWidthAll(3);
        ring.SetExpandMarginAll(3);
        t.SetStylebox("focus", "Button", ring);
        foreach (var c in new[]
                 {
                     "font_color", "font_hover_color", "font_pressed_color", "font_focus_color",
                     "font_hover_pressed_color"
                 })
            t.SetColor(c, "Button", Chalk);

        // Menu item: big type, an orange bar on the left marks the selected one.
        t.SetTypeVariation("MenuItem", "Button");
        t.SetFontSize("font_size", "MenuItem", 44);
        var plain = new StyleBoxFlat
        {
            DrawCenter = false, BorderColor = new Color(Orange, 0), BorderWidthLeft = 6, ContentMarginLeft = 20,
            ContentMarginTop = 2, ContentMarginBottom = 2
        };
        var marked = (StyleBoxFlat)plain.Duplicate();
        marked.BorderColor = Orange;
        foreach (var s in new[] { "normal", "hover", "pressed" }) t.SetStylebox(s, "MenuItem", plain);
        t.SetStylebox("focus", "MenuItem", marked);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color", "font_hover_pressed_color" })
            t.SetColor(c, "MenuItem", Graphite);
        t.SetColor("font_pressed_color", "MenuItem", Orange);
        t.SetStylebox("disabled", "MenuItem", plain);
        t.SetColor("font_disabled_color", "MenuItem", Rule);

        // Text field: a pale strip with a graphite underline that turns orange while typing.
        var field = Box(new Color("F7F8F5"), 12, 8);
        field.BorderWidthBottom = 2;
        field.BorderColor = Graphite;
        var typing = (StyleBoxFlat)field.Duplicate();
        typing.BorderColor = Orange;
        t.SetStylebox("normal", "LineEdit", field);
        t.SetStylebox("focus", "LineEdit", typing);
        t.SetFont("font", "LineEdit", BodyMedium);
        t.SetFontSize("font_size", "LineEdit", 22);
        t.SetColor("font_color", "LineEdit", Graphite);
        t.SetColor("font_placeholder_color", "LineEdit", Steel);
        t.SetColor("caret_color", "LineEdit", Graphite);
        t.SetColor("selection_color", "LineEdit", new Color(Orange, 0.35f));

        // Segment: one of a row of choices; the chosen one is a graphite plate.
        t.SetTypeVariation("Segment", "Button");
        t.SetFontSize("font_size", "Segment", 20);
        t.SetStylebox("normal", "Segment", Box(new Color("DDE0DB"), 12, 3));
        t.SetStylebox("hover", "Segment", Box(new Color("CFD3CD"), 12, 3));
        t.SetStylebox("pressed", "Segment", Box(Graphite, 12, 3));
        t.SetStylebox("hover_pressed", "Segment", Box(Graphite, 12, 3));
        foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color" })
            t.SetColor(c, "Segment", Graphite);
        foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) t.SetColor(c, "Segment", Chalk);

        // Slider: a thin rule, graphite up to a square graphite grabber.
        StyleBoxFlat Track(Color c) => new() { BgColor = c, ContentMarginTop = 2, ContentMarginBottom = 2 };
        t.SetStylebox("slider", "HSlider", Track(Rule));
        t.SetStylebox("grabber_area", "HSlider", Track(Graphite));
        t.SetStylebox("grabber_area_highlight", "HSlider", Track(Graphite));
        t.SetStylebox("focus", "HSlider", ring);
        var grab = Image.CreateEmpty(12, 22, false, Image.Format.Rgba8);
        grab.Fill(Graphite);
        var grabTex = ImageTexture.CreateFromImage(grab);
        t.SetIcon("grabber", "HSlider", grabTex);
        t.SetIcon("grabber_highlight", "HSlider", grabTex);
        return t;
    }

    // A row of toggle buttons where exactly one is chosen.
    public static HBoxContainer Segments(string[] labels, int selected, System.Action<int> pick, out Button[] buttons)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 2);
        var group = new ButtonGroup();
        buttons = new Button[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var b = buttons[i] = new Button
            {
                Text = labels[i], ThemeTypeVariation = "Segment", ToggleMode = true, ButtonGroup = group,
                ButtonPressed = i == selected
            };
            b.Pressed += () => pick(index);
            row.AddChild(b);
        }

        return row;
    }
}