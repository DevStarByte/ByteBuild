using Godot;

// Strategy view: WASD/arrows pan, right mouse drag rotates, wheel zooms.
public partial class StrategyCamera : Node3D
{
    float _yaw = -0.6f, _pitch = -0.7f, _distance = 45f;
    Camera3D _cam;

    public override void _Ready()
    {
        _cam = new Camera3D { Far = 3000 };
        AddChild(_cam);
        Apply();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && Input.IsMouseButtonPressed(MouseButton.Right))
        {
            _yaw -= m.Relative.X * 0.005f;
            _pitch = Mathf.Clamp(_pitch - m.Relative.Y * 0.005f, -1.45f, -0.15f);
        }
        else if (e is InputEventMouseButton b && b.Pressed)
        {
            if (b.ButtonIndex == MouseButton.WheelUp) _distance = Mathf.Max(8, _distance * 0.9f);
            if (b.ButtonIndex == MouseButton.WheelDown) _distance = Mathf.Min(200, _distance * 1.1f);
        }
        Apply();
    }

    public override void _Process(double delta)
    {
        var input = new Vector2(
            (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right) ? 1 : 0) - (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left) ? 1 : 0),
            (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down) ? 1 : 0) - (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up) ? 1 : 0));
        if (input == Vector2.Zero) return;
        var move = new Vector3(input.X, 0, input.Y).Rotated(Vector3.Up, _yaw) * _distance * (float)delta;
        Position += move;
    }

    void Apply()
    {
        Rotation = new Vector3(0, _yaw, 0);
        _cam.Position = new Vector3(0, 0, _distance).Rotated(Vector3.Right, _pitch);
        _cam.LookAt(GlobalPosition, Vector3.Up);
    }
}
