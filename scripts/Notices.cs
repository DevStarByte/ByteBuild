using Godot;

// Short notes, top right, for what just happened: posts whatever the Career reports.
public partial class Notices : VBoxContainer
{
    public Career Career;

    const int MaxShown = 4;

    public override void _Ready()
    {
        Theme = Ui.Theme;
        AnchorLeft = AnchorRight = 1;
        OffsetLeft = -320;
        OffsetRight = -20;
        OffsetTop = 74;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 8);
    }

    public void Watch()
    {
        foreach (var (title, detail, alert) in Career.Events) Post(title, detail, alert);
        Career.Events.Clear();
    }

    void Post(string title, string detail = null, bool alert = false)
    {
        if (GetChildCount() >= MaxShown) // oldest card goes: detach now, free after this frame (its fade tween may be running)
        {
            var oldest = GetChild(0);
            RemoveChild(oldest);
            oldest.QueueFree();
        }

        var card = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0) };
        var style = Ui.Box(Ui.Chalk, 14, 9);
        style.BorderWidthLeft = 5;
        style.BorderColor = alert ? Ui.Orange : Ui.Graphite;
        card.AddThemeStyleboxOverride("panel", style);
        var text = new VBoxContainer();
        text.AddThemeConstantOverride("separation", 0);
        text.AddChild(Ui.Text(title, Ui.BodyMedium, 16, Ui.Graphite));
        if (detail != null) text.AddChild(Ui.Text(detail, Ui.Body, 14, Ui.Steel));
        card.AddChild(text);
        AddChild(card);

        var t = card.CreateTween();
        t.TweenProperty(card, "modulate:a", 1f, 0.2);
        t.TweenInterval(alert ? 8 : 4);
        t.TweenProperty(card, "modulate:a", 0f, 0.5);
        t.TweenCallback(Callable.From(card.QueueFree));
    }
}