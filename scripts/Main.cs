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
    Node3D _excavator, _excavatorUpper, _boom;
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
        BuildExcavator(new Vector3(-2, 0, 7.6f));
        AddChild(_hud = new CanvasLayer());
        _hud.AddChild(_menu = new ConstructionMenu { Site = _site });
        _hud.AddChild(_speed = new SpeedBar());
        _hud.AddChild(_notices = new Notices { Site = _site });
        AddChild(new StrategyCamera { Position = new Vector3(0, 0, 4) });

        // Dev only: BYTEBUILD_SHOT="<phase> <progress> <file.png> [noroof]" renders that stage to a PNG and quits;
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
        House.ShowRoofs = a.Length < 4;
        foreach (var h in _neighbours) h.ShowStage(Construction.HousePhases.Length, 1);
        for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetViewport().GetTexture().GetImage().SavePng(a[2]);
        GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        if (_menu == null) return;
        double days = delta * _speed.Speed / _daySeconds;
        _day += days;
        _time += delta;
        _site.Advance(days);

        _house.ShowStage(_site.PhaseIndex, (float)_site.Progress);
        bool digging = _site.Started && _site.PhaseIndex == 0;
        _excavator.Visible = _site.Started && _site.PhaseIndex <= 1;
        if (digging)
        {
            _excavatorUpper.Rotation = new Vector3(0, Mathf.Sin((float)_time * 0.5f) * 0.6f, 0);
            _boom.Rotation = new Vector3(0, 0, -0.2f + Mathf.Sin((float)_time * 1.2f) * 0.25f);
        }
        _menu.Refresh(_day);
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

    void BuildExcavator(Vector3 at)
    {
        var yellow = House.Mat(new Color(0.95f, 0.68f, 0.08f), 0.45f);
        var dark = House.Mat(new Color(0.08f, 0.08f, 0.08f), 0.8f);
        var steel = House.Mat(new Color(0.35f, 0.35f, 0.36f), 0.4f, 0.8f);
        var glass = House.Mat(new Color(0.15f, 0.2f, 0.25f), 0.05f);

        _excavator = new Node3D { Position = at, RotationDegrees = new Vector3(0, 90, 0) }; // arm points toward the pit (-z)
        AddChild(_excavator);
        House.MakeBox(_excavator, new Vector3(0, 0.35f, 0.9f), new Vector3(3.2f, 0.7f, 0.6f), dark);
        House.MakeBox(_excavator, new Vector3(0, 0.35f, -0.9f), new Vector3(3.2f, 0.7f, 0.6f), dark);
        House.MakeBox(_excavator, new Vector3(0, 0.8f, 0), new Vector3(2.2f, 0.3f, 1.4f), steel);

        _excavatorUpper = new Node3D { Position = new Vector3(0, 0.95f, 0) };
        _excavator.AddChild(_excavatorUpper);
        House.MakeBox(_excavatorUpper, new Vector3(-0.4f, 0.5f, 0), new Vector3(2.4f, 1f, 2.2f), yellow);
        House.MakeBox(_excavatorUpper, new Vector3(0.35f, 1.6f, 0.55f), new Vector3(0.95f, 1.2f, 0.9f), yellow);
        House.MakeBox(_excavatorUpper, new Vector3(0.84f, 1.65f, 0.55f), new Vector3(0.04f, 0.9f, 0.75f), glass);

        _boom = new Node3D { Position = new Vector3(0.8f, 0.9f, -0.35f) };
        _excavatorUpper.AddChild(_boom);
        House.MakeBox(_boom, new Vector3(1.7f, 0.6f, 0), new Vector3(3.6f, 0.4f, 0.35f), yellow);
        var stick = new Node3D { Position = new Vector3(3.4f, 0.7f, 0), RotationDegrees = new Vector3(0, 0, 20) };
        _boom.AddChild(stick);
        House.MakeBox(stick, new Vector3(0, -1.1f, 0), new Vector3(0.3f, 2.2f, 0.3f), yellow);
        House.MakeBox(stick, new Vector3(0.15f, -2.35f, 0), new Vector3(0.7f, 0.5f, 0.9f), steel);
        _excavator.Visible = false;
    }
}
