using Godot;

// Game speed, top right. Stops game time only; the camera keeps working. Space pauses, 1-3 pick a speed.
public partial class SpeedBar : PanelContainer
{
    static readonly double[] Speeds = { 0, 1, 5, 25 };
    public double Speed => Speeds[_index];
    public int Index => _index;

    int _index = 1, _resume = 1;
    Button[] _buttons;

    public override void _Ready()
    {
        Theme = Ui.Theme;
        AnchorLeft = AnchorRight = 1;
        OffsetRight = -20;
        OffsetTop = 20;
        GrowHorizontal = GrowDirection.Begin;
        AddThemeStyleboxOverride("panel", Ui.Box(Ui.Chalk, 6, 6));
        AddChild(Ui.Segments(new[] { "II", "1×", "5×", "25×" }, _index, Select, out _buttons));
        var tips = new[] { "Stop time (Space)", "Normal speed (1)", "Fast (2)", "Fastest (3)" };
        for (int i = 0; i < _buttons.Length; i++)
        {
            _buttons[i].TooltipText = tips[i];
            _buttons[i].FocusMode = FocusModeEnum.None; // keep Space for pausing, not for pressing a focused button
            _buttons[i].CustomMinimumSize = new Vector2(52, 0);
        }
    }

    public void Set(int i) => Select(i);

    void Select(int i)
    {
        if (i == 0 && _index != 0) _resume = _index;
        _index = i;
        _buttons[i].ButtonPressed = true;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        switch (k.Keycode)
        {
            case Key.Space: Select(_index == 0 ? _resume : 0); break;
            case Key.Key1: Select(1); break;
            case Key.Key2: Select(2); break;
            case Key.Key3: Select(3); break;
            default: return;
        }

        GetViewport().SetInputAsHandled();
    }
}