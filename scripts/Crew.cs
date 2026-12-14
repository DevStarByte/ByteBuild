using System.Collections.Generic;
using System.Diagnostics;
using Godot;

// The site crew: hands each idle worker its next job for the current phase and plans walking routes
// around the house (on the ring between walls and scaffolding) and in through the front door.
public partial class Crew : Node3D
{
    // The building being worked on decides the walking ring (just outside its walls) and where its door is.
    BuildingType _type;
    float RX, RZ;
    Vector3 DoorOut, DoorIn;
    Vector2[] Corners;

    public Crew() => SetType(BuildingType.All[0]);

    public void SetType(BuildingType t)
    {
        _type = t;
        RX = t.W / 2 + 0.35f;
        RZ = t.D / 2 + 0.45f;
        DoorOut = new Vector3(t.DoorX, 0, RZ);
        DoorIn = new Vector3(t.DoorX, 0.32f, t.D / 2 - 0.7f);
        Corners = new[] { new Vector2(RX, RZ), new Vector2(-RX, RZ), new Vector2(-RX, -RZ), new Vector2(RX, -RZ) };
        foreach (var w in _workers) w.Steps.Clear();
    }

    // Scaffold planks are at 1.33 m and every 1.5 m above; the highest one below `height`, or the ground.
    static float Plank(float height) => height < 1.4f ? 0 : 1.33f + 1.5f * Mathf.Floor((height - 1.4f) / 1.5f);

    readonly List<Worker> _workers = new();
    readonly RandomNumberGenerator _rng = new() { Seed = 42 };
    int _phase = -2;

    static readonly Material Brick = House.Mat(new Color(0.74f, 0.46f, 0.34f), 0.95f);
    static readonly Material Tile = House.Mat(new Color(0.6f, 0.24f, 0.16f), 0.7f);
    static readonly Material Timber = House.Mat(new Color(0.55f, 0.37f, 0.22f), 0.8f);
    static readonly Material Bucket = House.Mat(new Color(0.85f, 0.85f, 0.82f), 0.5f);

    // A rival's crew: a few figures in the rival's vest colour and no site container.
    public int Figures = Career.MaxStaff;
    public bool Container = true;
    public Color? Vest;

    public override void _Ready()
    {
        if (Container) BuildContainer();
        var hats = new[]
        {
            new Color(1f, 0.85f, 0.1f), new Color(0.95f, 0.95f, 0.95f), new Color(1f, 0.85f, 0.1f),
            new Color(0.2f, 0.45f, 0.85f)
        };
        var skins = new[]
        {
            new Color(0.87f, 0.68f, 0.55f), new Color(0.55f, 0.38f, 0.27f), new Color(0.95f, 0.78f, 0.65f),
            new Color(0.72f, 0.52f, 0.38f)
        };
        for (int i = 0; i < Figures; i++) // one figure per possible employee; Tick shows as many as are at work
        {
            var w = Worker.Make(hats[i % hats.Length], skins[(i * 3) % skins.Length], Vest);
            w.Position = IdleSpot(i);
            w.Speed = 1.3f + (i % 4) * 0.08f;
            AddChild(w);
            _workers.Add(w);
        }

        Visible = false;
    }

    // Site container where the crew waits.
    void BuildContainer()
    {
        var hut = House.Mat(new Color(0.2f, 0.35f, 0.55f), 0.5f, 0.3f);
        House.MakeBox(this, new Vector3(-10, 1.3f, -2), new Vector3(2.4f, 2.6f, 6), hut);
        House.MakeBox(this, new Vector3(-8.79f, 1.6f, -3.2f), new Vector3(0.04f, 0.8f, 1.4f),
            House.Mat(new Color(0.15f, 0.2f, 0.25f), 0.05f));
        House.MakeBox(this, new Vector3(-8.79f, 1.05f, -0.2f), new Vector3(0.04f, 2.0f, 0.9f),
            House.Mat(new Color(0.9f, 0.9f, 0.9f), 0.5f));
    }

    static Vector3 IdleSpot(int i) => new(-8.2f + (i / 4) * 0.8f, 0, -0.8f - (i % 4) * 0.9f);

    // phase: -1 not started, HousePhases.Length when finished. working: false while waiting for machines or materials.
    public void Tick(float dt, int phase, float p, bool working, int count)
    {
        Visible = phase >= 0;
        for (int i = 0; i < _workers.Count; i++) _workers[i].Visible = i < count;
        if (!Visible) return;
        if (phase != _phase)
        {
            _phase = phase;
            foreach (var w in _workers) w.Steps.Clear(); // current step finishes, then new jobs for the new phase
        }

        for (int i = 0; i < _workers.Count; i++)
        {
            var w = _workers[i];
            if (!w.Busy) Assign(w, i, phase, p, working);
            w.Tick(dt);
        }
    }

    void Assign(Worker w, int i, int phase, float p, bool working)
    {
        var at = w.Position;
        if (!working || phase >= Construction.HousePhases.Length || (phase == 0 && i > 0))
        {
            Go(w, Direct(at, IdleSpot(i)), 3, Worker.Anim.Idle, IdleSpot(i) + Vector3.Right, null);
            return;
        }

        switch (phase)
        {
            case 0: // banksman: watches the excavator from the pit edge
            {
                var spot = new Vector3(4, 0, RZ + 0.9f);
                Go(w, Direct(at, spot), 4, Worker.Anim.Wave, new Vector3(-2, 0, 7.6f), null);
                break;
            }
            case 1: // in the pit, on the rising slab
            {
                float slab = Mathf.Clamp((p - 0.3f) / 0.7f, 0, 1);
                var spot = new Vector3(_rng.RandfRange(-_type.W / 2 + 0.6f, _type.W / 2 - 0.6f), -House.Dig + (House.Dig + 0.3f) * slab,
                    _rng.RandfRange(-_type.D / 2 + 0.6f, _type.D / 2 - 0.6f));
                Go(w, Direct(at, spot), _rng.RandfRange(2.5f, 4.5f), Worker.Anim.Shovel, spot + new Vector3(0, 0, -1),
                    null);
                break;
            }
            case 2: // masons: fetch bricks from a pallet, lay them on the wall
            case 3: // roofers: timber first, then tiles
            {
                bool walls = phase == 2;
                float left = walls ? 1 - p : 1 - Mathf.Clamp((p - 0.3f) / 0.7f, 0, 1);
                int pallets = Mathf.Max(1, Mathf.CeilToInt(left * 5));
                var pallet = new Vector3(8.5f, 0, 3 - _rng.RandiRange(0, pallets - 1) * 1.6f);
                float lvl = walls ? Plank(p * _type.H) : _type.FlatRoof ? Plank(_type.H + 0.3f) : 2.83f; // roofers stand at the eaves
                var spot = RingPoint(lvl, walls);
                var carry = walls ? Brick : p < 0.3f ? Timber : Tile;
                Go(w, Route(at, pallet, 0), 1.0f, Worker.Anim.Shovel, pallet + Vector3.Right, null);
                Go(w, Route(pallet, spot, lvl), walls ? 2.5f : 3f, walls ? Worker.Anim.Hammer : Worker.Anim.Reach,
                    new Vector3(0, spot.Y, 0), carry);
                break;
            }
            case 4: // plasterers outside first, then fitters inside
            {
                if (p < 0.4f || i % 2 == 0 && p < 0.6f)
                {
                    var spot = RingPoint(0, true);
                    Go(w, Route(at, spot, 0), 4, Worker.Anim.Plaster, new Vector3(0, 0, 0), Bucket);
                }
                else
                {
                    var spot = _type.Kind == Kind.House
                        ? new Vector3(_rng.RandfRange(-4.6f, 0.6f), 0.32f, _rng.RandfRange(0.8f, 3.6f)) // the living room: other rooms are walled off
                        : new Vector3(_rng.RandfRange(-_type.W / 2 + 1.5f, _type.W / 2 - 1.5f), 0.32f, _rng.RandfRange(0.5f, _type.D / 2 - 1.2f));
                    Go(w, Route(at, spot, 0), _rng.RandfRange(3, 5), Worker.Anim.Hammer, spot + new Vector3(-1, 0, 0),
                        null);
                }

                break;
            }
        }
    }

    static void Go(Worker w, List<Vector3> path, float seconds, Worker.Anim anim, Vector3 face, Material carry) =>
        w.Steps.Enqueue(new Worker.Step(path, seconds, anim, face, carry));

    static List<Vector3> Direct(Vector3 from, Vector3 to) => new() { to };

    // A random working spot on the ring; front/back walls only for roofers so they stand under the eaves.
    Vector3 RingPoint(float lvl, bool allSides)
    {
        int side = allSides ? _rng.RandiRange(0, 3) : _rng.RandiRange(0, 1) * 2;
        float u = _rng.RandfRange(-0.85f, 0.85f);
        var q = side switch
        {
            0 => new Vector2(u * RX, RZ),
            1 => new Vector2(-RX, u * RZ),
            2 => new Vector2(u * RX, -RZ),
            _ => new Vector2(RX, u * RZ),
        };
        return new Vector3(q.X, lvl, q.Y);
    }

    bool Inside(Vector3 p) => Mathf.Abs(p.X) < RX - 0.2f && Mathf.Abs(p.Z) < RZ - 0.2f;

    // Path from one point to another without walking through walls: out through the door, around the ring, in through the door.
    public List<Vector3> Route(Vector3 from, Vector3 to, float lvl)
    {
        var path = new List<Vector3>();
        var cur = from;
        if (Inside(from))
        {
            path.Add(DoorIn);
            path.Add(DoorOut);
            cur = DoorOut;
        }

        bool toInside = Inside(to);
        var ringEnd = toInside ? DoorOut : to;

        Vector2 a = Project(new Vector2(cur.X, cur.Z)), b = Project(new Vector2(ringEnd.X, ringEnd.Z));
        float y = toInside ? 0 : lvl;
        path.Add(new Vector3(a.X, y, a.Y));
        foreach (var c in CornersBetween(a, b)) path.Add(new Vector3(c.X, y, c.Y));
        path.Add(new Vector3(b.X, y, b.Y));
        if (toInside) path.Add(DoorIn);
        path.Add(to);
        return path;
    }

    // Nearest point on the ring rectangle.
    Vector2 Project(Vector2 q)
    {
        var c = new Vector2(Mathf.Clamp(q.X, -RX, RX), Mathf.Clamp(q.Y, -RZ, RZ));
        if (Mathf.Abs(c.X) < RX && Mathf.Abs(c.Y) < RZ)
        {
            if (RX - Mathf.Abs(c.X) < RZ - Mathf.Abs(c.Y)) c.X = Mathf.Sign(c.X == 0 ? 1 : c.X) * RX;
            else c.Y = Mathf.Sign(c.Y == 0 ? 1 : c.Y) * RZ;
        }

        return c;
    }

    // Position along the ring perimeter, measured from corner 0 through corners 1, 2, 3.
    float Param(Vector2 q, out float total)
    {
        float acc = 0, found = -1;
        for (int i = 0; i < 4; i++)
        {
            Vector2 s = Corners[i], e = Corners[(i + 1) % 4];
            float len = s.DistanceTo(e);
            if (found < 0 && Mathf.Abs(q.DistanceTo(s) + q.DistanceTo(e) - len) < 0.01f) found = acc + q.DistanceTo(s);
            acc += len;
        }

        total = acc;
        return Mathf.Max(found, 0);
    }

    // The ring corners passed when walking the shorter way from a to b.
    List<Vector2> CornersBetween(Vector2 a, Vector2 b)
    {
        float ta = Param(a, out float total), tb = Param(b, out _);
        float fwd = Mathf.PosMod(tb - ta, total);
        bool forward = fwd <= total - fwd;
        var result = new List<Vector2>();
        float acc = 0;
        var cornerT = new float[4];
        for (int i = 0; i < 4; i++)
        {
            cornerT[i] = acc;
            acc += Corners[i].DistanceTo(Corners[(i + 1) % 4]);
        }

        float dist = forward ? fwd : total - fwd;
        // Walk corner by corner in the chosen direction.
        var order = new List<(float d, Vector2 c)>();
        for (int i = 0; i < 4; i++)
        {
            float d = forward ? Mathf.PosMod(cornerT[i] - ta, total) : Mathf.PosMod(ta - cornerT[i], total);
            if (d > 0.001f && d < dist - 0.001f) order.Add((d, Corners[i]));
        }

        order.Sort((x, y) => x.d.CompareTo(y.d));
        foreach (var o in order) result.Add(o.c);
        return result;
    }

    // Self-check for the routing: run with "-- --selftest".
    public static void SelfCheck() => new Crew().Check();

    void Check()
    {
        var front = new Vector3(0, 0, RZ);
        var back = new Vector3(0, 0, -RZ);
        var r = Route(front, back, 0);
        Trace.Assert(r.Count == 5, "front to back passes two corners");
        foreach (var q in r) Trace.Assert(!Inside(q) || q == back, "route stays outside the walls");
        var inside = new Vector3(-2, 0.32f, 2);
        var r2 = Route(new Vector3(8.5f, 0, 0), inside, 0);
        Trace.Assert(r2[^2] == DoorIn && r2[^1] == inside, "enters through the front door");
        var r3 = Route(new Vector3(RX, 0, 1), new Vector3(RX, 0, -1), 0);
        Trace.Assert(r3.Count == 3, "same side: no corners");
    }
}