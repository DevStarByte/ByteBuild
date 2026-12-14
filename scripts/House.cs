using System.Collections.Generic;
using Godot;

// A procedural family house that can be shown at any construction stage (same order as Construction.HousePhases).
public partial class House : Node3D
{
    public static bool ShowRoofs = true;
    public Color PlasterColor = new(0.93f, 0.9f, 0.84f);
    public Color RoofColor = new(0.6f, 0.24f, 0.16f);
    public int Seed = 1;

    public const float W = 12, D = 10, PitW = W + 0.6f, PitD = D + 0.6f, Dig = 0.8f;
    const float T = 0.3f, TI = 0.15f, Base = 0.3f, H = 2.75f, Course = 0.25f, Block = 0.5f, Overhang = 0.5f;
    static readonly float Pitch = Mathf.DegToRad(35);
    static readonly float WallTop = Base + H;
    static readonly float Rise = D / 2 * Mathf.Tan(Pitch);
    static readonly float RidgeY = WallTop + Rise;

    static readonly Color Brick = new(0.74f, 0.46f, 0.34f),
        Wood = new(0.55f, 0.37f, 0.22f),
        InnerWall = new(0.95f, 0.94f, 0.92f);

    record Opening(float U0, float U1, float Y0, float Y1);

    record Wall(Vector3 A, Vector3 Dir, float Len, float Thick, bool Exterior, Opening[] Open);

    readonly List<Wall> _walls = new();
    readonly List<Node3D> _openings = new(), _rooms = new();
    RandomNumberGenerator _rng;
    Node3D _pit, _formwork, _rebar, _slab, _scaffold, _roof, _gables, _gablePlaster, _ridge, _floors;
    MultiMeshInstance3D _blocks, _plaster, _rafters, _tiles;

    public override void _Ready()
    {
        _rng = new RandomNumberGenerator { Seed = (ulong)Seed };
        DefineWalls();
        BuildGroundWork();
        BuildWalls();
        BuildRoof();
        BuildFinishing();
        ShowStage(Construction.HousePhases.Length, 1);
    }

    // phase == HousePhases.Length means finished.
    public void ShowStage(int phase, float p)
    {
        float Stage(int i) => phase > i ? 1 : phase == i ? p : 0;
        float dig = Stage(0), found = Stage(1), walls = Stage(2), roof = Stage(3), fin = Stage(4);

        _pit.Visible = dig < 1;
        _pit.Scale = new Vector3(1, Mathf.Max(1 - dig, 0.001f), 1);
        _formwork.Visible = phase == 1;
        _rebar.Visible = phase == 1 && p < 0.7f;
        float slab = Mathf.Clamp((found - 0.3f) / 0.7f, 0, 1);
        _slab.Visible = slab > 0;
        _slab.Scale = new Vector3(1, Mathf.Max(slab, 0.001f), 1);

        Reveal(_blocks, walls);
        _scaffold.Visible = phase == 2 || phase == 3;

        _roof.Visible = ShowRoofs;
        _gables.Visible = roof > 0;
        Reveal(_rafters, roof / 0.3f);
        Reveal(_tiles, (roof - 0.3f) / 0.7f);
        _ridge.Visible = roof >= 1;

        Reveal(_plaster, fin / 0.4f);
        _gablePlaster.Visible = fin >= 0.4f;
        Reveal(_openings, (fin - 0.4f) / 0.2f);
        _floors.Visible = fin > 0.6f;
        Reveal(_rooms, (fin - 0.6f) / 0.4f);
    }

    void DefineWalls()
    {
        Opening Win(float a, float b) => new(a, b, 0.75f, 2.25f);
        Opening Door(float a, float b) => new(a, b, 0, 2.25f);
        var x = Vector3.Right;
        var z = Vector3.Back;
        float inner = D / 2 - T - TI / 2;
        // Exterior walls: front (street side, +z), back, left, right.
        _walls.Add(new(new Vector3(-W / 2, Base, D / 2 - T / 2), x, W, T, true,
            new[] { Win(1.8f, 3.2f), Door(6.3f, 7.3f), Win(9f, 10.4f) }));
        _walls.Add(new(new Vector3(-W / 2, Base, -D / 2 + T / 2), x, W, T, true,
            new[] { Win(2f, 3.4f), new Opening(6.4f, 7.2f, 1.5f, 2.25f), Win(9.2f, 10.6f) }));
        _walls.Add(new(new Vector3(-W / 2 + T / 2, Base, -D / 2 + T), z, D - 2 * T, T, true,
            new[] { Win(2f, 3.2f), Win(6.5f, 7.7f) }));
        _walls.Add(new(new Vector3(W / 2 - T / 2, Base, -D / 2 + T), z, D - 2 * T, T, true,
            new[] { Win(2f, 3.2f), Win(6.5f, 7.7f) }));
        // Interior: middle wall with doors to the three back rooms, then room dividers.
        _walls.Add(new(new Vector3(-W / 2 + T, Base, 0), x, W - 2 * T, TI, false,
            new[] { Door(2.2f, 3.1f), Door(5.7f, 6.6f), Door(9.2f, 10.1f) }));
        _walls.Add(new(new Vector3(1.5f, Base, TI / 2), z, inner, TI, false, new[] { Door(1f, 1.9f) }));
        _walls.Add(new(new Vector3(-1f, Base, -D / 2 + T), z, inner, TI, false, new Opening[0]));
        _walls.Add(new(new Vector3(2.5f, Base, -D / 2 + T), z, inner, TI, false, new Opening[0]));
    }

    void BuildGroundWork()
    {
        var soil = Mat(new Color(0.36f, 0.27f, 0.18f), 1);
        _pit = Pivot(this, new Vector3(0, -Dig, 0));
        MakeBox(_pit, new Vector3(0, Dig / 2, 0), new Vector3(PitW, Dig, PitD), soil);

        float sw = W + 0.2f, sd = D + 0.2f, sh = Dig + Base;
        _slab = Pivot(this, new Vector3(0, -Dig, 0));
        MakeBox(_slab, new Vector3(0, sh / 2, 0), new Vector3(sw, sh, sd), Mat(new Color(0.62f, 0.62f, 0.6f), 0.9f));

        _formwork = Pivot(this, new Vector3(0, -Dig, 0));
        var board = Mat(new Color(0.75f, 0.6f, 0.35f), 0.85f);
        float fh = sh + 0.1f;
        MakeBox(_formwork, new Vector3(0, fh / 2, sd / 2 + 0.03f), new Vector3(sw + 0.12f, fh, 0.05f), board);
        MakeBox(_formwork, new Vector3(0, fh / 2, -sd / 2 - 0.03f), new Vector3(sw + 0.12f, fh, 0.05f), board);
        MakeBox(_formwork, new Vector3(sw / 2 + 0.03f, fh / 2, 0), new Vector3(0.05f, fh, sd), board);
        MakeBox(_formwork, new Vector3(-sw / 2 - 0.03f, fh / 2, 0), new Vector3(0.05f, fh, sd), board);

        _rebar = Pivot(this, new Vector3(0, -Dig + 0.5f, 0));
        var steel = Mat(new Color(0.3f, 0.22f, 0.18f), 0.6f);
        for (float rx = -sw / 2 + 0.2f; rx < sw / 2; rx += 0.5f)
            MakeBox(_rebar, new Vector3(rx, 0, 0), new Vector3(0.02f, 0.02f, sd - 0.3f), steel);
        for (float rz = -sd / 2 + 0.2f; rz < sd / 2; rz += 0.5f)
            MakeBox(_rebar, new Vector3(0, 0.02f, rz), new Vector3(sw - 0.3f, 0.02f, 0.02f), steel);

        _scaffold = Pivot(this, Vector3.Zero);
        var metal = Mat(new Color(0.6f, 0.62f, 0.64f), 0.4f, 0.8f);
        float sx = W / 2 + 0.8f, sz = D / 2 + 0.8f, top = 6f;
        var poles = new List<Vector3>();
        for (int i = 0; i <= 8; i++)
        {
            float px = -sx + i * (2 * sx / 8);
            poles.Add(new(px, 0, sz));
            poles.Add(new(px, 0, -sz));
        }

        for (int j = 1; j < 6; j++)
        {
            float pz = -sz + j * (2 * sz / 6);
            poles.Add(new(sx, 0, pz));
            poles.Add(new(-sx, 0, pz));
        }

        foreach (var p in poles)
            MakeBox(_scaffold, p + new Vector3(0, top / 2, 0), new Vector3(0.05f, top, 0.05f), metal);
        foreach (var level in new[] { 1.3f, 2.8f, 4.3f })
        {
            foreach (var s in new[] { 1, -1 })
            {
                MakeBox(_scaffold, new Vector3(0, level, s * (sz - 0.3f)), new Vector3(2 * sx + 0.6f, 0.05f, 0.6f),
                    board);
                MakeBox(_scaffold, new Vector3(s * (sx - 0.3f), level, 0), new Vector3(0.6f, 0.05f, 2 * sz), board);
                MakeBox(_scaffold, new Vector3(0, level + 1, s * sz), new Vector3(2 * sx, 0.04f, 0.04f), metal);
                MakeBox(_scaffold, new Vector3(s * sx, level + 1, 0), new Vector3(0.04f, 0.04f, 2 * sz), metal);
            }
        }
    }

    void BuildWalls()
    {
        var blocks = new List<(Transform3D, Color)>();
        int courses = Mathf.RoundToInt(H / Course);
        for (int c = 0; c < courses; c++) // course by course, like a real mason
            foreach (var w in _walls)
            {
                float y0 = c * Course, y1 = y0 + Course;
                var cuts = new List<(float, float)>();
                foreach (var o in w.Open)
                    if (o.Y0 < y1 - 0.001f && o.Y1 > y0 + 0.001f)
                        cuts.Add((o.U0, o.U1));
                for (float u = -(c % 2) * Block / 2; u < w.Len; u += Block)
                    foreach (var (a, b) in Subtract(Mathf.Max(u, 0), Mathf.Min(u + Block, w.Len), cuts))
                        blocks.Add((Piece(w, (a + b) / 2, y0 + Course / 2, b - a - 0.01f, Course - 0.01f, w.Thick),
                            Vary(Brick, 0.08f)));
            }

        _blocks = Multi(blocks, 0.95f);
    }

    void BuildRoof()
    {
        _roof = Pivot(this, Vector3.Zero);
        _gables = Pivot(_roof, Vector3.Zero);
        _gablePlaster = Pivot(_roof, Vector3.Zero);
        foreach (var s in new[] { 1, -1 })
        {
            var at = new Vector3(s * (W / 2 - T / 2), WallTop + Rise / 2, 0);
            Gable(_gables, at, new Vector3(D, Rise, T), Mat(Brick, 0.95f));
            Gable(_gablePlaster, at, new Vector3(D + 0.04f, Rise + 0.02f, T + 0.04f), Mat(PlasterColor, 0.85f));
        }

        float len = (D / 2 + Overhang) / Mathf.Cos(Pitch);
        var ridge = new Vector3(0, RidgeY, 0);
        var sides = new[] { 1, -1 };
        var wood = Mat(Wood, 0.8f);

        // Rafters stop at a ridge beam instead of crossing through each other.
        MakeBox(_gables, ridge + new Vector3(0, -0.12f, 0), new Vector3(W + 0.6f, 0.24f, 0.1f),
            wood); // goes up with the gables
        var rafters = new List<(Transform3D, Color)>();
        for (float x = -W / 2 - 0.2f; x <= W / 2 + 0.21f; x += 0.8f)
            foreach (var s in sides)
            {
                var (dir, n, along) = Slope(s);
                rafters.Add((
                    new Transform3D(new Basis(Vector3.Right * 0.08f, n * 0.16f, along * (len - 0.06f)),
                        ridge + dir * ((len + 0.06f) / 2) - n * 0.03f + new Vector3(x, 0, 0)), Vary(Wood, 0.05f)));
            }

        _rafters = Multi(rafters, 0.8f, _roof);

        // Individual tiles, laid row by row from the eaves up. Each tile is tipped a few degrees so its lower
        // edge rests on the row below: overlapping like real tiles, and no two faces share a plane (no flicker).
        const float tileW = 0.3f, tileL = 0.42f, rowStep = 0.33f;
        float tilt = Mathf.Tan(Mathf.DegToRad(4));
        var tiles = new List<(Transform3D, Color)>();
        int row = 0;
        for (float d = len - tileL / 2; d > 0.2f; d -= rowStep, row++)
            foreach (var s in sides)
            {
                var (dir, n, _) = Slope(s);
                var tn = (n - dir * tilt).Normalized(); // tile normal, tipped toward the eave
                var tl = Vector3.Right.Cross(tn); // tile length axis
                float edge = W / 2 + 0.6f;
                for (float x = -edge - (row % 2) * tileW / 2; x < edge - 0.001f; x += tileW)
                {
                    float x0 = Mathf.Max(x, -edge),
                        x1 = Mathf.Min(x + tileW, edge); // cut the end tiles so rows end flush
                    var c = ridge + dir * d + n * (0.12f + tileL / 2 * tilt) + new Vector3((x0 + x1) / 2, 0, 0);
                    tiles.Add((
                        new Transform3D(new Basis(Vector3.Right * (x1 - x0 - 0.012f), tn * 0.025f, tl * tileL), c),
                        Vary(RoofColor, 0.12f)));
                }
            }

        _tiles = Multi(tiles, 0.65f, _roof);

        // Finished when the roof phase completes: ridge cap, barge boards, fascia, soffits, gutters, downpipes.
        _ridge = Pivot(_roof, Vector3.Zero);
        _ridge.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(W + 1.25f, 0.36f, 0.36f) },
            Position = ridge + new Vector3(0, 0.12f, 0), RotationDegrees = new Vector3(45, 0, 0),
            MaterialOverride = Mat(RoofColor.Darkened(0.15f), 0.6f)
        });
        var trim = Mat(new Color(0.94f, 0.94f, 0.92f), 0.5f);
        var metal = Mat(new Color(0.45f, 0.45f, 0.47f), 0.35f, 0.7f);
        foreach (var s in sides)
        {
            var (dir, n, along) = Slope(s);
            var eave = ridge + dir * len;
            foreach (var gx in new[] { -W / 2 - 0.62f, W / 2 + 0.62f }) // barge boards along the gable edges
                TBox(_ridge,
                    new Transform3D(new Basis(Vector3.Right * 0.05f, n * 0.3f, along * (len + 0.05f)),
                        ridge + dir * (len / 2) + n * 0.05f + new Vector3(gx, 0, 0)), trim);
            foreach (var gx in
                     new[] { -W / 2 - 0.3f, W / 2 + 0.3f }) // soffit closing the underside of the gable overhang
                TBox(_ridge,
                    new Transform3D(new Basis(Vector3.Right * 0.62f, n * 0.03f, along * len),
                        ridge + dir * (len / 2) - n * 0.1f + new Vector3(gx, 0, 0)), trim);
            MakeBox(_ridge, eave + new Vector3(0, -0.05f, s * 0.03f), new Vector3(W + 1.29f, 0.28f, 0.04f),
                trim); // fascia
            MakeBox(_ridge, new Vector3(0, eave.Y - 0.15f, s * (D / 2 + Overhang / 2)),
                new Vector3(W + 1.2f, 0.03f, Overhang), trim); // soffit
            _ridge.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.07f, Height = W + 1.3f },
                Position = eave + new Vector3(0, -0.12f, s * 0.13f), RotationDegrees = new Vector3(0, 0, 90),
                MaterialOverride = metal
            }); // gutter
            foreach (var px in new[] { -W / 2 + 0.15f, W / 2 - 0.15f }) // downpipes down the wall corners
            {
                float top = eave.Y - 0.15f;
                _ridge.AddChild(new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = 0.045f, BottomRadius = 0.045f, Height = top },
                    Position = new Vector3(px, top / 2, s * (D / 2 + 0.08f)), MaterialOverride = metal
                });
                MakeBox(_ridge, new Vector3(px, top, s * (D / 2 + 0.33f)), new Vector3(0.08f, 0.08f, Overhang), metal);
            }
        }
    }

    void BuildFinishing()
    {
        // Plaster: exterior faces first, then interior faces.
        var outside = new List<(Transform3D, Color)>();
        var inside = new List<(Transform3D, Color)>();
        foreach (var w in _walls)
        {
            var n = w.Dir.Cross(Vector3.Up);
            int outer = n.Dot(new Vector3(w.A.X, 0, w.A.Z) + w.Dir * (w.Len / 2)) > 0 ? 1 : -1;
            float ext = w.Dir == Vector3.Back ? T + 0.02f : 0.02f; // side walls wrap the corners
            var cutsU = new List<float> { 0, w.Len };
            foreach (var o in w.Open)
            {
                cutsU.Add(o.U0);
                cutsU.Add(o.U1);
            }

            cutsU.Sort();
            for (int i = 0; i + 1 < cutsU.Count; i++)
            {
                float ua = cutsU[i], ub = cutsU[i + 1];
                if (ub - ua < 0.01f) continue;
                var holes = new List<(float, float)>();
                foreach (var o in w.Open)
                    if (o.U0 <= ua + 0.001f && o.U1 >= ub - 0.001f)
                        holes.Add((o.Y0, o.Y1));
                foreach (var (y0, y1) in Subtract(0, H, holes))
                foreach (var side in new[] { 1, -1 })
                {
                    bool isOuter = w.Exterior && side == outer;
                    float a = ua, b = ub;
                    if (isOuter)
                    {
                        if (a == 0) a -= ext;
                        if (b == w.Len) b += ext;
                    }

                    var t = Piece(w, (a + b) / 2, (y0 + y1) / 2, b - a, y1 - y0, 0.02f, side * (w.Thick / 2 + 0.01f));
                    (isOuter ? outside : inside).Add((t, isOuter ? PlasterColor : InnerWall));
                }
            }
        }

        outside.AddRange(inside);
        _plaster = Multi(outside, 0.85f);

        // Windows and the front door.
        var frame = Mat(new Color(0.95f, 0.95f, 0.95f), 0.4f);
        var glass = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.55f, 0.65f, 0.7f, 0.3f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.05f, Metallic = 0.3f
        };
        var doorMat = Mat(new Color(0.3f, 0.2f, 0.13f), 0.6f);
        var sill = Mat(new Color(0.5f, 0.5f, 0.52f), 0.5f);
        foreach (var w in _walls)
        {
            if (!w.Exterior) continue;
            foreach (var o in w.Open)
            {
                var g = Pivot(this, Vector3.Zero);
                _openings.Add(g);
                float ow = o.U1 - o.U0, oh = o.Y1 - o.Y0, uc = (o.U0 + o.U1) / 2, yc = (o.Y0 + o.Y1) / 2;
                TBox(g, Piece(w, o.U0 + 0.035f, yc, 0.07f, oh, 0.12f), frame);
                TBox(g, Piece(w, o.U1 - 0.035f, yc, 0.07f, oh, 0.12f), frame);
                TBox(g, Piece(w, uc, o.Y1 - 0.035f, ow, 0.07f, 0.12f), frame);
                if (o.Y0 == 0)
                {
                    TBox(g, Piece(w, uc, yc - 0.02f, ow - 0.14f, oh - 0.07f, 0.06f), doorMat);
                    continue;
                }

                TBox(g, Piece(w, uc, o.Y0 + 0.035f, ow, 0.07f, 0.12f), frame);
                if (ow > 1) TBox(g, Piece(w, uc, yc, 0.06f, oh, 0.1f), frame);
                TBox(g, Piece(w, uc, yc, ow - 0.1f, oh - 0.1f, 0.02f), glass);
                TBox(g, Piece(w, uc, o.Y0 - 0.025f, ow + 0.1f, 0.05f, w.Thick + 0.14f), sill);
            }
        }

        BuildInterior();
    }

    void BuildInterior()
    {
        _floors = Pivot(this, Vector3.Zero);
        var wood = Mat(new Color(0.6f, 0.42f, 0.26f), 0.6f);
        var tile = Mat(new Color(0.82f, 0.82f, 0.8f), 0.3f);

        void Floor(float x0, float x1, float z0, float z1, Material m) =>
            MakeBox(_floors, new Vector3((x0 + x1) / 2, Base + 0.01f, (z0 + z1) / 2),
                new Vector3(x1 - x0, 0.02f, z1 - z0), m);

        Floor(-5.7f, 1.425f, 0.075f, 4.7f, wood); // living room
        Floor(1.575f, 5.7f, 0.075f, 4.7f, tile); // kitchen
        Floor(-5.7f, -1.075f, -4.7f, -0.075f, wood); // bedroom
        Floor(-0.925f, 2.425f, -4.7f, -0.075f, tile); // bathroom
        Floor(2.575f, 5.7f, -4.7f, -0.075f, wood); // kids room

        Node3D room = null;

        void F(float x, float y0, float z, float sx, float sy, float sz, Color c, float rough = 0.8f) =>
            MakeBox(room, new Vector3(x, Base + 0.02f + y0 + sy / 2, z), new Vector3(sx, sy, sz), Mat(c, rough));

        Node3D NewRoom()
        {
            var r = Pivot(this, Vector3.Zero);
            _rooms.Add(r);
            return r;
        }

        var fabric = new Color(0.25f, 0.32f, 0.4f);
        var oak = new Color(0.6f, 0.45f, 0.3f);
        var white = new Color(0.93f, 0.93f, 0.92f);
        var dark = new Color(0.08f, 0.08f, 0.09f);

        room = NewRoom(); // living room
        F(-3.4f, 0, 2.6f, 2.6f, 0.01f, 1.9f, new Color(0.6f, 0.5f, 0.42f), 1);
        F(-5.1f, 0, 2.6f, 0.9f, 0.45f, 2.2f, fabric);
        F(-5.5f, 0, 2.6f, 0.2f, 0.85f, 2.2f, fabric);
        F(-5.1f, 0, 1.45f, 0.9f, 0.6f, 0.15f, fabric);
        F(-5.1f, 0, 3.75f, 0.9f, 0.6f, 0.15f, fabric);
        F(-3.6f, 0, 2.6f, 0.6f, 0.4f, 1.1f, oak, 0.5f);
        F(-1.2f, 0, 2.6f, 0.45f, 0.5f, 1.6f, dark, 0.4f);
        F(-1.2f, 0.55f, 2.6f, 0.06f, 0.75f, 1.3f, dark, 0.1f);
        F(-1.4f, 0, 4.3f, 0.5f, 1.8f, 0.35f, oak, 0.6f); // bookshelf

        room = NewRoom(); // kitchen
        F(3.25f, 0, 0.45f, 3.2f, 0.88f, 0.6f, white, 0.4f);
        F(3.25f, 0.88f, 0.45f, 3.22f, 0.04f, 0.62f, new Color(0.2f, 0.2f, 0.22f), 0.2f);
        F(3.25f, 1.45f, 0.3f, 3.2f, 0.7f, 0.35f, white, 0.4f);
        F(5.25f, 0, 0.45f, 0.7f, 1.9f, 0.65f, new Color(0.8f, 0.8f, 0.82f), 0.2f);
        F(3.6f, 0.72f, 2.8f, 1.6f, 0.05f, 0.9f, oak, 0.4f);
        foreach (var (lx, lz) in new[] { (-0.7f, -0.38f), (0.7f, -0.38f), (-0.7f, 0.38f), (0.7f, 0.38f) })
            F(3.6f + lx, 0, 2.8f + lz, 0.05f, 0.72f, 0.05f, oak);
        foreach (var (cx, cz) in new[] { (-0.4f, -0.75f), (0.4f, -0.75f), (-0.4f, 0.75f), (0.4f, 0.75f) })
        {
            F(3.6f + cx, 0.42f, 2.8f + cz, 0.42f, 0.04f, 0.42f, oak);
            F(3.6f + cx, 0, 2.8f + cz, 0.38f, 0.42f, 0.38f, oak.Darkened(0.2f));
            F(3.6f + cx, 0.46f, 2.8f + cz + System.Math.Sign(cz) * 0.19f, 0.42f, 0.45f, 0.04f, oak);
        }

        room = NewRoom(); // bedroom
        F(-3.4f, 0, -3.65f, 1.8f, 0.3f, 2.1f, oak);
        F(-3.4f, 0.3f, -3.65f, 1.7f, 0.2f, 2.0f, white);
        F(-3.4f, 0.5f, -3.3f, 1.72f, 0.05f, 1.4f, new Color(0.55f, 0.62f, 0.55f), 1);
        F(-3.4f, 0.5f, -4.4f, 1.4f, 0.12f, 0.4f, white, 1);
        F(-3.4f, 0, -4.66f, 1.9f, 0.7f, 0.06f, oak);
        F(-4.65f, 0, -4.45f, 0.45f, 0.5f, 0.4f, oak);
        F(-2.15f, 0, -4.45f, 0.45f, 0.5f, 0.4f, oak);
        F(-1.375f, 0, -3.6f, 0.6f, 2.1f, 1.8f, white, 0.5f); // wardrobe

        room = NewRoom(); // bathroom
        F(-0.45f, 0, -3.8f, 0.8f, 0.55f, 1.7f, white, 0.15f);
        F(1.9f, 0, -4.35f, 0.4f, 0.4f, 0.55f, white, 0.15f);
        F(1.9f, 0.4f, -4.6f, 0.4f, 0.35f, 0.18f, white, 0.15f);
        F(1.7f, 0, -0.3f, 0.8f, 0.85f, 0.45f, oak, 0.5f);
        F(1.7f, 0.85f, -0.3f, 0.6f, 0.08f, 0.4f, white, 0.15f);
        F(1.7f, 1.1f, -0.1f, 0.6f, 0.8f, 0.02f, new Color(0.8f, 0.85f, 0.9f), 0.02f);

        room = NewRoom(); // kids room
        F(5.15f, 0, -3.6f, 0.95f, 0.45f, 2f, new Color(0.35f, 0.5f, 0.75f));
        F(5.15f, 0.45f, -3.6f, 0.9f, 0.15f, 1.95f, white);
        F(3.6f, 0.72f, -4.35f, 1.2f, 0.04f, 0.6f, oak, 0.5f);
        F(3.1f, 0, -4.35f, 0.05f, 0.72f, 0.55f, oak);
        F(4.1f, 0, -4.35f, 0.05f, 0.72f, 0.55f, oak);
        F(3.6f, 0, -3.8f, 0.45f, 0.45f, 0.45f, new Color(0.8f, 0.3f, 0.25f));
    }

    // ---------- helpers ----------

    static (Vector3 dir, Vector3 n, Vector3 along) Slope(int side)
    {
        var dir = new Vector3(0, -Mathf.Sin(Pitch), side * Mathf.Cos(Pitch)); // ridge → eave
        var n = new Vector3(0, Mathf.Cos(Pitch), side * Mathf.Sin(Pitch));
        return (dir, n, Vector3.Right.Cross(n).Normalized()); // right-handed basis, so faces are not flipped
    }

    // Transform for a box lying in a wall: u along the wall, y above the floor slab.
    static Transform3D Piece(Wall w, float u, float y, float len, float h, float thick, float normalOffset = 0)
    {
        var n = w.Dir.Cross(Vector3.Up);
        return new Transform3D(new Basis(w.Dir * len, Vector3.Up * h, n * thick),
            w.A + w.Dir * u + Vector3.Up * y + n * normalOffset);
    }

    // [a,b] minus every cut interval; drops slivers.
    static List<(float, float)> Subtract(float a, float b, List<(float, float)> cuts)
    {
        var res = new List<(float, float)> { (a, b) };
        foreach (var (ca, cb) in cuts)
        {
            var next = new List<(float, float)>();
            foreach (var (ra, rb) in res)
            {
                if (cb <= ra || ca >= rb)
                {
                    next.Add((ra, rb));
                    continue;
                }

                if (ca > ra) next.Add((ra, ca));
                if (cb < rb) next.Add((cb, rb));
            }

            res = next;
        }

        res.RemoveAll(r => r.Item2 - r.Item1 < 0.02f);
        return res;
    }

    Color Vary(Color c, float amount) => c * (1 + _rng.RandfRange(-amount, amount));

    MultiMeshInstance3D Multi(List<(Transform3D t, Color c)> items, float roughness, Node3D parent = null)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
            Mesh = new BoxMesh { Size = Vector3.One }
        };
        mm.InstanceCount = items.Count;
        for (int i = 0; i < items.Count; i++)
        {
            mm.SetInstanceTransform(i, items[i].t);
            mm.SetInstanceColor(i, items[i].c);
        }

        var mi = new MultiMeshInstance3D
        {
            Multimesh = mm,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness }
        };
        (parent ?? this).AddChild(mi);
        return mi;
    }

    static void Reveal(MultiMeshInstance3D m, float p) =>
        m.Multimesh.VisibleInstanceCount = (int)(Mathf.Clamp(p, 0, 1) * m.Multimesh.InstanceCount);

    static void Reveal(List<Node3D> nodes, float p)
    {
        for (int i = 0; i < nodes.Count; i++) nodes[i].Visible = i < Mathf.Clamp(p, 0, 1) * nodes.Count;
    }

    static void Gable(Node3D parent, Vector3 at, Vector3 size, Material m) =>
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = size }, Position = at, RotationDegrees = new Vector3(0, 90, 0),
            MaterialOverride = m
        });

    static Node3D Pivot(Node3D parent, Vector3 at)
    {
        var n = new Node3D { Position = at };
        parent.AddChild(n);
        return n;
    }

    static void TBox(Node3D parent, Transform3D t, Material m) =>
        parent.AddChild(new MeshInstance3D
            { Mesh = new BoxMesh { Size = Vector3.One }, Transform = t, MaterialOverride = m });

    public static MeshInstance3D MakeBox(Node3D parent, Vector3 center, Vector3 size, Material m)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = center, MaterialOverride = m };
        parent.AddChild(mi);
        return mi;
    }

    static readonly Dictionary<(Color, float, float), StandardMaterial3D> Mats = new();

    public static StandardMaterial3D Mat(Color c, float roughness, float metallic = 0)
    {
        if (!Mats.TryGetValue((c, roughness, metallic), out var m))
            Mats[(c, roughness, metallic)] = m = new StandardMaterial3D
                { AlbedoColor = c, Roughness = roughness, Metallic = metallic };
        return m;
    }
}