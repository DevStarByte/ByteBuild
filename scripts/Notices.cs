using Godot;

// Short notes, top right, for what just happened on site. Watches a Construction and posts on each change.
public partial class Notices : VBoxContainer
{
    public Construction Site;

    const int MaxShown = 4;
    int _phase;
    bool _started, _paid, _done;
    string _blocked;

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
        int upfront = (int)(Construction.ContractPrice * Construction.Upfront);
        if (Site.Started && !_started) { _started = true; Post("Contract signed", $"${upfront:N0} received"); }
        for (; _phase < Site.PhaseIndex; _phase++) { Post($"{Construction.HousePhases[_phase].Name} finished"); _paid = false; }
        if (Site.PhasePaid && !_paid) { _paid = true; Post($"{Site.Current.Name} started", $"${Site.Current.Cost:N0} paid"); }
        if (Site.Done && !_done) { _done = true; Post("House handed over", $"${Construction.ContractPrice - upfront:N0} received"); }
        if (Site.Blocked != _blocked)
        {
            _blocked = Site.Blocked;
            if (_blocked != null) Post("Work stopped", _blocked, alert: true);
        }
    }

    void Post(string title, string detail = null, bool alert = false)
    {
        if (GetChildCount() >= MaxShown) GetChild(0).Free();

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
