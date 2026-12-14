using System.Collections.Generic;
using System.Linq;
using Godot;

// Everything that moves in town but is not the player's company: traffic, people on the pavements and in the park,
// and sailing boats in the harbour. Runs in real time (cars at 25x would look silly) and stands still while paused.
public partial class TownLife : Node3D
{
    public float[] Avenues = { -100, 0, 100 };
    public float QuayZ = -160;
    public Rect2 Park; // x/z extent of the park

    const float Reach = 230; // cars wrap round beyond this distance from the centre

    class Car
    {
        public Node3D Node;
        public Vector3 Dir;
        public float Speed, Blocked;
    }

    readonly List<Car> _cars = new();
    readonly List<Worker> _walkers = new();
    readonly List<(Node3D boat, float radius, float speed, Vector3 centre)> _boats = new();
    readonly RandomNumberGenerator _rng = new() { Seed = 77 };
    float _t;

    public override void _Ready()
    {
        Color[] paint = { new(0.75f, 0.1f, 0.1f), new(0.15f, 0.25f, 0.55f), new(0.9f, 0.9f, 0.88f), new(0.12f, 0.12f, 0.13f), new(0.55f, 0.56f, 0.58f), new(0.2f, 0.45f, 0.3f), new(0.85f, 0.65f, 0.15f) };
        foreach (var d in Career.Districts)
            for (int i = 0; i < 6; i++) // east-west streets: drive on the right
            {
                bool west = i % 2 == 0;
                AddCar(new Vector3(_rng.RandfRange(-Reach, Reach), 0, d.Z + (west ? 12 : 16)), west ? Vector3.Left : Vector3.Right, paint[_rng.RandiRange(0, paint.Length - 1)]);
            }
        foreach (var ax in Avenues)
            for (int i = 0; i < 4; i++)
            {
                bool south = i % 2 == 0;
                AddCar(new Vector3(ax + (south ? -2 : 2), 0, _rng.RandfRange(QuayZ + 10, 200)), south ? Vector3.Back : Vector3.Forward, paint[_rng.RandiRange(0, paint.Length - 1)]);
            }

        Color[] hair = { new(0.1f, 0.08f, 0.06f), new(0.45f, 0.3f, 0.15f), new(0.8f, 0.65f, 0.35f), new(0.6f, 0.6f, 0.6f), new(0.35f, 0.15f, 0.08f) };
        Color[] skin = { new(0.87f, 0.68f, 0.55f), new(0.55f, 0.38f, 0.27f), new(0.95f, 0.78f, 0.65f), new(0.72f, 0.52f, 0.38f), new(0.4f, 0.27f, 0.18f) };
        Color[] shirts = { new(0.2f, 0.4f, 0.7f), new(0.8f, 0.3f, 0.3f), new(0.9f, 0.9f, 0.85f), new(0.3f, 0.6f, 0.4f), new(0.95f, 0.75f, 0.3f), new(0.4f, 0.3f, 0.55f), new(0.25f, 0.25f, 0.27f) };
        Color[] trousers = { new(0.15f, 0.2f, 0.35f), new(0.3f, 0.28f, 0.25f), new(0.12f, 0.12f, 0.13f), new(0.6f, 0.55f, 0.45f) };
        for (int i = 0; i < 40; i++)
        {
            var w = Worker.Make(hair[_rng.RandiRange(0, hair.Length - 1)], skin[_rng.RandiRange(0, skin.Length - 1)],
                shirts[_rng.RandiRange(0, shirts.Length - 1)], true, trousers[_rng.RandiRange(0, trousers.Length - 1)]);
            w.Speed = _rng.RandfRange(0.9f, 1.4f);
            w.Position = Somewhere(i);
            AddChild(w);
            _walkers.Add(w);
        }

        for (int i = 0; i < 2; i++) // sailing boats circling in the harbour
        {
            var boat = new Node3D();
            AddChild(boat);
            House.MakeBox(boat, new Vector3(0, -0.45f, 0), new Vector3(2f, 0.8f, 6f), House.Mat(i == 0 ? new Color(0.92f, 0.92f, 0.9f) : new Color(0.15f, 0.25f, 0.45f), 0.5f));
            House.MakeBox(boat, new Vector3(0, 3f, 0.5f), new Vector3(0.1f, 6f, 0.1f), House.Mat(new Color(0.45f, 0.33f, 0.22f), 0.8f));
            boat.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.05f, 5f, 3.2f), LeftToRight = 1 }, Position = new Vector3(0, 3.3f, -0.9f),
                MaterialOverride = House.Mat(new Color(0.97f, 0.96f, 0.92f), 0.8f),
            });
            _boats.Add((boat, 30 + i * 22, 0.06f - i * 0.02f, new Vector3(i == 0 ? 20 : -30, 0, QuayZ - 70 - i * 30)));
        }
    }

    void AddCar(Vector3 at, Vector3 dir, Color colour)
    {
        var car = new Node3D { Position = at, Rotation = new Vector3(0, Mathf.Atan2(-dir.Z, dir.X), 0) }; // model's front is +X
        AddChild(car);
        var body = House.Mat(colour, 0.3f, 0.4f);
        var glass = House.Mat(new Color(0.1f, 0.13f, 0.16f), 0.05f);
        var tyre = House.Mat(new Color(0.05f, 0.05f, 0.05f), 0.9f);
        House.MakeBox(car, new Vector3(0, 0.55f, 0), new Vector3(4.2f, 0.65f, 1.8f), body);
        House.MakeBox(car, new Vector3(-0.3f, 1.1f, 0), new Vector3(2.2f, 0.5f, 1.6f), glass);
        House.MakeBox(car, new Vector3(-0.3f, 1.37f, 0), new Vector3(2.1f, 0.05f, 1.55f), body);
        foreach (var x in new[] { -1.35f, 1.35f })
            foreach (var z in new[] { -0.85f, 0.85f })
                car.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.34f, Height = 0.22f }, Position = new Vector3(x, 0.34f, z), RotationDegrees = new Vector3(90, 0, 0), MaterialOverride = tyre });
        _cars.Add(new Car { Node = car, Dir = dir, Speed = _rng.RandfRange(9, 13) });
    }

    // A pavement spot on a random street, or a spot in the park for every fourth walker.
    Vector3 Somewhere(int who)
    {
        if (who % 4 == 0)
            return new Vector3(_rng.RandfRange(Park.Position.X + 4, Park.End.X - 4), 0.03f, _rng.RandfRange(Park.Position.Y + 4, Park.End.Y - 4));
        var d = Career.Districts[_rng.RandiRange(0, Career.Districts.Length - 1)];
        return new Vector3(_rng.RandfRange(-96, 96), 0.2f, d.Z + (_rng.Randf() < 0.5f ? 9 : 19));
    }

    public override void _Process(double delta)
    {
        if (Vehicle.TimeScale == 0) return; // the game is paused
        float dt = (float)delta;
        _t += dt;

        foreach (var c in _cars)
        {
            var at = c.Node.GlobalPosition;
            bool blocked = _cars.Any(o => o != c && Ahead(at, c.Dir, o.Node.GlobalPosition))
                           || Vehicle.All.Any(v => v.IsVisibleInTree() && Ahead(at, c.Dir, v.GlobalPosition));
            c.Blocked = blocked ? c.Blocked + dt : 0;
            if (blocked && c.Blocked < 3) continue; // queue behind; after a while squeeze past
            var p = c.Node.Position + c.Dir * c.Speed * dt;
            if (c.Dir.X != 0 && Mathf.Abs(p.X) > Reach) p.X = -Mathf.Sign(p.X) * Reach;
            if (c.Dir.Z > 0 && p.Z > 200) p.Z = QuayZ + 6;
            if (c.Dir.Z < 0 && p.Z < QuayZ + 6) p.Z = 200;
            c.Node.Position = p;
        }

        for (int i = 0; i < _walkers.Count; i++)
        {
            var w = _walkers[i];
            if (!w.Busy)
            {
                var to = Somewhere(i);
                if (to.Y > 0.1f) to.Z = w.Position.Y > 0.1f && _rng.Randf() < 0.8f ? w.Position.Z : to.Z; // mostly stay on the same pavement
                w.Steps.Enqueue(new Worker.Step(new List<Vector3> { to }, _rng.RandfRange(1, 5), Worker.Anim.Idle, to + Vector3.Forward, null));
            }
            w.Tick(dt);
        }

        foreach (var (boat, r, speed, centre) in _boats)
        {
            float a = _t * speed;
            boat.Position = centre + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r * 0.6f);
            boat.Rotation = new Vector3(0, Mathf.Atan2(-Mathf.Sin(a), Mathf.Cos(a) * 0.6f), Mathf.Sin(_t * 0.8f) * 0.04f); // bow along the course, rocking a little
        }
    }

    // Something within 8 m in front of `at`, in the same lane.
    static bool Ahead(Vector3 at, Vector3 dir, Vector3 other)
    {
        var d = other - at;
        d.Y = 0;
        float ahead = d.Dot(dir);
        return ahead > 0.5f && ahead < 8 && (d - dir * ahead).Length() < 1.6f;
    }
}
