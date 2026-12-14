using System.Collections.Generic;
using Godot;

// A site vehicle: drives in along the road when Wanted, parks at Park, drives off when no longer wanted.
// Models face local -X (the cab end) unless FacesPlusX.
public partial class Vehicle : Node3D
{
    public enum State
    {
        Away,
        Arriving,
        Parked,
        Leaving
    }

    public State Now = State.Away;
    public Vector3 Park;
    public float ParkYaw, Lane = 12, Speed = 8;
    public bool Wanted;
    public bool FacesPlusX; // model front is +X (excavator) instead of -X (trucks)
    public double ParkedFor;
    public System.Action OnArrive;

    public Node3D
        Upper, Boom, Stick, Bucket, BucketDirt, Load, Spinner, Cargo, CargoTiles; // model parts, null if absent

    public CpuParticles3D DirtFall, Dust;

    const float Far = 70;
    public static readonly List<Vehicle> All = new(); // town traffic brakes for these too
    readonly Queue<Vector3> _path = new();
    double _blockedFor;

    public bool IsParked => Now == State.Parked;

    public override void _Ready()
    {
        Visible = false;
        All.Add(this);
    }

    public override void _ExitTree() => All.Remove(this);

    // Brake while another vehicle is close ahead; after a few seconds give way anyway so two vehicles can never deadlock.
    bool PathBlocked(Vector3 dir, double delta)
    {
        dir = (GetParent<Node3D>().GlobalBasis * dir).Normalized(); // vehicles of different teams share the roads: compare in world space
        foreach (var o in All)
        {
            if (o == this || !o.IsVisibleInTree()) continue;
            var d = o.GlobalPosition - GlobalPosition;
            d.Y = 0;
            float ahead = d.Dot(dir), side = (d - dir * ahead).Length();
            if (ahead > 0 && ahead < 9 && side < 2.8f) // in our lane, close in front
            {
                _blockedFor += delta;
                return _blockedFor < 4;
            }
        }

        _blockedFor = 0;
        return false;
    }

    public static double TimeScale = 1; // game speed: vehicles drive faster, slower or not at all with it

    public override void _Process(double delta)
    {
        delta *= TimeScale;
        float dt = (float)delta;
        if (Now == State.Away && Wanted)
        {
            Position = new Vector3(Far, 0, Lane);
            Rotation = new Vector3(0, FacesPlusX ? Mathf.Pi : 0, 0);
            Visible = true;
            Now = State.Arriving;
            _path.Enqueue(new Vector3(Park.X, 0, Lane));
            _path.Enqueue(Park);
            OnArrive?.Invoke();
        }
        else if (Now == State.Parked)
        {
            ParkedFor += delta;
            Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, ParkYaw, 3 * dt), 0);
            if (!Wanted) Leave();
        }

        Spinner?.RotateY(2 * dt);
        if (_path.Count == 0) return;

        var to = _path.Peek() - Position;
        float step = Speed * dt;
        if (to.Length() <= step)
        {
            Position = _path.Dequeue();
            if (_path.Count > 0) return;
            if (Now == State.Arriving)
            {
                Now = State.Parked;
                ParkedFor = 0;
            }
            else
            {
                Now = State.Away;
                Visible = false;
            }

            return;
        }

        var dir = to.Normalized();
        if (PathBlocked(dir, delta)) return;
        Position += dir * step;
        Rotation = new Vector3(0,
            Mathf.LerpAngle(Rotation.Y, Mathf.Atan2(dir.Z, -dir.X) + (FacesPlusX ? Mathf.Pi : 0), 5 * dt), 0);
    }

    public void Leave()
    {
        if (Now != State.Parked) return;
        Now = State.Leaving;
        _path.Enqueue(new Vector3(Park.X, 0, Lane));
        _path.Enqueue(new Vector3(-Far, 0, Lane));
    }

    // ---------- models ----------

    static readonly Material Tyre = House.Mat(new Color(0.06f, 0.06f, 0.06f), 0.9f);
    static readonly Material Steel = House.Mat(new Color(0.35f, 0.35f, 0.36f), 0.4f, 0.8f);
    static readonly Material Glass = House.Mat(new Color(0.12f, 0.16f, 0.2f), 0.05f);
    static readonly Material Soil = House.Mat(new Color(0.36f, 0.27f, 0.18f), 1);

    static void Wheels(Node3D v, params float[] xs)
    {
        foreach (var x in xs)
        foreach (var z in new[] { 1.05f, -1.05f })
            v.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.35f },
                Position = new Vector3(x, 0.5f, z), RotationDegrees = new Vector3(90, 0, 0), MaterialOverride = Tyre
            });
    }

    static void Cab(Vehicle v, Color paint)
    {
        var m = House.Mat(paint, 0.35f, 0.3f);
        House.MakeBox(v, new Vector3(0.3f, 0.9f, 0), new Vector3(7.6f, 0.4f, 2.1f), Steel);
        House.MakeBox(v, new Vector3(-3.0f, 1.9f, 0), new Vector3(1.8f, 1.9f, 2.4f), m);
        House.MakeBox(v, new Vector3(-3.92f, 2.2f, 0), new Vector3(0.04f, 0.9f, 2.1f), Glass);
        House.MakeBox(v, new Vector3(-3.0f, 2.25f, 1.21f), new Vector3(1.2f, 0.7f, 0.04f), Glass);
        House.MakeBox(v, new Vector3(-3.0f, 2.25f, -1.21f), new Vector3(1.2f, 0.7f, 0.04f), Glass);
    }

    // Builds a box spanning from a to b in the local XY plane (a beam, boom or cylinder).
    static MeshInstance3D Beam(Node3D parent, Vector2 a, Vector2 b, float thick, float width, Material m, float z = 0)
    {
        var d = b - a;
        var mi = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(d.Length(), thick, width) },
            Position = new Vector3((a.X + b.X) / 2, (a.Y + b.Y) / 2, z),
            Rotation = new Vector3(0, 0, Mathf.Atan2(d.Y, d.X)),
            MaterialOverride = m,
        };
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Cyl(Node3D parent, Vector3 at, float r, float h, Vector3 rotDeg, Material m)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h }, Position = at,
            RotationDegrees = rotDeg, MaterialOverride = m
        };
        parent.AddChild(mi);
        return mi;
    }

    static CpuParticles3D Particles(Node3D parent, Material m, float size, int amount, float speed, Vector3 at)
    {
        var p = new CpuParticles3D
        {
            Emitting = false, Amount = amount, Lifetime = 1.2f, LocalCoords = false, Position = at,
            Mesh = new BoxMesh { Size = Vector3.One * size, Material = m },
            Direction = Vector3.Down, Spread = 25, InitialVelocityMin = speed * 0.5f, InitialVelocityMax = speed,
            ScaleAmountMin = 0.5f, ScaleAmountMax = 1.3f,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(0.3f, 0.1f, 0.4f),
        };
        parent.AddChild(p);
        return p;
    }

    // Tracked excavator; front (cab and arm) is +X.
    public static Vehicle Excavator()
    {
        var yellow = House.Mat(new Color(0.95f, 0.66f, 0.06f), 0.4f, 0.2f);
        var yellowDark = House.Mat(new Color(0.8f, 0.55f, 0.05f), 0.45f, 0.2f);
        var black = House.Mat(new Color(0.05f, 0.05f, 0.05f), 0.7f);
        var grey = House.Mat(new Color(0.22f, 0.22f, 0.23f), 0.6f, 0.4f);
        var chrome = House.Mat(new Color(0.85f, 0.85f, 0.88f), 0.12f, 1f);
        var lamp = House.Mat(new Color(1f, 0.97f, 0.85f), 0.1f);
        var ex = new Vehicle { FacesPlusX = true };

        // Undercarriage: two rounded tracks with treads.
        foreach (var z in new[] { 0.95f, -0.95f })
        {
            House.MakeBox(ex, new Vector3(0, 0.4f, z), new Vector3(2.8f, 0.76f, 0.58f), black);
            Cyl(ex, new Vector3(1.4f, 0.4f, z), 0.38f, 0.58f, new Vector3(90, 0, 0), black);
            Cyl(ex, new Vector3(-1.4f, 0.4f, z), 0.38f, 0.58f, new Vector3(90, 0, 0), black);
            Cyl(ex, new Vector3(1.4f, 0.4f, z), 0.2f, 0.62f, new Vector3(90, 0, 0), grey);
            Cyl(ex, new Vector3(-1.4f, 0.4f, z), 0.2f, 0.62f, new Vector3(90, 0, 0), grey);
            House.MakeBox(ex, new Vector3(0, 0.45f, z), new Vector3(2.6f, 0.3f, 0.62f), grey); // track frame
            for (float x = -1.3f; x <= 1.3f; x += 0.22f)
                House.MakeBox(ex, new Vector3(x, 0.8f, z), new Vector3(0.08f, 0.04f, 0.6f), grey);
        }

        House.MakeBox(ex, new Vector3(0, 0.6f, 0), new Vector3(1.6f, 0.35f, 1.4f), grey);

        // Upper structure, turns on the turntable.
        ex.Upper = new Node3D { Position = new Vector3(0, 0.85f, 0) };
        ex.AddChild(ex.Upper);
        var u = ex.Upper;
        Cyl(u, new Vector3(0, 0.05f, 0), 0.95f, 0.15f, Vector3.Zero, black);
        House.MakeBox(u, new Vector3(-0.35f, 0.55f, 0), new Vector3(2.5f, 0.85f, 2.2f), yellow);
        House.MakeBox(u, new Vector3(-1.8f, 0.5f, 0), new Vector3(0.5f, 0.85f, 2.25f), grey); // counterweight
        House.MakeBox(u, new Vector3(-0.95f, 1.08f, -0.45f), new Vector3(1.3f, 0.22f, 1.25f),
            yellowDark); // engine cover
        for (float x = -1.45f; x < -0.4f; x += 0.15f)
            House.MakeBox(u, new Vector3(x, 1.2f, -0.45f), new Vector3(0.05f, 0.02f, 1f), black); // vent slots
        Cyl(u, new Vector3(-0.7f, 1.45f, -0.85f), 0.06f, 0.55f, Vector3.Zero, black); // exhaust
        House.MakeBox(u, new Vector3(-0.35f, 1.12f, -1.08f), new Vector3(1.8f, 0.04f, 0.04f), black); // handrail
        // Cab: glass box with black pillars and a roof.
        var glass = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.25f, 0.35f, 0.4f, 0.45f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.05f, Metallic = 0.4f
        };
        var cab = new Vector3(0.35f, 1.62f, 0.58f);
        House.MakeBox(u, cab, new Vector3(1.0f, 1.2f, 0.92f), glass);
        House.MakeBox(u, cab + new Vector3(-0.1f, -0.2f, 0), new Vector3(0.35f, 0.35f, 0.4f), black); // seat
        foreach (var (px, pz) in new[] { (0.5f, 0.46f), (0.5f, -0.46f), (-0.5f, 0.46f), (-0.5f, -0.46f) })
            House.MakeBox(u, cab + new Vector3(px, 0, pz), new Vector3(0.06f, 1.2f, 0.06f), black);
        House.MakeBox(u, cab + new Vector3(0, 0.63f, 0), new Vector3(1.1f, 0.07f, 1.0f), yellow);
        House.MakeBox(u, cab + new Vector3(0.52f, 0.5f, 0.25f), new Vector3(0.06f, 0.1f, 0.18f), lamp);

        // Boom → stick → bucket, each turning on its own joint; hydraulic cylinders follow the joints.
        ex.Boom = new Node3D { Position = new Vector3(0.75f, 0.85f, -0.3f) };
        u.AddChild(ex.Boom);
        var bend = new Vector2(1.5f, 1.85f);
        var tip = new Vector2(4.0f, 1.35f);
        Beam(ex.Boom, Vector2.Zero, bend, 0.42f, 0.38f, yellow);
        Beam(ex.Boom, bend, tip, 0.36f, 0.34f, yellow);
        Cyl(ex.Boom, new Vector3(bend.X, bend.Y, 0), 0.22f, 0.42f, new Vector3(90, 0, 0), yellowDark);

        ex.Stick = new Node3D { Position = new Vector3(tip.X, tip.Y, 0) };
        ex.Boom.AddChild(ex.Stick);
        Beam(ex.Stick, new Vector2(0, 0.5f), new Vector2(0, -2.3f), 0.3f, 0.3f, yellow);
        Cyl(ex.Stick, Vector3.Zero, 0.17f, 0.36f, new Vector3(90, 0, 0), yellowDark);

        ex.Bucket = new Node3D { Position = new Vector3(0, -2.3f, 0) };
        ex.Stick.AddChild(ex.Bucket);
        Cyl(ex.Bucket, Vector3.Zero, 0.12f, 0.4f, new Vector3(90, 0, 0), chrome);
        House.MakeBox(ex.Bucket, new Vector3(0.1f, -0.3f, 0), new Vector3(0.7f, 0.5f, 0.95f), grey); // back
        House.MakeBox(ex.Bucket, new Vector3(0.42f, -0.5f, 0), new Vector3(0.12f, 0.12f, 0.95f), grey); // cutting edge
        for (int i = 0; i < 4; i++)
            House.MakeBox(ex.Bucket, new Vector3(0.55f, -0.55f, -0.36f + i * 0.24f), new Vector3(0.2f, 0.07f, 0.09f),
                chrome);
        ex.BucketDirt = House.MakeBox(ex.Bucket, new Vector3(0.2f, -0.05f, 0), new Vector3(0.6f, 0.22f, 0.85f), Soil);

        // Anchor points for the cylinders.
        Node3D Anchor(Node3D parent, float x, float y, float z = 0)
        {
            var n = new Node3D { Position = new Vector3(x, y, z) };
            parent.AddChild(n);
            return n;
        }

        foreach (var z in new[] { 0.24f, -0.24f })
            Piston.Make(ex, Anchor(ex.Boom, 0.3f, -0.4f, z), Anchor(ex.Boom, 1.15f, 1.25f, z), 0.1f, 1.0f, yellowDark,
                chrome);
        Piston.Make(ex, Anchor(ex.Boom, 1.6f, 2.15f), Anchor(ex.Stick, -0.05f, 0.75f), 0.09f, 1.2f, yellowDark, chrome);
        Piston.Make(ex, Anchor(ex.Stick, -0.3f, 0.2f), Anchor(ex.Bucket, -0.25f, 0.05f), 0.07f, 1.0f, yellowDark,
            chrome);

        // Dirt falling out of the bucket, dust while digging (world-space particles).
        ex.DirtFall = Particles(ex.Bucket, Soil, 0.16f, 60, 1.6f, new Vector3(0.2f, -0.2f, 0));
        var dust = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.6f, 0.52f, 0.42f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 1, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
        ex.Dust = Particles(ex.Bucket, dust, 0.25f, 30, 0.4f, new Vector3(0.4f, -0.5f, 0));
        ex.Dust.Mesh = new SphereMesh { Radius = 0.3f, Height = 0.6f, RadialSegments = 8, Rings = 4, Material = dust };
        ex.Dust.Gravity = new Vector3(0, 0.6f, 0);
        ex.Dust.Lifetime = 1.5f;
        return ex;
    }

    public static Vehicle DumpTruck()
    {
        var v = new Vehicle { Speed = 9 };
        Cab(v, new Color(0.75f, 0.12f, 0.1f));
        var bed = House.Mat(new Color(0.45f, 0.45f, 0.42f), 0.6f, 0.5f);
        House.MakeBox(v, new Vector3(1.0f, 1.2f, 0), new Vector3(4.8f, 0.15f, 2.4f), bed);
        House.MakeBox(v, new Vector3(1.0f, 1.8f, 1.17f), new Vector3(4.8f, 1.1f, 0.08f), bed);
        House.MakeBox(v, new Vector3(1.0f, 1.8f, -1.17f), new Vector3(4.8f, 1.1f, 0.08f), bed);
        House.MakeBox(v, new Vector3(3.37f, 1.8f, 0), new Vector3(0.08f, 1.1f, 2.4f), bed);
        House.MakeBox(v, new Vector3(-1.37f, 1.9f, 0), new Vector3(0.08f, 1.3f, 2.4f), bed);
        v.Load = new Node3D { Position = new Vector3(1.0f, 1.25f, 0) };
        v.AddChild(v.Load);
        House.MakeBox(v.Load, new Vector3(0, 0.5f, 0), new Vector3(4.6f, 1.0f, 2.25f), Soil);
        Wheels(v, -3f, 0.8f, 2.3f);
        return v;
    }

    public static Vehicle MixerTruck()
    {
        var v = new Vehicle { Speed = 7 };
        Cab(v, new Color(0.95f, 0.95f, 0.93f));
        var tilt = new Node3D
        {
            Position = new Vector3(0.9f, 2.4f, 0), RotationDegrees = new Vector3(0, 0, -78)
        }; // drum axis along x, opening raised at the back
        v.AddChild(tilt);
        v.Spinner = new Node3D();
        tilt.AddChild(v.Spinner);
        var drum = House.Mat(new Color(0.9f, 0.55f, 0.1f), 0.4f, 0.4f);
        v.Spinner.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.7f, BottomRadius = 1.1f, Height = 4f }, MaterialOverride = drum
        });
        House.MakeBox(v.Spinner, new Vector3(0.95f, 0, 0), new Vector3(0.12f, 3.4f, 0.35f),
            House.Mat(new Color(0.9f, 0.9f, 0.9f), 0.4f));
        var chute = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.35f, 0.08f, 2.4f) }, Position = new Vector3(3.3f, 1.4f, -1.5f),
            RotationDegrees = new Vector3(-25, 0, 0), MaterialOverride = Steel
        };
        v.AddChild(chute);
        Wheels(v, -3f, 0.8f, 2.3f);
        return v;
    }

    public static Vehicle Flatbed()
    {
        var v = new Vehicle { Speed = 9 };
        Cab(v, new Color(0.15f, 0.3f, 0.6f));
        House.MakeBox(v, new Vector3(1.0f, 1.2f, 0), new Vector3(5f, 0.15f, 2.4f),
            House.Mat(new Color(0.4f, 0.3f, 0.2f), 0.8f));
        v.Cargo = Pallets(v, new Vector3(-0.6f, 1.28f, 0), 3, 1.6f, false);
        v.CargoTiles = Pallets(v, new Vector3(-0.6f, 1.28f, 0), 3, 1.6f, true);
        Wheels(v, -3f, 0.8f, 2.3f);
        return v;
    }

    // A row of pallets stacked with bricks or roof tiles; returns the parent so it can be shown or hidden.
    public static Node3D Pallets(Node3D parent, Vector3 at, int count, float spacing, bool tiles)
    {
        var row = new Node3D { Position = at };
        parent.AddChild(row);
        var wood = House.Mat(new Color(0.7f, 0.55f, 0.35f), 0.9f);
        var stack = tiles
            ? House.Mat(new Color(0.55f, 0.22f, 0.15f), 0.7f)
            : House.Mat(new Color(0.74f, 0.46f, 0.34f), 0.95f);
        for (int i = 0; i < count; i++)
        {
            var p = new Node3D { Position = new Vector3(i * spacing, 0, 0) };
            row.AddChild(p);
            House.MakeBox(p, new Vector3(0, 0.07f, 0), new Vector3(1.2f, 0.14f, 1.0f), wood);
            House.MakeBox(p, new Vector3(0, 0.14f + (tiles ? 0.35f : 0.45f), 0),
                new Vector3(1.1f, tiles ? 0.7f : 0.9f, 0.95f), stack);
        }

        return row;
    }
}