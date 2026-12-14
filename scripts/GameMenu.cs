using System.Linq;
using Godot;

// Title, pause, settings and job summary: one tall site board on the left, the live street stays visible beside it.
// While the board is up the tree is paused, which stops game time and the camera.
public partial class GameMenu : CanvasLayer
{
    public System.Action Started;        // fired once when "New game" is pressed
    public System.Func<string> Summary;  // where the game stands, shown on the pause board
    public bool Sandbox;                 // chosen on the new-company board
    public System.Action Continue;       // set when a saved game exists; fired when "Continue" is pressed

    const float BoardWidth = 480;
    static readonly float[] RenderScales = { 0.5f, 0.75f, 1f }, UiScales = { 0.85f, 1f, 1.2f };

    bool _inGame, _onTitle;
    System.Action _back; // set while settings are open: where Back and Esc go
    Control _root;
    Label _heading, _info, _footer;
    VBoxContainer _body;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Layer = 10;

        _root = new Control { Theme = Ui.Theme, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        var board = new PanelContainer { AnchorBottom = 1, OffsetRight = BoardWidth };
        board.AddThemeStyleboxOverride("panel", Ui.Box(Ui.Chalk, 56, 64));
        _root.AddChild(board);
        var col = new VBoxContainer();
        board.AddChild(col);

        col.AddChild(_heading = Ui.Text("", Ui.Display, 108, Ui.Graphite));
        _heading.AutowrapMode = TextServer.AutowrapMode.WordSmart; // long headings wrap instead of widening the board
        col.AddChild(_info = Ui.Text("", Ui.Body, 20, Ui.Steel));
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2 });
        col.AddChild(_body = new VBoxContainer());
        _body.AddThemeConstantOverride("separation", 22);
        col.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
        col.AddChild(_footer = Ui.Text("", Ui.Body, 14, Ui.Steel));
        _footer.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        ShowTitle();
        // One entrance: the board slides in once, when the game opens.
        board.Position = new Vector2(-BoardWidth, 0);
        CreateTween().TweenProperty(board, "position:x", 0f, 0.45).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
    }

    void ShowTitle()
    {
        Board("ByteBuild", 108, $"Become the top builder of {Career.City}: build more value than any rival, keep a good name, and don't go bankrupt.", "Esc pauses the game.");
        _onTitle = true;
        if (Continue != null) Items(("Continue", ContinueGame), ("New game", ShowCompany), ("Settings", () => ShowSettings(ShowTitle)), ("Quit", Quit));
        else Items(("New game", ShowCompany), ("Settings", () => ShowSettings(ShowTitle)), ("Quit", Quit));
    }

    public void ShowPause()
    {
        Board("Paused", 72, Summary?.Invoke(), "The game saves itself every day. Quit to title and pick Continue to carry on.");
        Items(("Resume", Resume), ("Settings", () => ShowSettings(ShowPause)), ("Quit to title", QuitToTitle), ("Quit game", Quit));
    }

    public void ShowCompany()
    {
        var c = Settings.Company;
        Board("New company", 72, "Your name and logo go on every site board and contract.", "Use at least one letter or number in the name.");
        _back = () => { _back = null; ShowTitle(); };

        var logo = new CompanyLogo { Company = c, CustomMinimumSize = new Vector2(76, 76) };
        var sign = new HBoxContainer();
        sign.AddThemeConstantOverride("separation", 16);
        var signName = Ui.Text(c.Name, Ui.Display, 32, Ui.Graphite);
        signName.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        signName.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        signName.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        sign.AddChild(logo);
        sign.AddChild(signName);
        _body.AddChild(sign);

        var name = new LineEdit { Text = c.Name, MaxLength = Company.MaxName, PlaceholderText = "Company name" };
        Row("Name", name);
        // Every symbol choice is a small copy of the logo, so shape and colour changes show on all of them.
        var choices = new System.Collections.Generic.List<(Company look, CompanyLogo view)>();
        void Redraw()
        {
            logo.QueueRedraw();
            foreach (var (look, view) in choices)
            {
                look.Name = c.Name; look.Shape = c.Shape; look.Color = c.Color;
                view.QueueRedraw();
            }
        }

        var modeNote = Ui.Text("", Ui.Body, 15, Ui.Steel);
        modeNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        void Mode(int i)
        {
            Sandbox = i == 1;
            modeNote.Text = Sandbox ? "$1,000,000 to start, no crew wages, no bankruptcy." : $"${Career.StartMoney:N0} to start. Your crew of four costs about $1,200 a day; the bank lends ${Career.CreditLimit:N0} per team; past that you're bankrupt.";
        }
        var mode = new VBoxContainer();
        mode.AddThemeConstantOverride("separation", 6);
        mode.AddChild(Ui.Segments(new[] { "Career", "Sandbox" }, Sandbox ? 1 : 0, Mode, out _));
        mode.AddChild(modeNote);
        Mode(Sandbox ? 1 : 0);
        Row("Mode", mode);

        Row("Shape", Ui.Segments(CompanyLogo.ShapeNames, c.Shape, i => { c.Shape = i; Redraw(); }, out _));

        var marks = new HBoxContainer();
        marks.AddThemeConstantOverride("separation", 4);
        var markGroup = new ButtonGroup();
        for (int i = 0; i < Company.Marks; i++)
        {
            int index = i;
            var b = new Button { ToggleMode = true, ButtonGroup = markGroup, ButtonPressed = i == c.Mark, CustomMinimumSize = new Vector2(48, 48), TooltipText = CompanyLogo.MarkNames[i] };
            Frame(b);
            var look = new Company { Mark = i };
            var view = new CompanyLogo { Company = look, MouseFilter = Control.MouseFilterEnum.Ignore };
            view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            view.SetOffsetsPreset(Control.LayoutPreset.FullRect, Control.LayoutPresetMode.KeepSize, 6);
            b.AddChild(view);
            choices.Add((look, view));
            b.Pressed += () => { c.Mark = index; Redraw(); };
            marks.AddChild(b);
        }
        Row("Symbol", marks);

        var swatches = new HBoxContainer();
        swatches.AddThemeConstantOverride("separation", 6);
        var group = new ButtonGroup();
        for (int i = 0; i < CompanyLogo.Palette.Length; i++)
        {
            int index = i;
            var b = new Button { ToggleMode = true, ButtonGroup = group, ButtonPressed = i == c.Color, CustomMinimumSize = new Vector2(40, 40) };
            Swatch(b, CompanyLogo.Palette[i]);
            b.Pressed += () => { c.Color = index; Redraw(); };
            swatches.AddChild(b);
        }
        Row("Colour", swatches);

        var start = Items(("Start building", StartGame), ("Back", () => _back()));
        void Validate(string text)
        {
            c.Name = text;
            signName.Text = text;
            Redraw();
            bool ok = c.Initials != "";
            start.Disabled = !ok;
            _footer.Visible = !ok;
        }
        name.TextChanged += Validate;
        name.TextSubmitted += _ => { if (!start.Disabled) StartGame(); };
        Validate(c.Name);
        Focus(name);
    }

    void ContinueGame()
    {
        _inGame = true;
        Resume();
        Continue();
    }

    void StartGame()
    {
        Settings.Company.Name = Settings.Company.Name.Trim();
        Settings.Save();
        _back = null;
        _inGame = true;
        Resume();
        Started?.Invoke();
    }

    // A symbol choice: a graphite frame marks the chosen one.
    static void Frame(Button b)
    {
        StyleBoxFlat Make(int border, Color edge)
        {
            var s = Ui.Box(Ui.Chalk);
            s.SetBorderWidthAll(border);
            s.BorderColor = edge;
            return s;
        }
        b.AddThemeStyleboxOverride("normal", Make(0, Ui.Chalk));
        b.AddThemeStyleboxOverride("hover", Make(1, Ui.Rule));
        b.AddThemeStyleboxOverride("pressed", Make(2, Ui.Graphite));
        b.AddThemeStyleboxOverride("hover_pressed", Make(2, Ui.Graphite));
    }

    // A colour choice: small square, full size with a graphite frame when chosen.
    static void Swatch(Button b, Color color)
    {
        StyleBoxFlat Make(int border, Color edge)
        {
            var s = Ui.Box(color);
            s.SetBorderWidthAll(border);
            s.BorderColor = edge;
            return s;
        }
        b.AddThemeStyleboxOverride("normal", Make(7, Ui.Chalk));
        b.AddThemeStyleboxOverride("hover", Make(4, Ui.Chalk));
        b.AddThemeStyleboxOverride("pressed", Make(3, Ui.Graphite));
        b.AddThemeStyleboxOverride("hover_pressed", Make(3, Ui.Graphite));
    }

    public void ShowSettings(System.Action back)
    {
        Board("Settings", 72, "Changes apply right away and are kept for next time.", null);
        _back = () => { _back = null; Settings.Save(); back(); };

        Row("Display", Ui.Segments(new[] { "Window", "Fullscreen" }, Settings.Fullscreen ? 1 : 0,
            i => Change(() => Settings.Fullscreen = i == 1), out var first));
        Row("3D resolution", Ui.Segments(new[] { "50%", "75%", "100%" }, Nearest(RenderScales, Settings.RenderScale),
            i => Change(() => Settings.RenderScale = RenderScales[i]), out _));
        Row("Interface size", Ui.Segments(new[] { "Small", "Normal", "Large" }, Nearest(UiScales, Settings.UiScale),
            i => Change(() => Settings.UiScale = UiScales[i]), out _));

        var volume = new HBoxContainer();
        volume.AddThemeConstantOverride("separation", 14);
        var slider = new HSlider { MaxValue = 100, Step = 5, Value = Settings.Volume * 100, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        var percent = Ui.Text($"{slider.Value}%", Ui.Body, 17, Ui.Graphite);
        percent.CustomMinimumSize = new Vector2(44, 0);
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        slider.ValueChanged += v => { percent.Text = $"{v}%"; Change(() => Settings.Volume = (float)v / 100); };
        volume.AddChild(slider);
        volume.AddChild(percent);
        Row("Volume", volume);

        Items(("Back", () => _back()));
        Focus(first.First(b => b.ButtonPressed));
    }

    // Shown at each handover.
    public void ShowSummary(Handover h)
    {
        var job = h.Job;
        int costs = job.TotalCost;
        double planned = job.Phases.Sum(p => p.Days);
        int taken = (int)System.Math.Ceiling(h.Days - 0.01); // frame steps overshoot a whole day by a hair
        Board("Handed over", 72, $"{job.JobName} for {job.Client}, {job.Address}", null);
        var builder = new HBoxContainer();
        builder.AddThemeConstantOverride("separation", 14);
        builder.AddChild(new CompanyLogo { Company = Settings.Company, CustomMinimumSize = new Vector2(48, 48) });
        var builderName = Ui.Text(Settings.Company.Name, Ui.Display, 28, Ui.Graphite);
        builderName.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        builder.AddChild(builderName);
        _body.AddChild(builder);

        var rows = new System.Collections.Generic.List<(string, string)>
        {
            ("Built in", $"{taken} days, planned {planned}"),
            ("Contract", $"${job.Price:N0}"),
            ("Building costs", $"−${costs:N0}"),
        };
        if (h.Bonus > 0) rows.Add(("Premium bonus", $"+${h.Bonus:N0}"));
        if (h.Penalty > 0) rows.Add(($"{h.DaysLate} {(h.DaysLate == 1 ? "day" : "days")} late", $"−${h.Penalty:N0}"));
        rows.Add(("Reputation", h.Reputation >= 0 ? $"+{h.Reputation}" : $"{h.Reputation}"));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("v_separation", 8);
        foreach (var (label, value) in rows)
        {
            var l = Ui.Text(label, Ui.Body, 17, Ui.Steel);
            l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var v = Ui.Text(value, Ui.BodyMedium, 17, Ui.Graphite);
            v.HorizontalAlignment = HorizontalAlignment.Right;
            grid.AddChild(l);
            grid.AddChild(v);
        }
        var profit = new HBoxContainer();
        var pl = Ui.Text("Profit before wages", Ui.Body, 20, Ui.Graphite);
        pl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        pl.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        profit.AddChild(pl);
        profit.AddChild(Ui.Text($"${job.Price - costs - h.Penalty + h.Bonus:N0}", Ui.Display, 60, Ui.Graphite));
        var stats = new VBoxContainer();
        stats.AddThemeConstantOverride("separation", 12);
        stats.AddChild(grid);
        stats.AddChild(new HSeparator());
        stats.AddChild(profit);
        _body.AddChild(stats);

        Items(("Back to the street", Resume), ("Quit to title", QuitToTitle));
    }

    // The end of a game: bankrupt, or the street is full.
    public void ShowEnd(string heading, string info)
    {
        Board(heading, 72, info, "Esc and Quit to title start over.");
        Items(("Look at the street", Resume), ("Quit to title", QuitToTitle), ("Quit game", Quit));
    }

    // Clears the board and opens it with a new heading.
    void Board(string heading, int size, string info, string footer)
    {
        _onTitle = false;
        _heading.Text = heading;
        _heading.LabelSettings.FontSize = size;
        _info.Text = info;
        _info.Visible = info != null;
        _footer.Text = footer;
        _footer.Visible = footer != null;
        foreach (var c in _body.GetChildren()) // detach now so new controls can be added right away; free later, the
        {                                      // button that opened this board may still be sending its click
            _body.RemoveChild(c);
            c.QueueFree();
        }
        _root.Visible = true;
        GetTree().Paused = true;
    }

    void Row(string label, Control control)
    {
        var row = new VBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(Ui.Text(label, Ui.Body, 15, Ui.Steel));
        row.AddChild(control);
        _body.AddChild(row);
    }

    Button Items(params (string text, System.Action action)[] items)
    {
        var hang = new MarginContainer();
        hang.AddThemeConstantOverride("margin_left", -26); // the orange marker hangs into the margin, text lines up with the heading
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 4);
        hang.AddChild(list);
        foreach (var (text, action) in items)
        {
            var b = new Button { Text = text, ThemeTypeVariation = "MenuItem", Alignment = HorizontalAlignment.Left };
            b.Pressed += action;
            b.MouseEntered += b.GrabFocus; // mouse and keyboard share one marker
            list.AddChild(b);
        }
        _body.AddChild(hang);
        if (_back == null) Focus(list.GetChild<Button>(0));
        return list.GetChild<Button>(0);
    }

    static void Focus(Control c) => c.CallDeferred(Control.MethodName.GrabFocus);

    static void Change(System.Action set)
    {
        set();
        Settings.Apply();
    }

    static int Nearest(float[] options, float value)
    {
        int best = 0;
        for (int i = 1; i < options.Length; i++)
            if (Mathf.Abs(options[i] - value) < Mathf.Abs(options[best] - value)) best = i;
        return best;
    }

    public void Dismiss() // dev autoplay: close whatever board is up and play on
    {
        _inGame = true;
        Resume();
    }

    void Resume()
    {
        _root.Visible = false;
        GetTree().Paused = false;
    }

    void QuitToTitle()
    {
        GetTree().Paused = false;
        GetTree().ReloadCurrentScene();
    }

    void Quit() => GetTree().Quit();

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed("ui_cancel")) return;
        if (_back != null) _back();
        else if (_root.Visible && !_onTitle) Resume();
        else if (!_root.Visible && _inGame) ShowPause();
        else return;
        GetViewport().SetInputAsHandled();
    }
}
