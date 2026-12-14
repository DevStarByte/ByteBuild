using System.Collections.Generic;
using System.Linq;
using Godot;

// The city: the career, every plot's house in every district, rival builds, and one site rig per team
// (machines, crew, pallets) that moves to whichever plot that team is building.
public partial class Main : Node3D
{
    const double DefaultDaySeconds = 600; // 1 in-game day = 10 real minutes
    double _daySeconds = DefaultDaySeconds;

    Career _career;
    readonly List<House> _houses = new();     // one per plot
    readonly List<Label3D> _labels = new();   // plot signs floating above each free or rival plot
    readonly List<Node3D> _forSale = new();
    readonly List<Label3D> _districtSigns = new();
    readonly Dictionary<int, Crew> _rivalCrews = new(); // a small crew on every site a rival is building
    readonly Dictionary<(int company, int team), SiteRig> _rigs = new(); // one per team of every company
    int _speedShown = 1; // multiplayer: the speed last shared, to tell a click here from a change made elsewhere
    StrategyCamera _camera;
    bool _ended;
    int _savedDay = -1;
    string SaveFile = "user://career.json";
    CanvasLayer _hud;
    ConstructionMenu _menu;
    SpeedBar _speed;
    Notices _notices;
    Minimap _minimap;
    GameMenu _gameMenu;

    public override void _Ready()
    {
        if (OS.GetCmdlineUserArgs().Contains("--balance"))
        {
            foreach (var (name, share, q, careful, grow) in new[]
                     {
                         ("lowball, cheap, everything", 0.9, Quality.Cheap, false, false), ("budget, standard, careful", 1.0, Quality.Standard, true, false),
                         ("lowball, standard, careful", 0.9, Quality.Standard, true, false), ("budget, careful, grows teams", 1.0, Quality.Standard, true, true),
                         ("lowball, careful, grows teams", 0.9, Quality.Standard, true, true), ("110%, premium, grows teams", 1.1, Quality.Premium, true, true),
                     })
                GD.Print($"{name,-30} " + Career.Balance(40, share, q, careful, grow));
            GetTree().Quit();
            return;
        }

        if (OS.GetCmdlineUserArgs().Contains("--selftest"))
        {
            Construction.SelfCheck();
            Crew.SelfCheck();
            Company.SelfCheck();
            Career.SelfCheck();
            Town.SelfCheck();
            Net.SelfCheck();
            SaveGame.SelfCheck();
            GD.Print("selftest OK");
            GetTree().Quit();
            return;
        }

        // Dev override for testing only, e.g. BYTEBUILD_DAY_SECONDS=5
        if (double.TryParse(System.Environment.GetEnvironmentVariable("BYTEBUILD_DAY_SECONDS"), out var s) && s > 0)
            _daySeconds = s;

        var shot = System.Environment.GetEnvironmentVariable("BYTEBUILD_SHOT")?.Split(' ');
        if (shot != null) SaveFile = "user://career-dev.json"; // dev screenshots never touch the player's save
        int.TryParse(System.Environment.GetEnvironmentVariable("BYTEBUILD_SEED"), out var seed); // dev: pick the city for autoplay
        bool online = Net.Online && (shot == null || shot[0] == "net");
        if (online) _career = Net.I.StartTown(); // a multiplayer game: the town the lobby agreed on
        else _career = new Career(shot != null ? seed + 1 : (int)Time.GetTicksUsec()) { Company = Settings.Company }; // dev shots get the same street every time

        BuildWorld();
        AddChild(_hud = new CanvasLayer());
        _hud.AddChild(_menu = new ConstructionMenu
        {
            Career = _career,
            ShowPlot = Focus,
        });
        _hud.AddChild(_speed = new SpeedBar());
        _hud.AddChild(_notices = new Notices { Career = _career });
        _hud.AddChild(_minimap = new Minimap { Career = _career, CameraAt = () => _camera.Position, GoTo = p => _camera.Target = p });
        AddChild(_camera = new StrategyCamera { Position = new Vector3(0, 0, 4) });

        // Dev only: BYTEBUILD_SHOT="<phase> <progress> <file.png> [waitSeconds] [noroof] [close]" renders that stage to a PNG and quits;
        // BYTEBUILD_SHOT="<menu|company|pause|settings|summary|street> <file.png> [waitSeconds]" renders that board or the street.
        if (shot == null) Settings.Load(); // dev shots keep default settings so they stay comparable
        if (shot == null || Boards.Contains(shot[0]) || shot[0] == "net")
        {
            _hud.Visible = online;
            AddChild(_gameMenu = new GameMenu
            {
                Online = online,
                Builder = _career.Company,
                Started = () =>
                {
                    _hud.Visible = true;
                    if (_gameMenu.Sandbox) _career.StartSandbox();
                },
                Summary = PauseSummary,
                Continue = FileAccess.FileExists(SaveFile) ? LoadGame : null, // dev shots see only their own save
            });
        }

        if (online) Net.I.Lost = () =>
        {
            _ended = true;
            _gameMenu.ShowEnd("The host left", $"The game ended on day {(int)_career.Day + 1}. You built {_career.Built} buildings worth {Career.Short(_career.BuiltValue)}.");
        };
        if (shot?[0] == "net") Callable.From(() => NetTest(shot)).CallDeferred(); // after the scene is set up: Net joins the root
        else if (shot != null) TakeShot(shot);
    }

    void LoadGame()
    {
        try
        {
            _career = Career.Load(SaveGame.FromJson(FileAccess.GetFileAsString(SaveFile)), (int)Time.GetTicksUsec());
        }
        catch (System.Exception e) // a broken or old save must not crash the game; start fresh instead
        {
            GD.PushWarning($"Could not load {SaveFile}: {e.Message}");
        }
        _savedDay = (int)_career.Day;
        _menu.Career = _career;
        _notices.Career = _career;
        _minimap.Career = _career;
        _gameMenu.Builder = _career.Company;
        _hud.Visible = true;
    }

    // Once a game day, when no question is waiting (a waiting decision holds code and can't be saved).
    void AutoSave()
    {
        if (Net.Online || _career.Pending != null || (int)_career.Day == _savedDay) return; // a multiplayer game isn't saved
        _savedDay = (int)_career.Day;
        using var f = FileAccess.Open(SaveFile, FileAccess.ModeFlags.Write);
        f?.StoreString(_career.Save().ToJson());
    }

    // Dev only: BYTEBUILD_SHOT="auto <folder>" plays a whole game in the real scene with a careful, growing strategy,
    // saves a city picture every 40 game days and the end board, prints progress, then quits.
    void Autoplay(string folder)
    {
        _hud.Visible = true;
        _speed.Set(3);
        _gameMenu.Dismiss();
        _camera.Distance = 190;
        _camera.Position = new Vector3(0, 0, -70);
        int shots = 0;
        double endedAt = -1;
        var pilot = new Node { ProcessMode = ProcessModeEnum.Always }; // keeps going while a board pauses the game
        AddChild(pilot);
        pilot.SetProcess(true);
        var timer = new Timer { WaitTime = 0.05, Autostart = true, ProcessMode = ProcessModeEnum.Always };
        pilot.AddChild(timer);
        timer.Timeout += () =>
        {
            var c = _career;
            if (_ended)
            {
                if (endedAt < 0) endedAt = Time.GetTicksMsec();
                if (Time.GetTicksMsec() - endedAt < 1500) return; // let the end board draw
                GetViewport().GetTexture().GetImage().SavePng($"{folder}/end.png");
                GD.Print($"END day {c.Day:0} built {c.Built} worth {Career.Short(c.BuiltValue)} rivals {string.Join(",", c.RivalValue.Values.Select(Career.Short))} rep {c.Reputation} money {c.Money} teams {c.Sites.Count} bankrupt {c.Bankrupt} won {c.Won}");
                GetTree().Quit();
                return;
            }
            if (GetTree().Paused) { _gameMenu.Dismiss(); return; } // a handover summary
            if (c.Pending != null) c.Decide(c.Money > 30_000 ? 1 : 0);
            if (c.Sites.Count < Career.MaxTeams && c.Backlog.Count > 0 && c.Money > 150_000 && c.AddTeam())
                for (int k = 0; k < c.Staff.Count; k++) c.Assign(c.Staff[k], k % c.Sites.Count);
            if (c.Staff.Count < 5 * c.Sites.Count && c.Money > 40_000 && c.Market.OrderByDescending(e => e.Skill).FirstOrDefault(e => e.Skill >= 3) is { } good) c.Hire(good);
            foreach (var o in c.Offers.ToList())
                if (c.FreeOn() + BuildingType.All[o.Type].PlannedDays + 1 <= c.Day + o.Days) c.PlaceBid(o, 0.9, Quality.Standard);
            if (c.Day >= (shots + 1) * 40)
            {
                shots++;
                GetViewport().GetTexture().GetImage().SavePng($"{folder}/day{shots * 40}.png");
                GD.Print($"day {c.Day:0} built {c.Built} worth {Career.Short(c.BuiltValue)} rivals {string.Join(",", c.RivalValue.Values.Select(Career.Short))} rep {c.Reputation} money {c.Money} teams {c.Sites.Count} staff {c.Staff.Count} open {string.Join("", c.Open.Select(x => x ? 1 : 0))}");
            }
        };
    }

    // Dev only: BYTEBUILD_SHOT="net host|join|coop <seconds>" plays a multiplayer game against another copy on this computer:
    // host waits for a player and starts, join/coop connect to 127.0.0.1 (coop picks the host's team). Both bid on every
    // tender, then print what they see and quit, so the two outputs can be compared.
    void NetTest(string[] a)
    {
        var net = Net.Get(GetTree());
        double seconds = a.Length > 2 ? double.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) : 30;
        var timer = new Timer { WaitTime = 0.2, Autostart = true, ProcessMode = ProcessModeEnum.Always };
        AddChild(timer);
        if (!Net.Online)
        {
            // BYTEBUILD_NET_DIR=<folder>: swap invite and reply codes through files there, like two friends in a chat
            // (join with "direct"; BYTEBUILD_NET_V4=1 drops the IPv6 address from the invite to test IPv4 alone).
            var dir = System.Environment.GetEnvironmentVariable("BYTEBUILD_NET_DIR");
            bool letIn = false, joined = false, replied = false;
            if (a[1] == "host") net.HostLobby();
            else if (a[1] != "direct") net.Join("127.0.0.1");
            timer.Timeout += () =>
            {
                if (dir != null && a[1] == "host" && net.InviteCode != null && !System.IO.File.Exists($"{dir}/invite.txt"))
                    System.IO.File.WriteAllText($"{dir}/invite.txt", net.InviteCode);
                if (dir != null && a[1] == "host" && !letIn && System.IO.File.Exists($"{dir}/reply.txt"))
                {
                    letIn = true;
                    net.LetIn(System.IO.File.ReadAllText($"{dir}/reply.txt"));
                    GD.Print("host: let in");
                }
                if (a[1] == "direct" && !joined && System.IO.File.Exists($"{dir}/invite.txt"))
                {
                    joined = true;
                    var invite = Punch.Decode(System.IO.File.ReadAllText($"{dir}/invite.txt"));
                    if (System.Environment.GetEnvironmentVariable("BYTEBUILD_NET_V4") != null) invite = invite with { V6 = null };
                    GD.Print($"join: invite v4 {invite.V4 != null} v6 {invite.V6 != null}");
                    net.Join(Punch.Encode(invite));
                }
                if (a[1] == "direct" && !replied && net.ReplyCode != null)
                {
                    replied = true;
                    System.IO.File.WriteAllText($"{dir}/reply.txt", net.ReplyCode);
                }
                if (net.Status != null && Engine.GetProcessFrames() % 50 == 0) GD.Print($"{a[1]}: {net.Status}");
                if (a[1] == "coop" && net.Self is { Team: not 0 }) net.PickTeam(0);
                if (a[1] == "host" && net.Players.Count >= 2 && (System.Environment.GetEnvironmentVariable("BYTEBUILD_NET_COOP") == null || net.TeamsInUse.Count == 1))
                    net.Start();
            };
            return;
        }
        _gameMenu.Dismiss();
        if (a[1] == "host") _speed.Set(3);
        double end = Time.GetTicksMsec() + seconds * 1000;
        timer.Timeout += () =>
        {
            var c = _career;
            if (c.Pending != null) c.Decide(0);
            foreach (var o in c.Offers.ToList())
                if (c.BidFor(o.Plot) == null) c.PlaceBid(o, a[1] == "host" ? 1.0 : 0.9, Quality.Standard);
            if (c.Market.FirstOrDefault(e => e.Skill >= 4) is { } good && c.Staff.Count < 8) c.Hire(good);
            if (Time.GetTicksMsec() < end) return;
            GD.Print($"NET {a[1]} day {(int)c.Day} speed {_speed.Index} me={c.Company.Name} " + string.Join(" | ", c.Town.Companies.Select(x =>
                $"{x.Company.Name}: ${x.Money} built {x.Built} jobs {x.Sites.Count(s => s.Job != null)}+{x.Backlog.Count} bids {x.Bids.Count} staff {x.Staff.Count}"))
                + $" | plots mine {c.Plots.Count(p => p.Owner == PlotOwner.Player && p.Company == c.Index)} others {c.Plots.Count(p => p.Owner == PlotOwner.Player && p.Company != c.Index)} rival {c.Plots.Count(p => p.Owner == PlotOwner.Rival)}");
            if (a.Length > 3) GetViewport().GetTexture().GetImage().SavePng(a[3]);
            net.Leave();
            GetTree().Quit();
        };
    }

    string PauseSummary()
    {
        var jobs = _career.Sites.Where(s => s.Job != null).Select(s => $"{s.Job.Address}: {(s.Job.Done ? "done" : $"{s.Job.Current.Name} {s.Job.Progress:P0}")}").ToList();
        return $"Day {(int)_career.Day + 1}, ${_career.Money:N0} in the bank, reputation {_career.Reputation}. "
               + (jobs.Count == 0 ? "No job on site." : string.Join("; ", jobs) + ".")
               + $" You built {_career.Built} buildings worth {Career.Short(_career.BuiltValue)}. " + Standings() + ".";
    }

    // Everyone else in the race: other companies, then the AI rivals.
    string Standings() => string.Join(", ", _career.Town.Companies.Where(c => c != _career).Select(c => $"{c.Company.Name} {c.Built} ({Career.Short(c.BuiltValue)}{(c.Bankrupt ? ", bankrupt" : "")})")
        .Concat(_career.RivalHouses.Select(r => $"{r.Key} {r.Value} ({Career.Short(_career.RivalValue[r.Key])})")));

    SiteRig Rig(Career company, Site site)
    {
        if (_rigs.TryGetValue((company.Index, site.Team), out var rig)) return rig;
        rig = new SiteRig
        {
            Team = site.Team, Position = new Vector3(0, 0, -1000), // out of sight until its first job
            Vest = company == _career ? null : CompanyLogo.Palette[Mathf.Clamp(company.Company.Color, 0, CompanyLogo.Palette.Length - 1)],
        };
        AddChild(rig);
        _rigs[(company.Index, site.Team)] = rig;
        return rig;
    }

    // The town's fixed geography, shared by the world and the minimap.
    public static readonly float[] Avenues = { -100, 0, 100 };
    public const float QuayZ = -160;
    public static readonly Rect2 ParkArea = new(108, -150, 92, 180);
    public static float RiverX(float z) => -138 + 10 * Mathf.Sin(z / 45) + 5 * Mathf.Sin(z / 17); // west of town, winding north into the harbour
    public const float RiverWidth = 16;

    // A plot's building sits back from the street by its setback: further from the road on either side.
    static Vector3 BuildingAt(Plot p) => new(p.X, 0, p.Z - (p.Across ? -1 : 1) * p.Setback);

    void Focus(int plot) => _camera.Target = new Vector3(_career.Plots[plot].X, 0, _career.Plots[plot].Z + (_career.Plots[plot].Across ? -4 : 4));

    static readonly string[] Boards = { "lobby", "menu", "company", "pause", "settings", "summary", "street", "auto", "end", "clicks" };

    async void TakeShot(string[] a)
    {
        if (Boards.Contains(a[0]))
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (a[0] == "pause") _gameMenu.ShowPause();
            if (a[0] == "end") _gameMenu.ShowEnd($"Top builder of {Career.City}", "Millbrook is built up on day 54. You built 8 buildings; Ironclad Construction 5, Hartley & Sons 2.");
            if (a[0] == "menu" && a.Contains("press")) // dev: press the focused title item (Continue when a save exists)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                (GetViewport().GuiGetFocusOwner() as Button)?.EmitSignal(BaseButton.SignalName.Pressed);
            }
            if (a[0] == "company") _gameMenu.ShowCompany();
            if (a[0] == "lobby") // dev: Multiplayer, Host a game
                foreach (var text in new[] { "Multiplayer", "Host a game" })
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    _gameMenu.FindChildren("*", nameof(Button), true, false).OfType<Button>().First(x => x.Text == text && x.IsVisibleInTree()).EmitSignal(BaseButton.SignalName.Pressed);
                }
            if (a[0] == "settings") _gameMenu.ShowSettings(_gameMenu.ShowPause);
            if (a[0] == "summary")
            {
                var job = new Construction { Price = 190_000, Client = "The Novak family", Address = _career.Address(3) };
                job.Accept();
                job.Advance(100);
                _gameMenu.ShowSummary(new Handover(job, 14.2, 1, 5_700, -5, 0));
            }
            if (a[0] == "clicks") // dev: click through New game, Start building and a summary's Back button like a player
            {
                async System.Threading.Tasks.Task Click(string text)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    var b = _gameMenu.FindChildren("*", nameof(Button), true, false).OfType<Button>().First(x => x.Text == text && x.IsVisibleInTree());
                    GD.Print($"click {text}");
                    b.EmitSignal(BaseButton.SignalName.Pressed);
                }
                await Click("New game");
                await Click("Start building");
                for (int i = 0; i < 3; i++)
                {
                    var job = new Construction { Price = 190_000, Client = "The Novak family", Address = _career.Address(3) };
                    _gameMenu.ShowSummary(new Handover(job, 14.2, 0, 0, 10, 0));
                    await Click("Back to the street");
                }
                for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                GetViewport().GetTexture().GetImage().SavePng(a[1]);
                GD.Print("clicks done");
                GetTree().Quit();
                return;
            }
            if (a[0] == "auto")
            {
                Autoplay(a[1]);
                return;
            }
            if (a[0] == "street")
            {
                _gameMenu.QueueFree();
                _gameMenu = null;
                GetTree().Paused = false; // the title board paused the game
                _hud.Visible = true;
                _camera.Distance = a.Contains("city") ? 190 : 80;
                if (a.Contains("city")) _camera.Position = new Vector3(0, 0, -70);
                if (a.Contains("park")) { _camera.Position = new Vector3(154, 0, -91); _camera.Distance = 75; }
                _speed.Set(3);
                if (a.Contains("load")) LoadGame();
                if (a.Contains("teams") && _career.AddTeam())
                    for (int k = 0; k < _career.Staff.Count; k++) _career.Assign(_career.Staff[k], k % 2);
                if (a.Contains("sign")) foreach (var o in _career.Offers.ToList()) _career.PlaceBid(o, 0.9, Quality.Standard);
                if (a.Contains("crew")) { _menu.ShowTab(1); _menu.Refresh(_ => null); }
            }
            float wait = a.Length > 2 && float.TryParse(a[2], System.Globalization.CultureInfo.InvariantCulture, out var ws) ? ws : 1.5f;
            await ToSignal(GetTree().CreateTimer(wait, processAlways: true), SceneTreeTimer.SignalName.Timeout);
            GetViewport().GetTexture().GetImage().SavePng(a[1]);
            GetTree().Quit();
            return;
        }

        int.TryParse(System.Environment.GetEnvironmentVariable("BYTEBUILD_TYPE"), out var devType); // dev: which building type
        _career.ForceWin(new Offer(3, "The Novak family", 190_000, 40, 99, devType));
        var site = _career.Sites[0].Job;
        site.PhaseIndex = int.Parse(a[0]);
        if (!site.Done) site.PhaseDays = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) * site.Current.Days;
        site.PhasePaid = true;
        House.ShowRoofs = !a.Contains("noroof");
        var at = BuildingAt(_career.Plots[3]); // the dev job's plot
        if (a.Contains("roofclose")) { _camera.Position = at + new Vector3(20, 4, 0); _camera.Distance = 16; }
        else if (a.Contains("crewclose")) { _camera.Position = at + new Vector3(7, 1, 3); _camera.Distance = 9; }
        else if (a.Contains("wide")) { _camera.Position = at + new Vector3(0, 2, 3); _camera.Distance = 32; }
        else if (a.Contains("close")) { _camera.Position = at + new Vector3(0, 0, 4); _camera.Distance = 22; }
        float wait2 = a.Length > 3 && float.TryParse(a[3], System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : 1.5f;
        await ToSignal(GetTree().CreateTimer(wait2), SceneTreeTimer.SignalName.Timeout);
        GetViewport().GetTexture().GetImage().SavePng(a[2]);
        GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        if (_menu == null) return;
        var town = _career.Town;
        bool online = Net.Online;
        if (online) // one speed for everyone: a click here goes to the others, a change made elsewhere shows here
        {
            if (_speed.Index != _speedShown) Net.I.SetSpeed(_speed.Index);
            else if (Net.I.Speed != _speed.Index) _speed.Set(Net.I.Speed);
            _speedShown = _speed.Index;
        }
        double speed = town.Deciding != null ? 0 : _speed.Speed; // a waiting decision stops the sites
        double dt = delta * speed; // machines, crew and the calendar all follow game speed
        if (!online || Net.IsHost)
            town.Tick(dt / _daySeconds, (c, site) => Rig(c, site).WaitingFor(site.Job) == null); // work waits for machines and deliveries
        else if (!town.Finished) town.Day += dt / _daySeconds; // the host runs the game; between its updates the clock runs on here
        if (online) Net.I.Send(delta);

        ShowStreet((float)dt);
        Vehicle.TimeScale = speed;
        foreach (var c in town.Companies)
            foreach (var site in c.Sites)
            {
                var rig = Rig(c, site);
                rig.Tick(dt, site, c, rig.WaitingFor(site.Job));
            }
        _menu.Refresh(site => Rig(_career, site).WaitingFor(site.Job));
        _notices.Watch();

        if (!_ended) AutoSave();
        if (_gameMenu == null) return;
        if (_career.Handovers.TryDequeue(out var handover)) _gameMenu.ShowSummary(handover);
        else if (!_ended && _career.Bankrupt)
        {
            _ended = true;
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(SaveFile)); // a finished game can't be continued
            _gameMenu.ShowEnd("Bankrupt", $"Day {(int)_career.Day + 1}. The crew's wages took the account past the ${_career.Bank.Credit:N0} the bank would lend. "
                                          + $"You built {_career.Built} buildings in {Career.City}." + (online && town.Active.Any() ? " The others play on; you can watch." : ""));
        }
        else if (!_ended && _career.Finished)
        {
            _ended = true;
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(SaveFile)); // a finished game can't be continued
            bool won = _career.Won;
            _gameMenu.ShowEnd(won ? $"Top builder of {Career.City}" : "Outbuilt",
                $"{Career.City} is built up on day {(int)_career.Day + 1}. You built {_career.Built} buildings worth {Career.Short(_career.BuiltValue)}; "
                + Standings() + ". "
                + (_career.BuiltValue > _career.BestRivalValue && !won ? $"But your reputation is below {Career.WinReputation}: too many late handovers. " : "")
                + $"Bank: ${_career.Money:N0}, reputation {_career.Reputation}.");
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.R }) House.ShowRoofs = !House.ShowRoofs;
    }

    static readonly Dictionary<string, Color> RivalVests = new() { ["Ironclad Construction"] = new(0.2f, 0.4f, 0.75f), ["Hartley & Sons"] = new(0.3f, 0.6f, 0.3f) };

    void RivalCrew(int i, Plot plot, int phase, float p, float dt)
    {
        bool building = plot.Owner == PlotOwner.Rival && !plot.Complete;
        if (!building)
        {
            if (_rivalCrews.Remove(i, out var done)) done.QueueFree(); // handed over: the crew leaves
            return;
        }
        if (!_rivalCrews.TryGetValue(i, out var crew))
        {
            crew = new Crew { Container = false, Figures = 3, Vest = RivalVests.GetValueOrDefault(plot.Rival, Ui.Orange), Position = BuildingAt(plot), Rotation = new Vector3(0, plot.Across ? Mathf.Pi : 0, 0) };
            AddChild(crew);
            crew.SetType(BuildingType.All[plot.Type]);
            _rivalCrews[i] = crew;
        }
        crew.Tick(dt, phase, p, true, 3);
    }

    // Each plot's house shows what stands there: a cleared lot, a rival's build in progress, or a finished house.
    void ShowStreet(float dt)
    {
        for (int i = 0; i < _houses.Count; i++)
        {
            var plot = _career.Plots[i];
            var job = _career.Town.Companies.SelectMany(c => c.Sites).FirstOrDefault(s => s.Plot == i)?.Job;
            var (phase, p) = plot.Complete ? (Construction.HousePhases.Length, 1f)
                : plot.Owner == PlotOwner.Rival ? Construction.StageAt(_career.Day - plot.RivalStart, Career.RivalPace, BuildingType.All[plot.Type].Phases)
                : job != null ? (job.PhaseIndex, (float)job.Progress)
                : (0, 0f);
            if (_houses[i].Type != BuildingType.All[plot.Type]) // the plot's building type is known once it is tendered or taken
            {
                var old = _houses[i];
                _houses[i] = new House { Position = old.Position, Rotation = old.Rotation, PlasterColor = old.PlasterColor, RoofColor = old.RoofColor, Seed = old.Seed, Type = BuildingType.All[plot.Type] };
                AddChild(_houses[i]);
                old.QueueFree();
            }
            _houses[i].ShowStage(phase, p);
            RivalCrew(i, plot, phase, p, dt);

            var offer = _career.Offers.FirstOrDefault(o => o.Plot == i);
            _forSale[i].Visible = plot.Owner == PlotOwner.Empty;
            bool mine = plot.Owner == PlotOwner.Player && plot.Company == _career.Index;
            var other = plot.Owner == PlotOwner.Player && !mine && plot.Company >= 0 && plot.Company < _career.Town.Companies.Count ? _career.Town.Companies[plot.Company] : null;
            bool waiting = mine && job == null && !plot.Complete; // won, waiting for a free team
            _labels[i].Visible = !plot.Complete && (plot.Owner != PlotOwner.Player || waiting || other != null);
            string address = _career.Address(i);
            _labels[i].Text = waiting ? $"{address}\nYour next job"
                : other != null ? $"{other.Company.Name}\nbuilding"
                : plot.Owner == PlotOwner.Rival ? $"{plot.Rival}\nbuilding"
                : _career.BidFor(i) is { } bid ? $"{address}\nYour bid: ${bid.Price:N0}"
                : offer != null ? $"{address}\nTender: budget ${offer.Budget:N0}"
                : _career.Open[plot.District] ? $"{address}\nFor sale" : $"{address}\nFor sale (district closed to you)";
            _labels[i].Modulate = offer != null ? Ui.Orange : Colors.White;
        }
        for (int d = 0; d < Career.Districts.Length; d++)
        {
            var district = Career.Districts[d];
            _districtSigns[d].Text = _career.Open[d] ? district.Name
                : $"{district.Name}\nOpens at {district.OpensAtBuilt} buildings built and reputation {district.OpensAtRep}";
            _districtSigns[d].Modulate = _career.Open[d] ? Colors.White : new Color(1, 1, 1, 0.6f);
        }
    }

    void BuildWorld()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() },
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            SdfgiEnabled = true,
            SsaoEnabled = true,
            GlowEnabled = true,
            VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.004f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(new DirectionalLight3D { ShadowEnabled = true, RotationDegrees = new Vector3(-50, -35, 0), LightEnergy = 1.2f });

        // Ground with a hole at every plot; each house's soil block fills its hole until digging starts.
        var grass = House.Mat(new Color(0.32f, 0.45f, 0.22f), 0.95f);
        var soil = House.Mat(new Color(0.36f, 0.27f, 0.18f), 1);
        var asphalt = House.Mat(new Color(0.18f, 0.18f, 0.19f), 0.9f);
        var pavement = House.Mat(new Color(0.6f, 0.6f, 0.58f), 0.85f);
        var stripe = House.Mat(new Color(0.85f, 0.85f, 0.8f), 0.6f);
        float hw = House.PitW / 2, hd = House.PitD / 2, big = 1500; // big enough that the world edge is never visible
        void Ground(float x0, float x1, float z0, float z1)
        {
            if (x1 <= x0 || z1 <= z0) return;
            var c = new Vector3((x0 + x1) / 2, 0, (z0 + z1) / 2);
            var size = new Vector3(x1 - x0, 0, z1 - z0);
            House.MakeBox(this, c + new Vector3(0, -House.Dig / 2 - 0.03f, 0), size + new Vector3(0, House.Dig - 0.06f, 0), soil);
            House.MakeBox(this, c + new Vector3(0, -0.03f, 0), size + new Vector3(0, 0.06f, 0), grass);
        }
        // The town grid: an east-west street per district, three avenues running north-south (x = -100, 0, 100),
        // buildings on the far side of every street, and the harbour behind Harbor Heights.
        float[] avenues = Avenues;
        float above = big;
        // Each row of plots gets a band of ground (deep enough for the setbacks) with a hole under every building.
        var rows = _career.Plots.GroupBy(p => (p.District, p.Across)).Select(g =>
        {
            var first = g.First();
            return (top: first.Z + hd + (first.Across ? 3 : 0), bottom: first.Z - hd - (first.Across ? 0 : 3), plots: g.Select(BuildingAt).OrderBy(c => c.X).ToList());
        }).OrderByDescending(r => r.top);
        foreach (var (top, bottom, spots) in rows) // front to back
        {
            Ground(-big, big, top, above);
            float left = -big;
            foreach (var c in spots)
            {
                Ground(left, c.X - hw, bottom, top);
                Ground(c.X - hw, c.X + hw, bottom, c.Z - hd);
                Ground(c.X - hw, c.X + hw, c.Z + hd, top);
                left = c.X + hw;
            }
            Ground(left, big, bottom, top);
            above = bottom;
        }
        foreach (var d in Career.Districts)
        {

            House.MakeBox(this, new Vector3(0, 0.05f, d.Z + 14), new Vector3(2 * big, 0.1f, 8), asphalt);
            foreach (var sz in new[] { d.Z + 9, d.Z + 19 }) // pavements on both sides, broken where an avenue crosses
            {
                float from = -big;
                foreach (var ax in avenues)
                {
                    House.MakeBox(this, new Vector3((from + ax - 4) / 2, 0.1f, sz), new Vector3(ax - 4 - from, 0.2f, 2), pavement);
                    from = ax + 4;
                }
                House.MakeBox(this, new Vector3((from + big) / 2, 0.1f, sz), new Vector3(big - from, 0.2f, 2), pavement);
            }
            for (float x = -160; x <= 160; x += 6)
                if (avenues.All(ax => Mathf.Abs(x - ax) > 7)) House.MakeBox(this, new Vector3(x, 0.11f, d.Z + 14), new Vector3(3, 0.01f, 0.15f), stripe);
            foreach (var ax in avenues) // zebra crossings on both sides of every junction
                foreach (var side in new[] { -6.5f, 6.5f })
                    for (float z = d.Z + 10.6f; z < d.Z + 17.6f; z += 1f)
                        House.MakeBox(this, new Vector3(ax + side, 0.111f, z), new Vector3(2.4f, 0.01f, 0.5f), stripe);
            var name = new Label3D
            {
                Position = new Vector3(-112, 4, d.Z + 6), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Font = Ui.Display,
                FontSize = 200, PixelSize = 0.012f, OutlineSize = 30, OutlineModulate = new Color(0, 0, 0, 0.5f), NoDepthTest = true,
            };
            AddChild(name);
            _districtSigns.Add(name);
        }
        Ground(-big, big, QuayZ, above);

        House.MakeBox(this, new Vector3(0, -House.Dig - 0.5f, 0), new Vector3(2 * big, 1, 2 * big), soil);
        float avTop = Career.Districts.Max(d => d.Z) + 800; // the avenues run on out of town
        foreach (var ax in avenues)
        {
            House.MakeBox(this, new Vector3(ax, 0.055f, (avTop + QuayZ) / 2), new Vector3(8, 0.11f, avTop - QuayZ), asphalt);
            for (float z = QuayZ + 4; z < avTop; z += 6)
                if (Career.Districts.All(d => Mathf.Abs(z - (d.Z + 14)) > 6)) House.MakeBox(this, new Vector3(ax, 0.116f, z), new Vector3(0.15f, 0.01f, 3), stripe);
        }

        BuildStreetFronts();
        BuildHarbour(QuayZ);
        BuildPark();
        BuildRiver();
        BuildHills();
        AddChild(new TownLife { Avenues = avenues, QuayZ = QuayZ, Park = ParkArea });

        var looks = new[]
        {
            (new Color(0.93f, 0.9f, 0.84f), new Color(0.6f, 0.24f, 0.16f)),
            (new Color(0.85f, 0.82f, 0.7f), new Color(0.25f, 0.25f, 0.28f)),
            (new Color(0.9f, 0.86f, 0.78f), new Color(0.45f, 0.2f, 0.15f)),
            (new Color(0.8f, 0.84f, 0.86f), new Color(0.3f, 0.28f, 0.26f)),
            (new Color(0.88f, 0.8f, 0.72f), new Color(0.5f, 0.3f, 0.2f)),
        };
        var post = House.Mat(new Color(0.5f, 0.5f, 0.5f), 0.5f, 0.6f);
        var board = House.Mat(Ui.Orange, 0.6f);
        for (int i = 0; i < _career.Plots.Length; i++)
        {
            var plot = _career.Plots[i];
            var h = new House { Position = BuildingAt(plot), RotationDegrees = new Vector3(0, plot.Across ? 180 : 0, 0), PlasterColor = looks[i % looks.Length].Item1, RoofColor = looks[(i * 3) % looks.Length].Item2, Seed = i + 1 };
            AddChild(h);
            _houses.Add(h);

            float face = plot.Across ? -1 : 1; // which way the plot looks onto its street
            var sign = new Node3D { Position = new Vector3(plot.X + 4 * face, 0, plot.Z + 7.4f * face), RotationDegrees = h.RotationDegrees };
            House.MakeBox(sign, new Vector3(0, 0.9f, 0), new Vector3(0.08f, 1.8f, 0.08f), post);
            House.MakeBox(sign, new Vector3(0, 1.75f, 0.05f), new Vector3(1.4f, 0.8f, 0.05f), board);
            AddChild(sign);
            _forSale.Add(sign);

            var label = new Label3D
            {
                Position = new Vector3(plot.X, 12f, plot.Z + 2 * face), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Font = Ui.BodyMedium,
                FontSize = 96, PixelSize = 0.012f, OutlineSize = 18, OutlineModulate = new Color(0, 0, 0, 0.55f), NoDepthTest = true,
            };
            AddChild(label);
            _labels.Add(label);
        }

        // Back gardens between the streets get trees.
        var rng = new RandomNumberGenerator { Seed = 7 };
        var bark = House.Mat(new Color(0.35f, 0.25f, 0.15f), 0.9f);
        var leaves = House.Mat(new Color(0.2f, 0.38f, 0.15f), 0.9f);
        foreach (var d in Career.Districts.Where(d => d.Z > -140)) // back gardens; behind Harbor Heights lies the quay
            for (int i = 0; i < 40; i++)
            {
                var p = new Vector3(rng.RandfRange(-96, 96), 0, d.Z + rng.RandfRange(-30, -12));
                if (avenues.Any(ax => Mathf.Abs(p.X - ax) < 7)) continue; // not on an avenue
                House.MakeBox(this, p + new Vector3(0, 1.5f, 0), new Vector3(0.4f, 3, 0.4f), bark);
                AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 2, Height = 4 }, Position = p + new Vector3(0, 4.5f, 0), MaterialOverride = leaves });
            }
    }


    // Street trees in the gaps between buildings on both sides of every street: not in every gap, and of different sizes.
    void BuildStreetFronts()
    {
        var rng = new RandomNumberGenerator { Seed = 13 };
        var bark = House.Mat(new Color(0.35f, 0.25f, 0.15f), 0.9f);
        var leaves = new[] { House.Mat(new Color(0.24f, 0.42f, 0.18f), 0.9f), House.Mat(new Color(0.3f, 0.46f, 0.2f), 0.9f), House.Mat(new Color(0.4f, 0.45f, 0.18f), 0.9f) };
        foreach (var row in _career.Plots.GroupBy(p => (p.District, p.Across)))
        {
            var xs = row.Select(p => p.X).OrderBy(x => x).ToList();
            var first = row.First();
            float z = first.Across ? first.Z - 6.8f : first.Z + 7.2f; // just inside the pavement
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                float mid = (xs[i] + xs[i + 1]) / 2;
                if (xs[i + 1] - xs[i] < 18 || Avenues.Any(ax => Mathf.Abs(mid - ax) < 6) || rng.Randf() < 0.3f) continue;
                Tree(new Vector3(mid, 0, z), bark, leaves[rng.RandiRange(0, leaves.Length - 1)], rng.RandfRange(0.6f, 1f));
            }
        }
    }

    void Tree(Vector3 at, Material bark, Material leaves, float scale = 1)
    {
        House.MakeBox(this, at + new Vector3(0, 1.5f * scale, 0), new Vector3(0.4f, 3, 0.4f) * scale, bark);
        AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 2 * scale, Height = 4 * scale }, Position = at + new Vector3(0, 4.5f * scale, 0), MaterialOverride = leaves });
    }

    // Behind Harbor Heights: a stone quay, open water, a pier with boats, and a lighthouse on the breakwater.
    void BuildHarbour(float quayZ)
    {
        var stone = House.Mat(new Color(0.55f, 0.54f, 0.5f), 0.8f);
        var wood = House.Mat(new Color(0.45f, 0.33f, 0.22f), 0.85f);
        var water = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.28f, 0.36f), Roughness = 0.08f, Metallic = 0.2f };
        float mouth = RiverX(quayZ); // the quay wall stops where the river runs into the harbour
        House.MakeBox(this, new Vector3((-1500 + mouth - RiverWidth / 2) / 2, -0.45f, quayZ - 0.3f), new Vector3(1500 + mouth - RiverWidth / 2, 1.5f, 0.6f), stone);
        House.MakeBox(this, new Vector3((1500 + mouth + RiverWidth / 2) / 2, -0.45f, quayZ - 0.3f), new Vector3(1500 - mouth - RiverWidth / 2, 1.5f, 0.6f), stone);
        House.MakeBox(this, new Vector3(0, -0.75f, quayZ - 1500), new Vector3(3000, 0.1f, 3000), water); // the sea, out to the horizon
        foreach (var px in new[] { -40f, 40f })                                                             // two piers
        {
            House.MakeBox(this, new Vector3(px, 0.15f, quayZ - 15), new Vector3(4, 0.2f, 30), wood);
            for (float z = quayZ - 3; z > quayZ - 30; z -= 4)
                foreach (var sx in new[] { -1.8f, 1.8f })
                    House.MakeBox(this, new Vector3(px + sx, -0.4f, z), new Vector3(0.3f, 1.3f, 0.3f), wood);
        }
        var hullColors = new[] { new Color(0.85f, 0.85f, 0.82f), new Color(0.6f, 0.15f, 0.12f), new Color(0.15f, 0.25f, 0.45f) };
        var boats = new[] { new Vector3(-34, 0, quayZ - 12), new Vector3(-46, 0, quayZ - 22), new Vector3(46, 0, quayZ - 10), new Vector3(34, 0, quayZ - 25) };
        for (int i = 0; i < boats.Length; i++)
        {
            var b = boats[i];
            House.MakeBox(this, b + new Vector3(0, -0.4f, 0), new Vector3(2.6f, 1f, 8f), House.Mat(hullColors[i % hullColors.Length], 0.5f));
            House.MakeBox(this, b + new Vector3(0, 0.5f, 1f), new Vector3(1.8f, 1f, 2.4f), House.Mat(new Color(0.92f, 0.92f, 0.9f), 0.5f));
            if (i % 2 == 0) House.MakeBox(this, b + new Vector3(0, 3f, -1f), new Vector3(0.12f, 6f, 0.12f), wood); // a sailing boat's mast
        }
        House.MakeBox(this, new Vector3(-90, -0.2f, quayZ - 40), new Vector3(6, 1f, 80), stone);          // breakwater
        var red = House.Mat(new Color(0.75f, 0.15f, 0.12f), 0.5f);
        var white = House.Mat(new Color(0.95f, 0.95f, 0.93f), 0.5f);
        for (int i = 0; i < 5; i++)                                                                         // lighthouse, striped
            AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 1.6f - i * 0.15f, BottomRadius = 1.75f - i * 0.15f, Height = 2.4f }, Position = new Vector3(-90, 1.5f + i * 2.4f, quayZ - 78), MaterialOverride = i % 2 == 0 ? red : white });
        AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.6f, BottomRadius = 1f, Height = 1.6f }, Position = new Vector3(-90, 13.5f, quayZ - 78), MaterialOverride = House.Mat(new Color(1f, 0.92f, 0.6f), 0.2f) });
    }

    // East of the town: open meadow with scattered trees (parks are built on plots, by you or the rivals).
    void BuildPark()
    {
        var a = ParkArea;
        var rng = new RandomNumberGenerator { Seed = 21 };
        var bark = House.Mat(new Color(0.35f, 0.25f, 0.15f), 0.9f);
        var leafColors = new[] { House.Mat(new Color(0.2f, 0.38f, 0.15f), 0.9f), House.Mat(new Color(0.28f, 0.45f, 0.18f), 0.9f), House.Mat(new Color(0.35f, 0.42f, 0.15f), 0.9f) };
        for (int i = 0; i < 45; i++)
        {
            var p = new Vector3(rng.RandfRange(a.Position.X + 3, a.End.X - 3), 0, rng.RandfRange(a.Position.Y + 3, a.End.Y - 3));
            if (Career.Districts.Any(d => Mathf.Abs(p.Z - (d.Z + 14)) < 7)) continue; // not on the streets that cross it
            Tree(p, bark, leafColors[i % leafColors.Length], rng.RandfRange(0.8f, 1.5f));
        }
    }

    // A river winding through the meadows west of town into the harbour, stone banks, and a bridge railing where each street crosses.
    void BuildRiver()
    {
        var water = new StandardMaterial3D { AlbedoColor = new Color(0.14f, 0.3f, 0.38f), Roughness = 0.06f, Metallic = 0.2f };
        var bank = House.Mat(new Color(0.55f, 0.53f, 0.48f), 0.85f);
        const float step = 6;
        for (float z = QuayZ; z < 600; z += step)
        {
            var a = new Vector3(RiverX(z), 0, z);
            var b = new Vector3(RiverX(z + step), 0, z + step);
            var mid = (a + b) / 2;
            float len = a.DistanceTo(b) + 0.6f, yaw = Mathf.Atan2(b.X - a.X, b.Z - a.Z);
            AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(RiverWidth, 0.04f, len) }, Position = mid + Vector3.Up * 0.03f, Rotation = new Vector3(0, yaw, 0), MaterialOverride = water });
            foreach (var side in new[] { -1, 1 }) // banks
            {
                var off = new Vector3(Mathf.Cos(yaw), 0, -Mathf.Sin(yaw)) * (RiverWidth / 2 + 0.5f) * side;
                AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1f, 0.12f, len) }, Position = mid + off + Vector3.Up * 0.06f, Rotation = new Vector3(0, yaw, 0), MaterialOverride = bank });
            }
        }
        var rail = House.Mat(new Color(0.85f, 0.85f, 0.82f), 0.5f);
        foreach (var d in Career.Districts) // streets cross on bridges: a parapet on each side of the road over the water
        {
            float rz = d.Z + 14, rx = RiverX(rz);
            foreach (var side in new[] { -4.3f, 4.3f })
            {
                House.MakeBox(this, new Vector3(rx, 0.65f, rz + side), new Vector3(RiverWidth + 3, 1.1f, 0.35f), rail);
                for (float px = rx - RiverWidth / 2 - 1.5f; px <= rx + RiverWidth / 2 + 1.6f; px += 3.5f)
                    House.MakeBox(this, new Vector3(px, 0.75f, rz + side), new Vector3(0.5f, 1.3f, 0.5f), rail);
            }
        }
    }

    // Low green hills round the outskirts, so the horizon isn't a flat line.
    void BuildHills()
    {
        var rng = new RandomNumberGenerator { Seed = 31 };
        var greens = new[] { House.Mat(new Color(0.34f, 0.47f, 0.24f), 0.95f), House.Mat(new Color(0.3f, 0.43f, 0.22f), 0.95f), House.Mat(new Color(0.38f, 0.5f, 0.27f), 0.95f) };
        var spots = new List<Vector3>();
        for (float z = -120; z <= 300; z += 55) spots.Add(new Vector3(rng.RandfRange(-300, -200), 0, z));   // west, beyond the river
        for (float x = -260; x <= 300; x += 60) spots.Add(new Vector3(x, 0, rng.RandfRange(260, 330)));      // south, beyond Mill Lane
        for (float z = -120; z <= 260; z += 60) spots.Add(new Vector3(rng.RandfRange(250, 320), 0, z));      // east, beyond the park
        foreach (var p in spots)
        {
            float w = rng.RandfRange(30, 55), h = rng.RandfRange(8, 18);
            if (Career.Districts.Any(d => Mathf.Abs(p.Z - (d.Z + 14)) < w * 0.8f) || Avenues.Any(ax => Mathf.Abs(p.X - ax) < w)) continue; // keep the roads open
            AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 1, Height = 2 }, Position = p + Vector3.Down * h * 0.4f, Scale = new Vector3(w, h, w * rng.RandfRange(0.7f, 1.2f)), MaterialOverride = greens[rng.RandiRange(0, greens.Length - 1)] });
        }
    }
}
