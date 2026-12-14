using System.Collections.Generic;
using System.Linq;
using Godot;

// MVP: one street, one plot, one house built phase by phase in real time.
public partial class Main : Node3D
{
    const double DefaultDaySeconds = 600; // 1 in-game day = 10 real minutes
    double _daySeconds = DefaultDaySeconds;

    readonly Construction _site = new();
    readonly List<House> _neighbours = new();
    House _house;
    Vehicle _excavator, _truck, _mixer, _flatbed;
    Node3D _bricks, _tiles;
    Crew _crew;
    double _bucketT;
    bool _toTruck;
    float _truckLoad;
    int _delivered = -1; // phase whose materials the flatbed has already brought
    string _waitingFor;
    double _day, _time, _signedDay = -1;
    bool _handedOver;
    CanvasLayer _hud;
    ConstructionMenu _menu;
    SpeedBar _speed;
    Notices _notices;
    GameMenu _gameMenu;

    public override void _Ready()
    {
        if (OS.GetCmdlineUserArgs().Contains("--selftest"))
        {
            Construction.SelfCheck();
            Crew.SelfCheck();
            Company.SelfCheck();
            GD.Print("selftest OK");
            GetTree().Quit();
            return;
        }
        // Dev override for testing only, e.g. BYTEBUILD_DAY_SECONDS=5
        if (double.TryParse(System.Environment.GetEnvironmentVariable("BYTEBUILD_DAY_SECONDS"), out var s) && s > 0)
            _daySeconds = s;

        BuildWorld();
        _house = new House { Seed = 99 };
        AddChild(_house);
        BuildVehicles();
        AddChild(_hud = new CanvasLayer());
        _hud.AddChild(_menu = new ConstructionMenu { Site = _site });
        _hud.AddChild(_speed = new SpeedBar());
        _hud.AddChild(_notices = new Notices { Site = _site });
        AddChild(new StrategyCamera { Position = new Vector3(0, 0, 4) });

        // Dev only: BYTEBUILD_SHOT="<phase> <progress> <file.png> [waitSeconds] [noroof] [close]" renders that stage to a PNG and quits;
        // BYTEBUILD_SHOT="<menu|company|pause|settings|summary> <file.png>" renders that board.
        var shot = System.Environment.GetEnvironmentVariable("BYTEBUILD_SHOT")?.Split(' ');
        if (shot == null) Settings.Load(); // dev shots keep default settings so they stay comparable
        if (shot == null || Boards.Contains(shot[0]))
        {
            _hud.Visible = false;
            AddChild(_gameMenu = new GameMenu
            {
                Started = () => _hud.Visible = true,
                Summary = () => $"Paused on day {(int)_day + 1} with ${_site.Money:N0} in the bank. "
                    + (!_site.Started ? "No contract signed yet." : _site.Done ? "The house is handed over." : $"{_site.Current.Name} is {_site.Progress:P0} done."),
            });
        }
        if (shot != null) TakeShot(shot);
    }

    static readonly string[] Boards = { "menu", "company", "pause", "settings", "summary" };

    async void TakeShot(string[] a)
    {
        if (Boards.Contains(a[0]))
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (a[0] == "pause") _gameMenu.ShowPause();
            if (a[0] == "company") _gameMenu.ShowCompany();
            if (a[0] == "settings") _gameMenu.ShowSettings(_gameMenu.ShowPause);
            if (a[0] == "summary") { _site.Accept(); _site.Advance(100); _gameMenu.ShowSummary(13.4); }
            for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(a[1]);
            GetTree().Quit();
            return;
        }
        _site.Accept();
        _site.PhaseIndex = int.Parse(a[0]);
        if (!_site.Done) _site.PhaseDays = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) * _site.Current.Days;
        _site.PhasePaid = true;
        House.ShowRoofs = !a.Contains("noroof");
        if (a.Contains("roofclose")) { var cam = GetChildren().OfType<StrategyCamera>().First(); cam.Position = new Vector3(20, 4, 0); cam.Distance = 16; }
        else if (a.Contains("crewclose")) { var cam = GetChildren().OfType<StrategyCamera>().First(); cam.Position = new Vector3(7, 1, 3); cam.Distance = 9; }
        else if (a.Contains("close")) { var cam = GetChildren().OfType<StrategyCamera>().First(); cam.Position = new Vector3(-2, 0, 9); cam.Distance = 14; }
        foreach (var h in _neighbours) h.ShowStage(Construction.HousePhases.Length, 1);
        float wait = a.Length > 3 && float.TryParse(a[3], System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : 1.5f;
        await ToSignal(GetTree().CreateTimer(wait), SceneTreeTimer.SignalName.Timeout);
        GetViewport().GetTexture().GetImage().SavePng(a[2]);
        GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        if (_menu == null) return;
        double days = delta * _speed.Speed / _daySeconds;
        _day += days;
        _time += delta;
        _waitingFor = WaitingFor();
        if (_waitingFor == null) _site.Advance(days); // work only once the machines and materials are on site

        _house.ShowStage(_site.PhaseIndex, (float)_site.Progress);
        UpdateVehicles(delta * _speed.Speed); // machines stop and hurry with game time
        _crew.Tick((float)(delta * _speed.Speed), _site.Started ? _site.PhaseIndex : -1, (float)_site.Progress, _waitingFor == null);
        _menu.Refresh(_day, _waitingFor);
        _notices.Watch();

        if (_site.Started && _signedDay < 0) _signedDay = _day;
        if (_site.Done && !_handedOver && _gameMenu != null)
        {
            _handedOver = true;
            _gameMenu.ShowSummary(_day - _signedDay);
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.R })
        {
            House.ShowRoofs = !House.ShowRoofs;
            foreach (var h in _neighbours) h.ShowStage(Construction.HousePhases.Length, 1);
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

        // Ground with a hole where the building pit is dug (the house's soil block fills it until digging starts).
        var grass = House.Mat(new Color(0.32f, 0.45f, 0.22f), 0.95f);
        var soil = House.Mat(new Color(0.36f, 0.27f, 0.18f), 1);
        float hw = House.PitW / 2, hd = House.PitD / 2, big = 1500; // big enough that the world edge is never visible
        var rings = new[]
        {
            (new Vector3(0, 0, -(big + hd) / 2), new Vector3(2 * big, 0, big - hd)),
            (new Vector3(0, 0, (big + hd) / 2), new Vector3(2 * big, 0, big - hd)),
            (new Vector3(-(big + hw) / 2, 0, 0), new Vector3(big - hw, 0, 2 * hd)),
            (new Vector3((big + hw) / 2, 0, 0), new Vector3(big - hw, 0, 2 * hd)),
        };
        foreach (var (c, size) in rings)
        {
            House.MakeBox(this, c + new Vector3(0, -House.Dig / 2 - 0.03f, 0), size + new Vector3(0, House.Dig - 0.06f, 0), soil);
            House.MakeBox(this, c + new Vector3(0, -0.03f, 0), size + new Vector3(0, 0.06f, 0), grass);
        }
        House.MakeBox(this, new Vector3(0, -House.Dig - 0.5f, 0), new Vector3(2 * big, 1, 2 * big), soil);

        House.MakeBox(this, new Vector3(0, 0.05f, 14), new Vector3(2 * big, 0.1f, 8), House.Mat(new Color(0.18f, 0.18f, 0.19f), 0.9f)); // road
        House.MakeBox(this, new Vector3(0, 0.1f, 9), new Vector3(2 * big, 0.2f, 2), House.Mat(new Color(0.6f, 0.6f, 0.58f), 0.85f));   // sidewalk

        var looks = new[]
        {
            (new Color(0.93f, 0.9f, 0.84f), new Color(0.6f, 0.24f, 0.16f)),
            (new Color(0.85f, 0.82f, 0.7f), new Color(0.25f, 0.25f, 0.28f)),
            (new Color(0.9f, 0.86f, 0.78f), new Color(0.45f, 0.2f, 0.15f)),
            (new Color(0.8f, 0.84f, 0.86f), new Color(0.3f, 0.28f, 0.26f)),
        };
        var xs = new[] { -40f, -20f, 20f, 40f };
        for (int i = 0; i < xs.Length; i++)
        {
            var h = new House { Position = new Vector3(xs[i], 0, 0), PlasterColor = looks[i].Item1, RoofColor = looks[i].Item2, Seed = i + 1 };
            AddChild(h);
            _neighbours.Add(h);
        }

        var rng = new RandomNumberGenerator { Seed = 7 };
        var bark = House.Mat(new Color(0.35f, 0.25f, 0.15f), 0.9f);
        var leaves = House.Mat(new Color(0.2f, 0.38f, 0.15f), 0.9f);
        for (int i = 0; i < 30; i++)
        {
            var p = new Vector3(rng.RandfRange(-90, 90), 0, rng.RandfRange(-60, -12));
            House.MakeBox(this, p + new Vector3(0, 1.5f, 0), new Vector3(0.4f, 3, 0.4f), bark);
            AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 2, Height = 4 }, Position = p + new Vector3(0, 4.5f, 0), MaterialOverride = leaves });
        }
    }

    void BuildVehicles()
    {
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
            bool tiles = _site.PhaseIndex == 3;
            _flatbed.Cargo.Visible = !tiles;
            _flatbed.CargoTiles.Visible = tiles;
        };
        foreach (var v in new[] { _excavator, _truck, _mixer, _flatbed }) AddChild(v);
        AddChild(_crew = new Crew());
        _bricks = Vehicle.Pallets(this, new Vector3(9.5f, 0, 3), 5, 1.6f, false);
        _tiles = Vehicle.Pallets(this, new Vector3(9.5f, 0, 3), 5, 1.6f, true);
        _bricks.RotationDegrees = _tiles.RotationDegrees = new Vector3(0, 90, 0);
    }

    // Vehicles come and go with the phases; this is only the show, the money logic lives in Construction.
    void UpdateVehicles(double delta)
    {
        int phase = _site.Started ? _site.PhaseIndex : -1;
        float p = (float)_site.Progress;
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
        new[] { 1.0f, 0, 0.05f, 55, -50 },  // reach out, bucket open
        new[] { 2.1f, 0, -0.8f, -10, 35 },  // drag the bucket through the soil
        new[] { 2.8f, 0, 0.35f, 5, 95 },    // curl it closed and lift
        new[] { 3.9f, 1, 0.45f, 25, 95 },   // swing over the truck
        new[] { 4.4f, 1, 0.45f, 35, -60 },  // open: dump
        new[] { 5.0f, 1, 0.45f, 35, -60 },
        new[] { 5.9f, 0, 0.3f, 20, 0 },     // swing back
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

    string WaitingFor()
    {
        if (!_site.Started || _site.Done) return null;
        return _site.PhaseIndex switch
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
