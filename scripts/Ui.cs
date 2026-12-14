using Godot;

// Shared look for every menu: a building-site board. Chalk board, graphite ink, steel for secondary text,
// and surveyor's marking orange used only for "now" and keyboard focus.
public static class Ui
{
    public static readonly Color Chalk = new("ECEEEA"), Graphite = new("2A2E31"), Steel = new("6E7780"),
        Rule = new("C9CDC8"), Orange = new("FF6B1A");

    public static readonly FontFile Body = Font("Barlow-Regular"), BodyMedium = Font("Barlow-Medium"),
        Display = Font("BarlowCondensed-SemiBold"), Condensed = Font("BarlowCondensed-Medium");

    static FontFile Font(string name) => GD.Load<FontFile>($"res://fonts/{name}.ttf");

    public static Label Text(string text, Font font, int size, Color color) => new()
    {
        Text = text,
        LabelSettings = new LabelSettings { Font = font, FontSize = size, FontColor = color, LineSpacing = 0 },
    };

    public static StyleBoxFlat Box(Color bg, float padX = 0, float padY = 0) => new()
    {
        BgColor = bg, ContentMarginLeft = padX, ContentMarginRight = padX, ContentMarginTop = padY, ContentMarginBottom = padY,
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
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" })
            t.SetColor(c, "Button", Chalk);

        // Menu item: big type, an orange bar on the left marks the selected one.
        t.SetTypeVariation("MenuItem", "Button");
        t.SetFontSize("font_size", "MenuItem", 44);
        var plain = new StyleBoxFlat { DrawCenter = false, BorderColor = new Color(Orange, 0), BorderWidthLeft = 6, ContentMarginLeft = 20, ContentMarginTop = 2, ContentMarginBottom = 2 };
        var marked = (StyleBoxFlat)plain.Duplicate();
        marked.BorderColor = Orange;
        foreach (var s in new[] { "normal", "hover", "pressed" }) t.SetStylebox(s, "MenuItem", plain);
        t.SetStylebox("focus", "MenuItem", marked);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color", "font_hover_pressed_color" })
            t.SetColor(c, "MenuItem", Graphite);
        t.SetColor("font_pressed_color", "MenuItem", Orange);
        return t;
    }
}
