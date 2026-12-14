using Godot;

// Title screen and Esc pause menu: a tall site board on the left, the live street stays visible beside it.
// Pausing the tree stops game time and the camera.
public partial class GameMenu : CanvasLayer
{
    public System.Action Started;        // fired once when "New game" is pressed
    public System.Func<string> Summary;  // where the game stands, shown on the pause board

    const float BoardWidth = 480;
    bool _inGame;
    Control _root, _board;
    Label _info, _footer;
    VBoxContainer _buttons;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Layer = 10;

        _root = new Control { Theme = Ui.Theme, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        var board = new PanelContainer { AnchorBottom = 1, OffsetRight = BoardWidth };
        board.AddThemeStyleboxOverride("panel", Ui.Box(Ui.Chalk, 56, 64));
        _root.AddChild(_board = board);
        var col = new VBoxContainer();
        board.AddChild(col);

        col.AddChild(Ui.Text("ByteBuild", Ui.Display, 108, Ui.Graphite));
        _info = Ui.Text("", Ui.Body, 20, Ui.Steel);
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_info);

        col.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2 });
        var hang = new MarginContainer();
        hang.AddThemeConstantOverride("margin_left", -26); // the orange marker hangs into the margin, text lines up with the title
        hang.AddChild(_buttons = new VBoxContainer());
        _buttons.AddThemeConstantOverride("separation", 4);
        col.AddChild(hang);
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
        _info.Text = "Take the contract, pay the crews, hand over the keys.";
        _footer.Text = "Esc pauses the game.";
        SetButtons(("New game", () => { _inGame = true; Resume(); Started?.Invoke(); }), ("Quit", Quit));
        Open();
    }

    void ShowPause()
    {
        _info.Text = Summary?.Invoke() ?? "Paused";
        _footer.Text = "Quit to title ends this game. There is no saving yet.";
        SetButtons(("Resume", Resume), ("Quit to title", () => { GetTree().Paused = false; GetTree().ReloadCurrentScene(); }), ("Quit game", Quit));
        Open();
    }

    void SetButtons(params (string text, System.Action action)[] items)
    {
        foreach (var c in _buttons.GetChildren()) c.Free(); // Free, not QueueFree: the first new button must be child 0 now
        foreach (var (text, action) in items)
        {
            var b = new Button { Text = text, ThemeTypeVariation = "MenuItem", Alignment = HorizontalAlignment.Left };
            b.Pressed += action;
            b.MouseEntered += b.GrabFocus; // mouse and keyboard share one marker
            _buttons.AddChild(b);
        }
        _buttons.GetChild<Button>(0).CallDeferred(Control.MethodName.GrabFocus);
    }

    void Open()
    {
        _root.Visible = true;
        GetTree().Paused = true;
    }

    void Resume()
    {
        _root.Visible = false;
        GetTree().Paused = false;
    }

    void Quit() => GetTree().Quit();

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_inGame || !e.IsActionPressed("ui_cancel")) return;
        if (_root.Visible) Resume(); else ShowPause();
        GetViewport().SetInputAsHandled();
    }
}
