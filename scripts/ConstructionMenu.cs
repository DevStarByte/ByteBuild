using Godot;

// The site board for the current job. Draws a Construction; owns no game state, so it can later show the host's state on clients.
public partial class ConstructionMenu : PanelContainer
{
    public Construction Site;

    Label _company, _money, _day, _status, _blocked;
    CompanyLogo _logo;
    Control _offer;
    ScheduleChart _chart;

    public override void _Ready()
    {
        Theme = Ui.Theme;
        Position = new Vector2(20, 20);
        CustomMinimumSize = new Vector2(460, 0);
        AddThemeStyleboxOverride("panel", Ui.Box(Ui.Chalk, 24, 20));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 14);
        AddChild(box);

        var builder = new HBoxContainer();
        builder.AddThemeConstantOverride("separation", 10);
        builder.AddChild(_logo = new CompanyLogo { Company = Settings.Company, CustomMinimumSize = new Vector2(28, 28) });
        builder.AddChild(_company = Ui.Text("", Ui.BodyMedium, 15, Ui.Graphite));
        _company.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        box.AddChild(builder);

        var head = new HBoxContainer();
        var job = new VBoxContainer();
        job.AddThemeConstantOverride("separation", -2);
        job.AddChild(Ui.Text(Construction.JobName, Ui.Display, 32, Ui.Graphite));
        job.AddChild(Ui.Text(Construction.Address, Ui.Body, 15, Ui.Steel));
        job.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var bank = new VBoxContainer();
        bank.AddThemeConstantOverride("separation", -2);
        bank.AddChild(_money = Ui.Text("", Ui.Display, 32, Ui.Graphite));
        bank.AddChild(_day = Ui.Text("", Ui.Body, 15, Ui.Steel));
        _money.HorizontalAlignment = _day.HorizontalAlignment = HorizontalAlignment.Right;
        head.AddChild(job);
        head.AddChild(bank);
        box.AddChild(head);
        box.AddChild(new HSeparator());

        var offer = new VBoxContainer();
        offer.AddThemeConstantOverride("separation", 10);
        int upfront = (int)(Construction.ContractPrice * Construction.Upfront);
        offer.AddChild(Ui.Text($"Contract offer: ${Construction.ContractPrice:N0}", Ui.BodyMedium, 18, Ui.Graphite));
        var terms = Ui.Text($"You get ${upfront:N0} when you sign and ${Construction.ContractPrice - upfront:N0} at handover. "
            + "Each phase is paid when it starts.", Ui.Body, 15, Ui.Steel);
        terms.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        offer.AddChild(terms);
        var sign = new Button { Text = "Sign contract", SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        sign.Pressed += () => Site.Accept();
        offer.AddChild(sign);
        box.AddChild(_offer = offer);

        box.AddChild(_chart = new ScheduleChart { Site = Site });
        box.AddChild(_status = Ui.Text("", Ui.Body, 16, Ui.Graphite));

        _blocked = Ui.Text("", Ui.BodyMedium, 16, Ui.Graphite);
        _blocked.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _blocked.AddThemeStyleboxOverride("normal", Ui.Box(Ui.Orange, 12, 8));
        box.AddChild(_blocked);

        var help = Ui.Text("WASD to move, right-drag to rotate, wheel to zoom.\nR shows or hides roofs. Esc pauses.", Ui.Body, 13, Ui.Steel);
        box.AddChild(help);
    }

    public void Refresh(double day, string waitingFor = null)
    {
        _company.Text = Settings.Company.Name;
        _logo.QueueRedraw();
        _money.Text = $"${Site.Money:N0}";
        _day.Text = $"Day {(int)day + 1}";
        _offer.Visible = !Site.Started;

        _status.Visible = Site.Started;
        _status.Text = Site.Done
            ? $"Handed over. The final ${Construction.ContractPrice - (int)(Construction.ContractPrice * Construction.Upfront):N0} has been paid."
            : waitingFor != null ? $"{Site.Current.Name}: waiting for {waitingFor}"
            : $"{Site.Current.Name}, day {System.Math.Min((int)Site.PhaseDays + 1, (int)Site.Current.Days)} of {Site.Current.Days}";

        _blocked.Visible = Site.Blocked != null;
        if (Site.Blocked != null) _blocked.Text = $"Work stopped. {Site.Blocked} (${Site.Current.Cost:N0}).";
        _chart.QueueRedraw();
    }
}
