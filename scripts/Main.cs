using System.Collections.Generic;
using System.Linq;
using Godot;

// The city: the career, every plot's house in every district, rival builds, and the player's site rig
// (machines, crew, pallets) that moves to whichever plot is being built.
public partial class Main : Node3D
{
    const double DefaultDaySeconds = 600; // 1 in-game day = 10 real minutes
    double _daySeconds = DefaultDaySeconds;

    Career _career;
    readonly List<House> _houses = new();     // one per plot
    readonly List<Label3D> _labels = new();   // plot signs floating above each free or rival plot
    readonly List<Node3D> _forSale = new();
    readonly List<Label3D> _districtSigns = new();
    Node3D _rig;                               // everything that belongs to the player's current site
    Construction _rigJob;
    Vehicle _excavator, _truck, _mixer, _flatbed;
    Node3D _bricks, _tiles;
    Crew _crew;
    StrategyCamera _camera;
    double _bucketT;
    bool _toTruck, _ended;
    float _truckLoad;
    int _delivered = -1; // phase whose materials the flatbed has already brought
    string _waitingFor;
    CanvasLayer _hud;
    ConstructionMenu _menu;
    SpeedBar _speed;
    Notices _notices;
    GameMenu _gameMenu;

    public override void _Ready()
    {
        if (OS.GetCmdlineUserArgs().Contains("--balance"))
        {
            foreach (var (name, share, q, careful) in new[]
                     {
                         ("lowball, cheap, everything", 0.9, Quality.Cheap, false), ("budget, standard, careful", 1.0, Quality.Standard, true),
                         ("lowball, standard, careful", 0.9, Quality.Standard, true), ("110%, premium, careful", 1.1, Quality.Premium, true),
                     })
                GD.Print($"{name,-28} " + Career.Balance(40, share, q, careful));
            GetTree().Quit();
            return;
        }

        if (OS.GetCmdlineUserArgs().Contains("--selftest"))
        {
            Construction.SelfCheck();
            Crew.SelfCheck();
            Company.SelfCheck();
            Career.SelfCheck();
            GD.Print("selftest OK");
            GetTree().Quit();
            return;
        }

        // Dev override for testing only, e.g. BYTEBUILD_DAY_SECONDS=5
        if (double.TryParse(System.Environment.GetEnvironmentVariable("BYTEBUILD_DAY_SECONDS"), out var s) && s > 0)
            _daySeconds = s;

        var shot = System.Environment.GetEnvironmentVariable("BYTEBUILD_SHOT")?.Split(' ');
        _career = new Career(shot != null ? 1 : (int)Time.GetTicksUsec()); // dev shots get the same street every time

        BuildWorld();
        BuildRig();
        AddChild(_hud = new CanvasLayer());
        _hud.AddChild(_menu = new ConstructionMenu
        {
            Career = _career,
            ShowPlot = Focus,
        });
        _hud.AddChild(_speed = new SpeedBar());
        _hud.AddChild(_notices = new Notices { Career = _career });
        AddChild(_camera = new StrategyCamera { Position = new Vector3(0, 0, 4) });

        // Dev only: BYTEBUILD_SHOT="<phase> <progress> <file.png> [waitSeconds] [noroof] [close]" renders that stage to a PNG and quits;
        // BYTEBUILD_SHOT="<menu|company|pause|settings|summary|street> <file.png> [waitSeconds]" renders that board or the street.
        if (shot == null) Settings.Load(); // dev shots keep default settings so they stay comparable
        if (shot == null || Boards.Contains(shot[0]))
        {
            _hud.Visible = false;
            AddChild(_gameMenu = new GameMenu
            {
                Started = () =>
                {
                    _hud.Visible = true;
                    if (_gameMenu.Sandbox) _career.StartSandbox();
                },
                Summary = PauseSummary,
            });
        }

        if (shot != null) TakeShot(shot);
    }

    string PauseSummary()
    {
        var job = _career.Job;
        return $"Day {(int)_career.Day + 1}, ${_career.Money:N0} in the bank, reputation {_career.Reputation}. "
               + (job == null ? "No job on site." : $"{job.Address}: {job.Current.Name} is {job.Progress:P0} done.")
               + $" You built {_career.Built} houses; the best rival {_career.BestRival}.";
    }

    void Focus(int plot) => _camera.Target = new Vector3(_career.Plots[plot].X, 0, _career.Plots[plot].Z + 4);

    static readonly string[] Boards = { "menu", "company", "pause", "settings", "summary", "street" };

    async void TakeShot(string[] a)
    {
        if (Boards.Contains(a[0]))
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (a[0] == "pause") _gameMenu.ShowPause();
            if (a[0] == "company") _gameMenu.ShowCompany();
            if (a[0] == "settings") _gameMenu.ShowSettings(_gameMenu.ShowPause);
            if (a[0] == "summary")
            {
                var job = new Construction { Price = 190_000, Client = "The Novak family", Address = _career.Address(3) };
                job.Accept();
                job.Advance(100);
                _gameMenu.ShowSummary(new Handover(job, 14.2, 1, 5_700, -5, 0));
            }
            if (a[0] == "street")
            {
                _gameMenu.QueueFree();
                _gameMenu = null;
                GetTree().Paused = false; // the title board paused the game
                _hud.Visible = true;
                _camera.Distance = a.Contains("city") ? 190 : 80;
                if (a.Contains("city")) _camera.Position = new Vector3(0, 0, -70);
                _speed.Set(3);
                if (a.Contains("sign")) foreach (var o in _career.Offers.ToList()) _career.PlaceBid(o, 0.9, Quality.Standard);
                if (a.Contains("crew")) { _menu.ShowTab(1); _menu.Refresh(); }
            }
            float wait = a.Length > 2 && float.TryParse(a[2], System.Globalization.CultureInfo.InvariantCulture, out var ws) ? ws : 1.5f;
            await ToSignal(GetTree().CreateTimer(wait, processAlways: true), SceneTreeTimer.SignalName.Timeout);
            GetViewport().GetTexture().GetImage().SavePng(a[1]);
            GetTree().Quit();
            return;
        }

        _career.ForceWin(new Offer(3, "The Novak family", 190_000, 14, 99));
        var site = _career.Job;
        site.PhaseIndex = int.Parse(a[0]);
        if (!site.Done) site.PhaseDays = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) * site.Current.Days;
        site.PhasePaid = true;
        House.ShowRoofs = !a.Contains("noroof");
        if (a.Contains("roofclose")) { _camera.Position = new Vector3(20, 4, 0); _camera.Distance = 16; }
        else if (a.Contains("crewclose")) { _camera.Position = new Vector3(7, 1, 3); _camera.Distance = 9; }
        else if (a.Contains("close")) { _camera.Position = new Vector3(-2, 0, 9); _camera.Distance = 14; }
        float wait2 = a.Length > 3 && float.TryParse(a[3], System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : 1.5f;
        await ToSignal(GetTree().CreateTimer(wait2), SceneTreeTimer.SignalName.Timeout);
        GetViewport().GetTexture().GetImage().SavePng(a[2]);
        GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        if (_menu == null) return;
        double speed = _career.Pending != null ? 0 : _speed.Speed; // a waiting decision stops the site
        double dt = delta * speed; // machines, crew and the calendar all follow game speed
        _waitingFor = _career.Job != null ? WaitingFor(_career.Job) : null;
        _career.Tick(dt / _daySeconds, _waitingFor == null);

        var job = _career.Job;
        if (job != _rigJob) MoveRig(job);
        ShowStreet();
        Vehicle.TimeScale = speed;
        UpdateVehicles(dt, job);
        _crew.Tick((float)dt, job != null ? job.PhaseIndex : -1, job != null ? (float)job.Progress : 0, _waitingFor == null && !_career.Stalled,
            _career.Staff.Count(e => e.Present(_career.Day)));
        _menu.Refresh(_waitingFor);
        _notices.Watch();

        if (_gameMenu == null) return;
        if (_career.LastHandover != null)
        {
            _gameMenu.ShowSummary(_career.LastHandover);
            _career.LastHandover = null;
        }
        else if (!_ended && _career.Bankrupt)
        {
            _ended = true;
            _gameMenu.ShowEnd("Bankrupt", $"Day {(int)_career.Day + 1}. The crew's wages took the account past the ${Career.CreditLimit:N0} the bank would lend. "
                                          + $"You built {_career.Built} houses in {Career.City}.");
        }
        else if (!_ended && _career.Finished)
        {
            _ended = true;
            bool won = _career.Won;
            _gameMenu.ShowEnd(won ? $"Top builder of {Career.City}" : "Outbuilt",
                $"{Career.City} is built up on day {(int)_career.Day + 1}. You built {_career.Built} houses; "
                + string.Join(", ", _career.RivalHouses.Select(r => $"{r.Key} {r.Value}")) + ". "
                + (_career.Built > _career.BestRival && !won ? $"But your reputation is below {Career.WinReputation}: too many late handovers. " : "")
                + $"Bank: ${_career.Money:N0}, reputation {_career.Reputation}.");
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.R }) House.ShowRoofs = !House.ShowRoofs;
    }

    // Each plot's house shows what stands there: a cleared lot, a rival's build in progress, or a finished house.
    void ShowStreet()
    {
        var job = _career.Job;
        for (int i = 0; i < _houses.Count; i++)
        {
            var plot = _career.Plots[i];
            var (phase, p) = plot.Complete ? (Construction.HousePhases.Length, 1f)
                : plot.Owner == PlotOwner.Rival ? Construction.StageAt(_career.Day - plot.RivalStart, Career.RivalPace)
                : plot.Owner == PlotOwner.Player && job != null && i == _career.JobPlot ? (job.PhaseIndex, (float)job.Progress)
                : (0, 0f);
            _houses[i].ShowStage(phase, p);

            var offer = _career.Offers.FirstOrDefault(o => o.Plot == i);
            _forSale[i].Visible = plot.Owner == PlotOwner.Empty;
            bool waiting = plot.Owner == PlotOwner.Player && i != _career.JobPlot; // signed, in the backlog
            _labels[i].Visible = !plot.Complete && (plot.Owner != PlotOwner.Player || waiting);
            string address = _career.Address(i);
            _labels[i].Text = waiting ? $"{address}\nYour next job"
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
                : $"{district.Name}\nOpens at {district.OpensAtBuilt} houses built and reputation {district.OpensAtRep}";
            _districtSigns[d].Modulate = _career.Open[d] ? Colors.White : new Color(1, 1, 1, 0.6f);
        }
    }

    // A new job: the rig (machines, crew, pallets) moves to its plot and starts fresh.
    void MoveRig(Construction job)
    {
        _rigJob = job;
        if (job == null) return; // the rig stays where it was; vehicles drive off on their own
        var plot = _career.Plots[_career.JobPlot];
        _rig.Position = new Vector3(plot.X, 0, plot.Z);
        _delivered = -1;
        _truckLoad = 0;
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
        float above = big;
        foreach (var d in Career.Districts.OrderByDescending(d => d.Z)) // front to back
        {
            Ground(-big, big, d.Z + hd, above);
            float left = -big;
            foreach (var x in d.Xs)
            {
                Ground(left, x - hw, d.Z - hd, d.Z + hd);
                left = x + hw;
            }
            Ground(left, big, d.Z - hd, d.Z + hd);
            above = d.Z - hd;

            House.MakeBox(this, new Vector3(0, 0.05f, d.Z + 14), new Vector3(2 * big, 0.1f, 8), asphalt);
            House.MakeBox(this, new Vector3(0, 0.1f, d.Z + 9), new Vector3(2 * big, 0.2f, 2), pavement);
            for (float x = -120; x <= 120; x += 6) House.MakeBox(this, new Vector3(x, 0.11f, d.Z + 14), new Vector3(3, 0.01f, 0.15f), stripe);
            var name = new Label3D
            {
                Position = new Vector3(d.Xs.Min() - 22, 4, d.Z + 6), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Font = Ui.Display,
                FontSize = 200, PixelSize = 0.012f, OutlineSize = 30, OutlineModulate = new Color(0, 0, 0, 0.5f), NoDepthTest = true,
            };
            AddChild(name);
            _districtSigns.Add(name);
        }
        Ground(-big, big, -big, above);
        House.MakeBox(this, new Vector3(0, -House.Dig - 0.5f, 0), new Vector3(2 * big, 1, 2 * big), soil);
        // A cross street ties the districts together.
        float crossTop = Career.Districts.Max(d => d.Z) + 18, crossBottom = Career.Districts.Min(d => d.Z) + 10;
        House.MakeBox(this, new Vector3(-78, 0.05f, (crossTop + crossBottom) / 2), new Vector3(8, 0.1f, crossTop - crossBottom), asphalt);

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
            var h = new House { Position = new Vector3(plot.X, 0, plot.Z), PlasterColor = looks[i % looks.Length].Item1, RoofColor = looks[(i * 3) % looks.Length].Item2, Seed = i + 1 };
            AddChild(h);
            _houses.Add(h);

            var sign = new Node3D { Position = new Vector3(plot.X + 4, 0, plot.Z + 7.4f) };
            House.MakeBox(sign, new Vector3(0, 0.9f, 0), new Vector3(0.08f, 1.8f, 0.08f), post);
            House.MakeBox(sign, new Vector3(0, 1.75f, 0.05f), new Vector3(1.4f, 0.8f, 0.05f), board);
            AddChild(sign);
            _forSale.Add(sign);

            var label = new Label3D
            {
                Position = new Vector3(plot.X, 7.5f, plot.Z + 2), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Font = Ui.BodyMedium,
                FontSize = 96, PixelSize = 0.012f, OutlineSize = 18, OutlineModulate = new Color(0, 0, 0, 0.55f), NoDepthTest = true,
            };
            AddChild(label);
            _labels.Add(label);
        }

        // Back gardens between the streets get trees; the site container stands at a plot's left, so keep clear of z > -12 behind each street.
        var rng = new RandomNumberGenerator { Seed = 7 };
        var bark = House.Mat(new Color(0.35f, 0.25f, 0.15f), 0.9f);
        var leaves = House.Mat(new Color(0.2f, 0.38f, 0.15f), 0.9f);
        foreach (var d in Career.Districts)
            for (int i = 0; i < 40; i++)
            {
                var p = new Vector3(rng.RandfRange(-120, 120), 0, d.Z + rng.RandfRange(-48, -16));
                if (Mathf.Abs(p.X + 78) < 6) continue; // not on the cross street
                House.MakeBox(this, p + new Vector3(0, 1.5f, 0), new Vector3(0.4f, 3, 0.4f), bark);
                AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 2, Height = 4 }, Position = p + new Vector3(0, 4.5f, 0), MaterialOverride = leaves });
            }
    }

    void BuildRig()
    {
        _rig = new Node3D();
        AddChild(_rig);
        _excavator = Vehicle.Excavator();
        _excavator.Park = new Vector3(-2, 0, 7.6f);
        _excavator.ParkYaw = Mathf.Pi / 2; // arm toward the pit
        _excavator.Speed = 6;
        _truck = Vehicle.DumpTruck();
        _truck.Park = new Vector3(-3, 0, 12); // bed right behind the excavator
        _truck.OnArrive = () => _truckLoad = 0;
        _mixer = Vehicle.MixerTruck();
        _mixer.Park = new Vector3(3, 0, 8.8f);
        _flatbed = Vehicle.Flatbed();
        _flatbed.Park = new Vector3(12, 0, 12);
        _flatbed.OnArrive = () =>
        {
            bool tiles = _career.Job?.PhaseIndex == 3;
            _flatbed.Cargo.Visible = !tiles;
            _flatbed.CargoTiles.Visible = tiles;
        };
        foreach (var v in new[] { _excavator, _truck, _mixer, _flatbed }) _rig.AddChild(v);
        _rig.AddChild(_crew = new Crew());
        _bricks = Vehicle.Pallets(_rig, new Vector3(9.5f, 0, 3), 5, 1.6f, false);
        _tiles = Vehicle.Pallets(_rig, new Vector3(9.5f, 0, 3), 5, 1.6f, true);
        _bricks.RotationDegrees = _tiles.RotationDegrees = new Vector3(0, 90, 0);
    }

    // Vehicles come and go with the phases; this is only the show, the money logic lives in Construction.
    void UpdateVehicles(double delta, Construction job)
    {
        int phase = job != null ? job.PhaseIndex : -1;
        float p = job != null ? (float)job.Progress : 0;
        _excavator.Wanted = phase == 0;
        _truck.Wanted = phase == 0 && _excavator.IsParked; // don't block the excavator's way in
        _mixer.Wanted = phase == 1;
        int deliver = phase is 2 or 3 ? phase : -1;
        _flatbed.Wanted = deliver >= 0 && _delivered != deliver;
        if (_flatbed.Wanted && _flatbed.IsParked && _flatbed.ParkedFor > 3)
        {
            _delivered = deliver;
            _flatbed.Cargo.Visible = _flatbed.CargoTiles.Visible = false;
        }

        ShowPallets(_bricks, phase == 2 && _delivered == 2, 1 - p);
        ShowPallets(_tiles, phase == 3 && _delivered == 3, 1 - Mathf.Clamp((p - 0.3f) / 0.7f, 0, 1));

        _truck.Load.Visible = _truckLoad > 0;
        _truck.Load.Scale = new Vector3(1, Mathf.Max(_truckLoad, 0.001f), 1);
        if (_excavator.IsParked) Dig(delta);
        else
        {
            _bucketT = 0;
            _toTruck = false;
            _excavator.Upper.Rotation = Vector3.Zero;
            _excavator.Boom.Rotation = new Vector3(0, 0, 0.3f);
            _excavator.Stick.RotationDegrees = new Vector3(0, 0, 20);
            _excavator.Bucket.RotationDegrees = new Vector3(0, 0, 60); // tucked in for driving
            _excavator.BucketDirt.Visible = _excavator.Dust.Emitting = _excavator.DirtFall.Emitting = false;
        }
    }

    // Excavator dig cycle, one row per pose: time (s), swing (0 = pit, 1 = truck), boom (rad), stick (deg), bucket (deg; + = curled).
    static readonly float[][] DigKeys =
    {
        new[] { 0.0f, 0, 0.25f, 20, 0 },
        new[] { 1.0f, 0, 0.05f, 55, -50 }, // reach out, bucket open
        new[] { 2.1f, 0, -0.8f, -10, 35 }, // drag the bucket through the soil
        new[] { 2.8f, 0, 0.35f, 5, 95 },   // curl it closed and lift
        new[] { 3.9f, 1, 0.45f, 25, 95 },  // swing over the truck
        new[] { 4.4f, 1, 0.45f, 35, -60 }, // open: dump
        new[] { 5.0f, 1, 0.45f, 35, -60 },
        new[] { 5.9f, 0, 0.3f, 20, 0 },    // swing back
        new[] { 6.4f, 0, 0.25f, 20, 0 },
    };

    const float DigCycle = 6.4f, DumpAt = 4.4f;

    void Dig(double delta)
    {
        double prev = _bucketT;
        _bucketT += delta;
        if (_bucketT >= DigCycle)
        {
            _bucketT -= DigCycle;
            prev = 0;
            _toTruck = _truck.IsParked && _truckLoad < 1;
        }

        float t = (float)_bucketT;
        int k = 0;
        while (k < DigKeys.Length - 2 && t >= DigKeys[k + 1][0]) k++;
        var a = DigKeys[k];
        var b = DigKeys[k + 1];
        float s = Smooth(Mathf.Clamp((t - a[0]) / (b[0] - a[0]), 0, 1));
        float P(int i) => Mathf.Lerp(a[i], b[i], s);

        var ex = _excavator;
        ex.Upper.Rotation = new Vector3(0, P(1) * (_toTruck ? Mathf.Pi : 0.5f), 0); // no truck: dump beside the pit
        ex.Boom.Rotation = new Vector3(0, 0, P(2));
        ex.Stick.RotationDegrees = new Vector3(0, 0, P(3));
        ex.Bucket.RotationDegrees = new Vector3(0, 0, P(4));
        ex.BucketDirt.Visible = t > 2.1f && t < DumpAt + 0.15f;
        ex.Dust.Emitting = t > 1.3f && t < 2.6f;
        ex.DirtFall.Emitting = t > DumpAt - 0.15f && t < DumpAt + 0.5f;
        if (_toTruck && prev < DumpAt + 0.2 && _bucketT >= DumpAt + 0.2) _truckLoad = Mathf.Min(1, _truckLoad + 1 / 3f);
        if (_toTruck && prev < 5.6 && _bucketT >= 5.6 && _truckLoad >= 0.99f) _truck.Leave();
    }

    string WaitingFor(Construction job)
    {
        if (job.Done) return null;
        return job.PhaseIndex switch
        {
            0 when !_excavator.IsParked => "the excavator",
            1 when !_mixer.IsParked => "the concrete mixer",
            2 when _delivered != 2 => "the brick delivery",
            3 when _delivered != 3 => "the roof tile delivery",
            _ => null,
        };
    }

    static float Smooth(float x) => x * x * (3 - 2 * x);

    static void ShowPallets(Node3D row, bool show, float left)
    {
        row.Visible = show;
        int n = row.GetChildCount();
        for (int i = 0; i < n; i++) row.GetChild<Node3D>(i).Visible = i < Mathf.CeilToInt(left * n);
    }
}
