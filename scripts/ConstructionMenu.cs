using System.Collections.Generic;
using System.Linq;
using Godot;

// The site board: company, bank and reputation; a decision card when an event needs an answer;
// a Jobs tab (current job, backlog, tenders to bid on) and a Crew tab (staff, overtime, job market).
// Draws a Career; the only state it keeps is what the player has picked on a tender card before bidding.
public partial class ConstructionMenu : PanelContainer
{
    public Career Career;
    public System.Action<int> ShowPlot; // move the camera to a plot

    Label _company, _money, _costs, _day, _standing, _rep, _backlog, _offersHead, _noOffers, _crewHead, _rate, _districts;
    Button _newTeam;
    CompanyLogo _logo;
    Control _jobsTab, _crewTab, _decision;
    VBoxContainer _offers, _staff, _market, _decisionBody;
    readonly List<SiteView> _siteViews = new();

    // The block for one team's job on the Jobs tab.
    class SiteView
    {
        public Control Root;
        public Label Name, Address, Status, Due, Blocked;
        public ScheduleChart Chart;
    }
    Button[] _overtime, _tabs;
    string _offersShown, _crewShown;
    Decision _decisionShown;
    readonly Dictionary<int, (int share, Quality quality)> _picks = new();
    readonly Dictionary<int, Label> _estimates = new();

    public override void _Ready()
    {
        Theme = Ui.Theme;
        // Full height on the left; the tabs scroll when there is more than fits.
        AnchorBottom = 1;
        OffsetLeft = 20;
        OffsetTop = 20;
        OffsetRight = 500;
        OffsetBottom = -20;
        AddThemeStyleboxOverride("panel", Ui.Box(Ui.Chalk, 24, 20));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        AddChild(box);

        var builder = new HBoxContainer();
        builder.AddThemeConstantOverride("separation", 10);
        builder.AddChild(_logo = new CompanyLogo { Company = Career.Company, CustomMinimumSize = new Vector2(28, 28) });
        builder.AddChild(_company = Ui.Text("", Ui.BodyMedium, 15, Ui.Graphite));
        _company.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _company.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        builder.AddChild(_rep = Ui.Text("", Ui.Body, 15, Ui.Steel));
        _rep.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        box.AddChild(builder);

        var head = new HBoxContainer();
        var left = new VBoxContainer();
        left.AddThemeConstantOverride("separation", -2);
        left.AddChild(Ui.Text(Career.City, Ui.Display, 32, Ui.Graphite));
        left.AddChild(_day = Ui.Text("", Ui.Body, 15, Ui.Steel));
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var bank = new VBoxContainer();
        bank.AddThemeConstantOverride("separation", -2);
        bank.AddChild(_money = Ui.Text("", Ui.Display, 32, Ui.Graphite));
        bank.AddChild(_costs = Ui.Text("", Ui.Body, 15, Ui.Steel));
        _money.HorizontalAlignment = _costs.HorizontalAlignment = HorizontalAlignment.Right;
        head.AddChild(left);
        head.AddChild(bank);
        box.AddChild(head);
        box.AddChild(_standing = Wrapped(15, Ui.Graphite)); // the race: value built by you and each rival

        // An event waiting for an answer: game time is stopped until one is picked.
        var decision = new PanelContainer();
        var dStyle = Ui.Box(new Color("FFF3EA"), 16, 12);
        dStyle.BorderWidthLeft = 5;
        dStyle.BorderColor = Ui.Orange;
        decision.AddThemeStyleboxOverride("panel", dStyle);
        decision.AddChild(_decisionBody = new VBoxContainer());
        _decisionBody.AddThemeConstantOverride("separation", 8);
        box.AddChild(_decision = decision);

        box.AddChild(Ui.Segments(new[] { "Jobs", "Crew" }, 0, i => { _jobsTab.Visible = i == 0; _crewTab.Visible = i == 1; }, out _tabs));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var tabs = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(tabs);
        box.AddChild(scroll);

        // ---- Jobs tab ----
        var jobs = new VBoxContainer();
        jobs.AddThemeConstantOverride("separation", 10);
        for (int t = 0; t < Career.MaxTeams; t++)
        {
            var v = new SiteView();
            var jobBox = new VBoxContainer();
            jobBox.AddThemeConstantOverride("separation", 8);
            var jobHead = new VBoxContainer();
            jobHead.AddThemeConstantOverride("separation", -2);
            jobHead.AddChild(v.Name = Ui.Text("", Ui.BodyMedium, 18, Ui.Graphite));
            jobHead.AddChild(v.Address = Ui.Text("", Ui.Body, 15, Ui.Steel));
            jobBox.AddChild(jobHead);
            jobBox.AddChild(v.Chart = new ScheduleChart());
            jobBox.AddChild(v.Status = Ui.Text("", Ui.Body, 16, Ui.Graphite));
            jobBox.AddChild(v.Due = Ui.Text("", Ui.BodyMedium, 16, Ui.Graphite));
            v.Blocked = Ui.Text("", Ui.BodyMedium, 16, Ui.Graphite);
            v.Blocked.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.Blocked.AddThemeStyleboxOverride("normal", Ui.Box(Ui.Orange, 12, 8));
            jobBox.AddChild(v.Blocked);
            jobBox.AddChild(new HSeparator());
            jobs.AddChild(v.Root = jobBox);
            _siteViews.Add(v);
        }
        jobs.AddChild(_backlog = Wrapped(15, Ui.Steel));

        jobs.AddChild(_districts = Wrapped(14, Ui.Graphite));
        jobs.AddChild(_offersHead = Ui.Text("", Ui.BodyMedium, 18, Ui.Graphite));
        _offersHead.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        jobs.AddChild(_noOffers = Ui.Text("No tenders right now. Clients call every few days.", Ui.Body, 15, Ui.Steel));
        jobs.AddChild(_offers = new VBoxContainer());
        _offers.AddThemeConstantOverride("separation", 8);
        var terms = Wrapped(13, Ui.Steel);
        terms.Text = "Rivals bid too; the best bid wins when the tender closes. Your reputation counts like a discount. "
                     + $"You get {Construction.UpfrontShare:P0} when you win and the rest as each phase is finished. Late costs {Career.LatePenalty:P0} of the price a day.";
        jobs.AddChild(terms);
        tabs.AddChild(_jobsTab = jobs);

        // ---- Crew tab ----
        var crew = new VBoxContainer { Visible = false };
        crew.AddThemeConstantOverride("separation", 10);
        var crewTop = new HBoxContainer();
        crewTop.AddChild(_crewHead = Ui.Text("", Ui.BodyMedium, 18, Ui.Graphite));
        _crewHead.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        crewTop.AddChild(Ui.Segments(new[] { "Normal hours", "Overtime" }, 0, i => Career.Overtime = i == 1, out _overtime));
        crew.AddChild(crewTop);
        crew.AddChild(_rate = Wrapped(14, Ui.Steel));
        crew.AddChild(_staff = new VBoxContainer());
        _staff.AddThemeConstantOverride("separation", 4);
        crew.AddChild(new HSeparator());
        crew.AddChild(Ui.Text("Job market", Ui.BodyMedium, 18, Ui.Graphite));
        crew.AddChild(_market = new VBoxContainer());
        _market.AddThemeConstantOverride("separation", 4);
        crew.AddChild(new HSeparator());
        _newTeam = new Button { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _newTeam.Pressed += () => Career.AddTeam();
        crew.AddChild(_newTeam);
        var teamNote = Wrapped(13, Ui.Steel);
        teamNote.Text = $"Each team runs its own site with its own machines and builds one building at a time. Up to {Career.MaxTeams} teams.";
        crew.AddChild(teamNote);
        var marketNote = Wrapped(13, Ui.Steel);
        marketNote.Text = $"New people every three days. Up to {Career.MaxStaff} on the crew. Letting someone go costs three days' wages.";
        crew.AddChild(marketNote);
        tabs.AddChild(_crewTab = crew);

        box.AddChild(new HSeparator());
        box.AddChild(Wrapped(13, Ui.Steel));
        ((Label)box.GetChild(box.GetChildCount() - 1)).Text = "WASD to move, right-drag to rotate, wheel to zoom. R shows or hides roofs. Esc pauses.";
    }

    public void ShowTab(int i) // dev screenshots
    {
        _tabs[i].ButtonPressed = true;
        _tabs[i].EmitSignal(BaseButton.SignalName.Pressed);
    }

    static Label Wrapped(int size, Color color)
    {
        var l = Ui.Text("", Ui.Body, size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return l;
    }

    public void Refresh(System.Func<Site, string> waitingFor)
    {
        _company.Text = Career.Company.Name;
        _logo.Company = Career.Company;
        _logo.QueueRedraw();
        _money.Text = $"${Career.Money:N0}";
        _money.LabelSettings.FontColor = Career.Money < 0 ? Ui.Orange : Ui.Graphite;
        _rep.Text = $"Reputation {Career.Reputation}";
        _costs.Text = Career.Sandbox ? "Sandbox" : $"Wages ${Career.DailyWages:N0} a day";
        var deciding = Career.Town.Deciding;
        _day.Text = $"Day {(int)Career.Day + 1}" + (deciding != null && deciding != Career ? $" · waiting for {deciding.Company.Name} to decide" : "");
        _standing.Text = $"Value built: you {Career.Short(Career.BuiltValue)} · "
                         + string.Join(" · ", Career.Town.Companies.Where(c => c != Career).Select(c => $"{c.Company.Name.Split(' ')[0]} {Career.Short(c.BuiltValue)}")
                             .Concat(Career.RivalValue.Select(r => $"{r.Key.Split(' ')[0]} {Career.Short(r.Value)}")));
        _overtime[Career.Overtime ? 1 : 0].ButtonPressed = true;

        var next = Enumerable.Range(0, Career.Districts.Length).FirstOrDefault(d => !Career.Open[d]);
        _districts.Visible = next > 0;
        if (next > 0)
        {
            var d = Career.Districts[next];
            _districts.Text = $"Next district: {d.Name}, clients pay about {d.Budget - 1:P0} more. Opens at {d.OpensAtBuilt} buildings built "
                              + $"(you have {Career.Built}) and reputation {d.OpensAtRep} (you have {Career.Reputation}).";
        }

        RefreshDecision();
        RefreshJob(waitingFor);
        RefreshOffers();
        RefreshCrew();
    }

    void RefreshDecision()
    {
        _decision.Visible = Career.Pending != null;
        if (Career.Pending == _decisionShown) return;
        _decisionShown = Career.Pending;
        Clear(_decisionBody);
        if (_decisionShown == null) return;
        _decisionBody.AddChild(Ui.Text(_decisionShown.Title, Ui.Display, 26, Ui.Graphite));
        var text = Wrapped(15, Ui.Graphite);
        text.Text = _decisionShown.Text + " Time is stopped until you decide.";
        _decisionBody.AddChild(text);
        for (int i = 0; i < _decisionShown.Choices.Length; i++)
        {
            int index = i;
            var b = new Button { Text = _decisionShown.Choices[i].Label, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
            b.Pressed += () => Career.Decide(index);
            _decisionBody.AddChild(b);
        }
    }

    void RefreshJob(System.Func<Site, string> waitingFor)
    {
        for (int t = 0; t < _siteViews.Count; t++)
        {
            var v = _siteViews[t];
            var site = t < Career.Sites.Count ? Career.Sites[t] : null;
            var job = site?.Job;
            v.Root.Visible = site != null && (job != null || Career.Sites.Count > 1);
            if (site == null) continue;
            string team = Career.Sites.Count > 1 ? $"{site.Name}: " : "";
            v.Chart.Visible = v.Status.Visible = v.Due.Visible = job != null;
            v.Blocked.Visible = job?.Blocked != null;
            if (job == null)
            {
                v.Name.Text = $"{team}free";
                v.Address.Text = "Win a tender to give this team work.";
                continue;
            }
            v.Name.Text = $"{team}{job.JobName} for {job.Client}";
            v.Address.Text = $"{job.Address} · {Construction.QualityNames[(int)job.Quality].ToLower()} materials · ${job.Price:N0}";
            v.Chart.Site = job;
            v.Chart.QueueRedraw();
            string waiting = waitingFor(site);
            v.Status.Text = job.Done ? "Finished: waiting for the client's inspection"
                : Career.Stalled(site) ? $"{job.Current.Name}: work stopped"
                : waiting != null ? $"{job.Current.Name}: waiting for {waiting}"
                : $"{job.Current.Name}, {job.Progress:P0} · team pace {Career.WorkRate(site):0.00}×";
            double left = site.Due - Career.Day;
            v.Due.Text = left >= 0 ? $"Due on day {(int)site.Due + 1}, {left:0.#} days left" : $"Late by {-left:0.#} days: −${job.Price * Career.LatePenalty:N0} a day";
            v.Due.LabelSettings.FontColor = left < 2 ? Ui.Orange : Ui.Graphite;
            if (job.Blocked != null) v.Blocked.Text = $"Work stopped. {job.Blocked} (${job.CurrentCost:N0}).";
        }
        _backlog.Visible = Career.Backlog.Count > 0;
        _backlog.Text = "Waiting for a free team: " + string.Join("; ", Career.Backlog.Select(c => $"{c.Job.Address} for {c.Job.Client}, due day {(int)c.Due + 1}"));
    }

    // Tender cards are rebuilt only when the tenders or bids change, so buttons keep hover and focus.
    void RefreshOffers()
    {
        _offersHead.Text = Career.CanBid ? "Tenders" : "Tenders: every team has work and the waiting list is full";
        _noOffers.Visible = Career.Offers.Count == 0;
        string key = string.Join(",", Career.Offers) + "|" + string.Join(",", Career.Bids) + Career.CanBid;
        if (key == _offersShown)
        {
            foreach (var o in Career.Offers)
                if (_estimates.TryGetValue(o.Plot, out var l)) l.Text = Estimate(o);
            return;
        }
        _offersShown = key;
        Clear(_offers);
        _estimates.Clear();
        foreach (var o in Career.Offers) _offers.AddChild(Card(o));
    }

    Control Card(Offer o)
    {
        var card = new PanelContainer();
        card.AddThemeStyleboxOverride("panel", Ui.Box(new Color("F7F8F5"), 14, 10));
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 6);
        var top = new HBoxContainer();
        var who = Ui.Text(o.Client, Ui.BodyMedium, 17, Ui.Graphite);
        who.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        top.AddChild(who);
        top.AddChild(Ui.Text($"budget ${o.Budget:N0}", Ui.Display, 22, Ui.Graphite));
        col.AddChild(top);
        col.AddChild(Ui.Text($"{BuildingType.All[o.Type].Name}, {Career.Address(o.Plot)}. Build in {o.Days} days.", Ui.Body, 15, Ui.Steel));

        var bid = Career.BidFor(o.Plot);
        var estimate = Wrapped(14, Ui.Steel);
        _estimates[o.Plot] = estimate;
        if (bid != null)
        {
            col.AddChild(Ui.Text($"Your bid: ${bid.Price:N0}, {Construction.QualityNames[(int)bid.Quality].ToLower()} materials", Ui.BodyMedium, 15, Ui.Graphite));
            col.AddChild(estimate);
            var withdraw = new Button { Text = "Withdraw bid", ThemeTypeVariation = "Segment", SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
            withdraw.Pressed += () => Career.WithdrawBid(bid);
            col.AddChild(withdraw);
        }
        else if (Career.CanBid)
        {
            if (!_picks.ContainsKey(o.Plot)) _picks[o.Plot] = (1, Quality.Standard);
            var pick = _picks[o.Plot];
            col.AddChild(Labelled("Bid", Ui.Segments(Career.BidSteps.Select(s => $"{s:P0}").ToArray(), pick.share,
                i => _picks[o.Plot] = (i, _picks[o.Plot].quality), out _)));
            col.AddChild(Labelled("Materials", Ui.Segments(Construction.QualityNames, (int)pick.quality,
                i => _picks[o.Plot] = (_picks[o.Plot].share, (Quality)i), out _)));
            col.AddChild(estimate);
            var buttons = new HBoxContainer();
            buttons.AddThemeConstantOverride("separation", 8);
            var place = new Button { Text = "Place bid" };
            place.Pressed += () => Career.PlaceBid(o, Career.BidSteps[_picks[o.Plot].share], _picks[o.Plot].quality);
            var look = new Button { Text = "Show plot", ThemeTypeVariation = "Segment" };
            look.Pressed += () => ShowPlot(o.Plot);
            buttons.AddChild(place);
            buttons.AddChild(look);
            col.AddChild(buttons);
        }
        else col.AddChild(estimate);
        estimate.Text = Estimate(o);
        card.AddChild(col);
        return card;
    }

    static Control Labelled(string label, Control c)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        var l = Ui.Text(label, Ui.Body, 14, Ui.Steel);
        l.CustomMinimumSize = new Vector2(72, 0);
        l.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(l);
        row.AddChild(c);
        return row;
    }

    // What the picked bid would earn, and how likely it is to beat the rival's bid.
    string Estimate(Offer o)
    {
        var bid = Career.BidFor(o.Plot);
        (int share, Quality quality) pick = _picks.GetValueOrDefault(o.Plot, (1, Quality.Standard));
        int price = bid?.Price ?? (int)(o.Budget * Career.BidSteps[pick.share] / 1000) * 1000;
        var quality = bid?.Quality ?? pick.quality;
        int cost = new Construction { Quality = quality }.TotalCost;
        return $"${price:N0} − ${cost:N0} materials = ${price - cost:N0} before wages. Win chance {Career.WinChance(price, o.Budget):P0}. Closes in {o.Closes - Career.Day:0.#} days.";
    }

    void RefreshCrew()
    {
        int present = Career.Staff.Count(e => e.Present(Career.Day));
        _crewHead.Text = $"Crew: {Career.Staff.Count} people";
        _rate.Text = string.Join(" · ", Career.Sites.Select(site => $"{site.Name} pace {Career.WorkRate(site):0.00}×")) + $". Wages ${Career.DailyWages:N0} a day."
                     + (Career.Overtime ? $" Overtime: {Career.OvertimeSpeed:0.#}× faster, {Career.OvertimePay:0.#}× pay, moods drop every day." : "");
        _newTeam.Visible = Career.Sites.Count < Career.MaxTeams;
        _newTeam.Text = $"Found team {(char)('A' + Career.Sites.Count)} (−${Career.TeamCost:N0}, foreman ${Career.ForemanWage}/day)";
        string key = string.Join(",", Career.Staff.Select(e => $"{e.Name}{e.Wage}{(int)e.Mood / 5}{e.Present(Career.Day)}{e.Team}"))
                     + "|" + string.Join(",", Career.Market.Select(e => e.Name + e.Wage)) + Career.Staff.Count + Career.Sites.Count;
        if (key == _crewShown) return;
        _crewShown = key;
        Clear(_staff);
        Clear(_market);
        foreach (var site in Career.Sites)
        {
            if (Career.Sites.Count > 1) _staff.AddChild(Ui.Text(site.Name, Ui.BodyMedium, 15, Ui.Steel));
            foreach (var e in Career.TeamOf(site.Team).ToList())
            {
                var row = Row(e, e.Present(Career.Day) ? $"mood {e.Mood:0}" : $"hurt, back day {(int)e.AwayUntil + 1}",
                    e.Mood < 35, $"Let go (−${Career.Severance(e):N0})", () => Career.Fire(e), true);
                if (Career.Sites.Count > 1) // move people between teams
                    row.AddChild(Ui.Segments(Career.Sites.Select(x => ((char)('A' + x.Team)).ToString()).ToArray(), e.Team, i => Career.Assign(e, i), out _));
                _staff.AddChild(row);
            }
        }
        foreach (var e in Career.Market)
            _market.AddChild(Row(e, "looking for work", false, "Hire", () => Career.Hire(e), Career.Staff.Count < Career.MaxStaff));
    }

    static HBoxContainer Row(Employee e, string state, bool warn, string action, System.Action act, bool enabled)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        var name = Ui.Text(e.Name, Ui.BodyMedium, 16, Ui.Graphite);
        name.CustomMinimumSize = new Vector2(64, 0);
        row.AddChild(name);
        row.AddChild(Ui.Text(new string('●', e.Skill) + new string('○', 5 - e.Skill), Ui.Body, 14, Ui.Graphite));
        var info = Ui.Text($"${e.Wage}/day · {state}", Ui.Body, 14, warn ? Ui.Orange : Ui.Steel);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(info);
        var b = new Button { Text = action, ThemeTypeVariation = "Segment", Disabled = !enabled };
        b.Pressed += act;
        row.AddChild(b);
        return row;
    }

    // Remove now, free after this frame: the button that triggered a rebuild may still be handling its press.
    static void Clear(Node parent)
    {
        foreach (var c in parent.GetChildren())
        {
            parent.RemoveChild(c);
            c.QueueFree();
        }
    }
}
