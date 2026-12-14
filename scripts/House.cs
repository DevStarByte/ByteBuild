using System.Collections.Generic;
using Godot;

// A procedural building (family house, shop, apartments, offices, museum) that can be shown at any construction stage.
public partial class House : Node3D
{
    public static bool ShowRoofs = true;
    public Color PlasterColor = new(0.93f, 0.9f, 0.84f);
    public Color RoofColor = new(0.6f, 0.24f, 0.16f);
    public int Seed = 1;
    public BuildingType Type = BuildingType.All[0];
    public bool Decor; // a finished background building: no construction parts, no furniture, only what shows from the street

    // The pit fits the largest building type, so every plot's hole in the ground is the same size.
    public const float PitW = 15.6f, PitD = 12.6f, Dig = 0.8f;
    const float T = 0.3f, TI = 0.15f, Base = 0.3f, Course = 0.25f, Block = 0.5f, Overhang = 0.5f;
    static readonly float Pitch = Mathf.DegToRad(35);
    float W, D, H, WallTop, Rise, RidgeY;

    static readonly Color Brick = new(0.74f, 0.46f, 0.34f),
        Wood = new(0.55f, 0.37f, 0.22f),
        InnerWall = new(0.95f, 0.94f, 0.92f);

    record Opening(float U0, float U1, float Y0, float Y1);

    record Wall(Vector3 A, Vector3 Dir, float Len, float Thick, bool Exterior, Opening[] Open);

    readonly List<Wall> _walls = new();
    readonly List<Node3D> _openings = new(), _rooms = new(), _decks = new();
    RandomNumberGenerator _rng;
    Node3D _pit, _formwork, _rebar, _slab, _scaffold, _roof, _gables, _gablePlaster, _ridge, _floors;
    Node3D _trim; // front extras (awning, balconies, porch): appear with the finished roof but stay when roofs are hidden
    MultiMeshInstance3D _blocks, _plaster, _rafters, _tiles;

    public override void _Ready()
    {
        _rng = new RandomNumberGenerator { Seed = (ulong)Seed };
        W = Type.W;
        D = Type.D;
        H = Type.H;
        WallTop = Base + H;
        Rise = D / 2 * Mathf.Tan(Pitch);
        RidgeY = WallTop + Rise;
        if (Type.Kind == Kind.House) DefineWalls();
        else DefineWalls(Type.Kind);
        _trim = Pivot(this, Vector3.Zero);
        BuildGroundWork();
        BuildWalls();
        if (Type.FlatRoof) BuildFlatRoof();
        else BuildRoof();
        BuildFinishing();
        ShowStage(Construction.HousePhases.Length, 1);
        if (Decor) // drop everything a passer-by never sees, so a street full of them stays cheap
        {
            foreach (var n in new[] { _scaffold, _rebar, _formwork, _pit, _floors }) foreach (var c in n.GetChildren()) c.QueueFree();
            foreach (var r in _rooms) r.QueueFree();
            _rooms.Clear();
            _blocks.Visible = false; // hidden behind the plaster
        }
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
        Reveal(_decks, walls * Type.Floors - 1); // upper floor slabs go in as each storey's walls are done
        _scaffold.Visible = phase == 2 || phase == 3;

        _roof.Visible = ShowRoofs;
        _gables.Visible = roof > 0;
        Reveal(_rafters, roof / 0.3f);
        Reveal(_tiles, (roof - 0.3f) / 0.7f);
        _ridge.Visible = roof >= 1;
        _trim.Visible = roof >= 1;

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
        float sx = W / 2 + 0.8f, sz = D / 2 + 0.8f, top = Type.FlatRoof ? WallTop + 1.2f : 6f;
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
        for (float level = 1.3f; level < top - 0.4f; level += 1.5f)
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
                    bool glassDoor = Type.Kind is Kind.Shop or Kind.Office;
                    TBox(g, Piece(w, uc, yc - 0.02f, ow - 0.14f, oh - 0.07f, glassDoor ? 0.03f : 0.06f), glassDoor ? glass : doorMat);
                    if (glassDoor) TBox(g, Piece(w, uc, yc, 0.06f, oh, 0.1f), frame);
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
        if (Type.Kind != Kind.House)
        {
            BuildInteriorFor(Type.Kind);
            return;
        }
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

    // ---------- other building types ----------

    // Outer walls with each type's windows and doors (u along the wall, y above the floor slab), plus any inner walls.
    void DefineWalls(Kind kind)
    {
        float fh = Type.FloorH, side = D - 2 * T;
        var front = new List<Opening>();
        var back = new List<Opening>();
        var left = new List<Opening>();
        var right = new List<Opening>();
        Opening O(float u0, float u1, float y0, float y1) => new(u0, u1, y0, y1);

        // A row of windows on every floor, leaving out any that would hit `skip` on the ground floor.
        void Grid(List<Opening> wall, float len, float width, float sill, float top, float pitch, (float a, float b)? skip = null)
        {
            int n = (int)((len - 0.8f) / pitch);
            float start = (len - (n - 1) * pitch - width) / 2;
            for (int f = 0; f < Type.Floors; f++)
                for (int i = 0; i < n; i++)
                {
                    float u0 = start + i * pitch, u1 = u0 + width;
                    if (f == 0 && skip is { } k && u1 > k.a - 0.3f && u0 < k.b + 0.3f) continue;
                    wall.Add(O(u0, u1, f * fh + sill, f * fh + top));
                }
        }

        switch (kind)
        {
            case Kind.Shop: // big display windows and a glass door on the street; a storeroom at the back
                front.AddRange(new[] { O(0.7f, 4.7f, 0.45f, 2.9f), O(5.3f, 6.7f, 0, 2.9f), O(7.3f, 11.3f, 0.45f, 2.9f) });
                back.AddRange(new[] { O(1f, 2f, 0, 2.25f), O(7f, 8.4f, 1.2f, 2.25f) });
                left.Add(O(3.5f, 5.9f, 1f, 2.6f));
                right.Add(O(3.5f, 5.9f, 1f, 2.6f));
                _walls.Add(new(new Vector3(-W / 2 + T, Base, -D / 2 + 3f), Vector3.Right, W - 2 * T, TI, false, new[] { O(1f, 2f, 0, 2.25f) }));
                break;
            case Kind.Apartments: // pairs of windows on each floor, a front door in the middle
            {
                var door = (W / 2 - 0.6f, W / 2 + 0.6f);
                front.Add(O(door.Item1, door.Item2, 0, 2.25f));
                Grid(front, W, 1.2f, 0.8f, 2.2f, 2.6f, door);
                Grid(back, W, 1.2f, 0.8f, 2.2f, 2.6f);
                Grid(left, side, 1.2f, 0.8f, 2.2f, 3.4f);
                Grid(right, side, 1.2f, 0.8f, 2.2f, 3.4f);
                break;
            }
            case Kind.Office: // ribbon windows all round, a wide glass entrance
            {
                var door = (W / 2 - 1.2f, W / 2 + 1.2f);
                front.Add(O(door.Item1, door.Item2, 0, 2.6f));
                Grid(front, W, 1.6f, 0.9f, 2.6f, 2f, door);
                Grid(back, W, 1.6f, 0.9f, 2.6f, 2f);
                Grid(left, side, 1.6f, 0.9f, 2.6f, 2f);
                Grid(right, side, 1.6f, 0.9f, 2.6f, 2f);
                break;
            }
            case Kind.Museum: // a tall hall: grand entrance, tall narrow windows
                front.Add(O(W / 2 - 1.5f, W / 2 + 1.5f, 0, 4.5f));
                foreach (var u in new[] { 1.5f, 4f, W - 5f, W - 2.5f }) front.Add(O(u, u + 1f, 1.2f, 4.8f));
                back.Add(O(W / 2 - 0.6f, W / 2 + 0.6f, 0, 2.4f));
                foreach (var u in new[] { 2.2f, 5.2f, 8.2f })
                {
                    left.Add(O(u, u + 1f, 1.2f, 4.8f));
                    right.Add(O(u, u + 1f, 1.2f, 4.8f));
                }
                break;
        }
        // Same corner layout as the house: front and back run the full width, the sides fit between them.
        _walls.Insert(0, new(new Vector3(-W / 2, Base, D / 2 - T / 2), Vector3.Right, W, T, true, front.ToArray()));
        _walls.Insert(1, new(new Vector3(-W / 2, Base, -D / 2 + T / 2), Vector3.Right, W, T, true, back.ToArray()));
        _walls.Insert(2, new(new Vector3(-W / 2 + T / 2, Base, -D / 2 + T), Vector3.Back, side, T, true, left.ToArray()));
        _walls.Insert(3, new(new Vector3(W / 2 - T / 2, Base, -D / 2 + T), Vector3.Back, side, T, true, right.ToArray()));

        var concrete = Mat(new Color(0.62f, 0.62f, 0.6f), 0.9f);
        for (int f = 1; f < Type.Floors; f++) // upper floors: a slab inside the walls at each storey
        {
            var deck = Pivot(this, Vector3.Zero);
            MakeBox(deck, new Vector3(0, Base + f * fh - 0.12f, 0), new Vector3(W - 2 * T, 0.24f, D - 2 * T), concrete);
            _decks.Add(deck);
        }
    }

    // A flat roof: concrete deck panels, then the waterproof covering, then the parapet and each type's extras.
    void BuildFlatRoof()
    {
        _roof = Pivot(this, Vector3.Zero);
        _gables = Pivot(_roof, Vector3.Zero);
        _gablePlaster = Pivot(_roof, Vector3.Zero);
        var deck = new List<(Transform3D, Color)>();
        var cover = new List<(Transform3D, Color)>();
        const float panel = 1.5f;
        for (float x = -W / 2; x < W / 2 - 0.01f; x += panel)
            for (float z = -D / 2; z < D / 2 - 0.01f; z += panel)
            {
                float x1 = Mathf.Min(x + panel, W / 2), z1 = Mathf.Min(z + panel, D / 2);
                var c = new Vector3((x + x1) / 2, 0, (z + z1) / 2);
                deck.Add((new Transform3D(Basis.Identity.Scaled(new Vector3(x1 - x - 0.02f, 0.22f, z1 - z - 0.02f)), c + Vector3.Up * (WallTop + 0.11f)), Vary(new Color(0.62f, 0.62f, 0.6f), 0.04f)));
                cover.Add((new Transform3D(Basis.Identity.Scaled(new Vector3(x1 - x, 0.04f, z1 - z)), c + Vector3.Up * (WallTop + 0.24f)), Vary(new Color(0.3f, 0.3f, 0.31f), 0.08f)));
            }
        _rafters = Multi(deck, 0.9f, _roof);
        _tiles = Multi(cover, 0.95f, _roof);

        _ridge = Pivot(_roof, Vector3.Zero);
        var parapet = Mat(PlasterColor, 0.85f);
        var cap = Mat(new Color(0.75f, 0.75f, 0.73f), 0.6f);
        float py = WallTop + 0.55f;
        foreach (var s in new[] { 1, -1 })
        {
            MakeBox(_ridge, new Vector3(0, py, s * (D / 2 - T / 2)), new Vector3(W + 0.04f, 0.6f, T + 0.04f), parapet);
            MakeBox(_ridge, new Vector3(s * (W / 2 - T / 2), py, 0), new Vector3(T + 0.04f, 0.6f, D), parapet);
            MakeBox(_ridge, new Vector3(0, py + 0.32f, s * (D / 2 - T / 2)), new Vector3(W + 0.1f, 0.06f, T + 0.1f), cap);
            MakeBox(_ridge, new Vector3(s * (W / 2 - T / 2), py + 0.32f, 0), new Vector3(T + 0.1f, 0.06f, D), cap);
        }

        var metal = Mat(new Color(0.65f, 0.67f, 0.7f), 0.35f, 0.7f);
        switch (Type.Kind)
        {
            case Kind.Shop: // a lit sign on the parapet and an awning over the windows
            {
                string[] names = { "CORNER SHOP", "BAKERY", "HARDWARE", "FLOWERS", "GROCER" };
                MakeBox(_trim, new Vector3(0, WallTop + 0.9f, D / 2 + 0.05f), new Vector3(6f, 0.9f, 0.12f), Mat(new Color(0.15f, 0.25f, 0.35f), 0.4f));
                _trim.AddChild(new Label3D
                {
                    Text = names[Seed % names.Length], Font = Ui.Display, FontSize = 64, PixelSize = 0.01f, Modulate = new Color(1f, 0.95f, 0.8f),
                    Position = new Vector3(0, WallTop + 0.9f, D / 2 + 0.12f), OutlineSize = 0,
                });
                var awning = new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(W - 1f, 0.05f, 1.3f) }, Position = new Vector3(0, Base + 3.1f, D / 2 + 0.6f),
                    RotationDegrees = new Vector3(-15, 0, 0), MaterialOverride = Mat(new Color(0.75f, 0.2f, 0.15f), 0.8f),
                };
                _trim.AddChild(awning);
                break;
            }
            case Kind.Apartments: // stair housing on the roof, balconies on the upper floors
            {
                MakeBox(_ridge, new Vector3(-W / 4, WallTop + 1.4f, -D / 4), new Vector3(2.6f, 2.4f, 2.6f), parapet);
                var rail = new StandardMaterial3D { AlbedoColor = new Color(0.7f, 0.8f, 0.85f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.1f };
                var post = Mat(new Color(0.6f, 0.62f, 0.64f), 0.4f, 0.7f);
                for (int f = 1; f < Type.Floors; f++)
                    foreach (var u in new[] { 1.9f, W - 1.9f })
                    {
                        float x = -W / 2 + u, y = Base + f * Type.FloorH;
                        MakeBox(_trim, new Vector3(x, y, D / 2 + 0.6f), new Vector3(2.2f, 0.15f, 1.2f), cap);
                        MakeBox(_trim, new Vector3(x, y + 0.55f, D / 2 + 1.18f), new Vector3(2.2f, 0.9f, 0.03f), rail); // glass balustrade
                        MakeBox(_trim, new Vector3(x, y + 1.02f, D / 2 + 1.18f), new Vector3(2.24f, 0.05f, 0.06f), post);
                    }
                break;
            }
            case Kind.Office: // air-conditioning units and a mast
                for (int i = 0; i < 3; i++)
                    MakeBox(_ridge, new Vector3(-W / 2 + 3 + i * 3, WallTop + 0.75f, -D / 4), new Vector3(1.8f, 1f, 1.2f), metal);
                _ridge.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.06f, Height = 4f }, Position = new Vector3(W / 2 - 1.5f, WallTop + 2.2f, -D / 2 + 1.5f), MaterialOverride = metal });
                MakeBox(_trim, new Vector3(0, Base + 2.75f, D / 2 + 0.7f), new Vector3(4f, 0.12f, 1.4f), metal); // entrance canopy
                break;
            case Kind.Museum: // a columned porch with steps and a pediment
            {
                var stone = Mat(new Color(0.88f, 0.85f, 0.78f), 0.7f);
                float pz = D / 2 + 1.6f;
                for (int i = 0; i < 3; i++) // steps up to the porch
                    MakeBox(_trim, new Vector3(0, 0.1f + i * 0.15f, D / 2 + 1.2f + 1.2f - i * 0.4f), new Vector3(W - 2f - i * 0.5f, 0.3f + i * 0.3f, 0.5f), stone);
                for (int i = 0; i < 6; i++)
                {
                    float x = -W / 2 + 2f + i * (W - 4f) / 5;
                    _trim.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.3f, BottomRadius = 0.36f, Height = H + 0.2f }, Position = new Vector3(x, Base + H / 2, pz), MaterialOverride = stone });
                }
                MakeBox(_ridge, new Vector3(0, WallTop + 0.3f, pz - 0.6f), new Vector3(W - 2.6f, 0.6f, 2.4f), stone); // beam over the columns
                _ridge.AddChild(new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(W - 2.6f, 1.8f, 2.4f) }, Position = new Vector3(0, WallTop + 1.5f, pz - 0.6f), MaterialOverride = stone });
                break;
            }
        }
    }

    void BuildInteriorFor(Kind kind)
    {
        _floors = Pivot(this, Vector3.Zero);
        float iw = W - 2 * T, id = D - 2 * T;
        var stone = Mat(new Color(0.8f, 0.78f, 0.74f), 0.3f);
        var wood = Mat(new Color(0.6f, 0.42f, 0.26f), 0.6f);
        MakeBox(_floors, new Vector3(0, Base + 0.01f, 0), new Vector3(iw, 0.02f, id), kind is Kind.Museum or Kind.Shop ? stone : wood);

        // Tall buildings are furnished on the top floor: that is the floor you look into with roofs hidden.
        float top = (Type.Floors - 1) * Type.FloorH;
        if (top > 0) MakeBox(_floors, new Vector3(0, Base + top + 0.01f, 0), new Vector3(iw, 0.02f, id), wood);
        Node3D room = null;
        void F(float x, float y0, float z, float sx, float sy, float sz, Color c, float rough = 0.8f) =>
            MakeBox(room, new Vector3(x, Base + top + 0.02f + y0 + sy / 2, z), new Vector3(sx, sy, sz), Mat(c, rough));
        Node3D NewRoom()
        {
            var r = Pivot(this, Vector3.Zero);
            _rooms.Add(r);
            return r;
        }
        var white = new Color(0.93f, 0.93f, 0.92f);
        var dark = new Color(0.1f, 0.1f, 0.11f);
        var oak = new Color(0.6f, 0.45f, 0.3f);
        Color[] goods = { new(0.85f, 0.3f, 0.2f), new(0.95f, 0.8f, 0.3f), new(0.3f, 0.55f, 0.8f), new(0.4f, 0.7f, 0.35f) };

        switch (kind)
        {
            case Kind.Shop:
                room = NewRoom(); // shelves with goods
                for (int r = 0; r < 3; r++)
                {
                    float x = -3.5f + r * 2.6f;
                    F(x, 0, 0.6f, 0.5f, 1.5f, 3.2f, white, 0.5f);
                    for (int k = 0; k < 6; k++)
                        F(x, 0.3f + (k % 3) * 0.45f, -0.6f + (k / 3) * 2.4f, 0.55f, 0.3f, 0.7f, goods[(r + k) % goods.Length]);
                }
                room = NewRoom(); // the counter by the door, fridges along the wall
                F(3.6f, 0, 3.2f, 2.2f, 1f, 0.7f, oak, 0.5f);
                F(3.6f, 1f, 3.2f, 0.4f, 0.35f, 0.3f, dark, 0.3f);
                F(-W / 2 + T + 0.4f, 0, 0.6f, 0.7f, 2f, 4.5f, new Color(0.85f, 0.88f, 0.9f), 0.15f);
                room = NewRoom(); // boxes in the storeroom
                for (int k = 0; k < 6; k++) F(-4f + k * 1.4f, 0, -D / 2 + 1.5f, 0.9f, 0.6f + (k % 3) * 0.4f, 0.9f, new Color(0.65f, 0.5f, 0.32f));
                break;
            case Kind.Apartments:
                room = NewRoom(); // two ground-floor flats: sofas, kitchens, beds
                foreach (var sx in new[] { -1, 1 })
                {
                    F(sx * 3.5f, 0, 2.5f, 2f, 0.45f, 0.9f, new Color(0.3f, 0.36f, 0.45f));
                    F(sx * 3.5f, 0, 0.6f, 2.4f, 0.9f, 0.6f, white, 0.4f);
                    F(sx * 4.2f, 0, -2.8f, 1.6f, 0.45f, 2f, oak);
                    F(sx * 4.2f, 0.45f, -2.8f, 1.5f, 0.15f, 1.9f, white);
                }
                room = NewRoom(); // the stairwell
                F(0, 0, -2f, 2f, Type.FloorH, 0.15f, white, 0.8f);
                break;
            case Kind.Office:
                room = NewRoom(); // a meeting table
                F(0, 0.72f, D / 2 - 2.2f, 3f, 0.05f, 1.2f, oak, 0.4f);
                room = NewRoom(); // desks with screens and chairs
                for (int r = 0; r < 2; r++)
                    for (int k = 0; k < 4; k++)
                    {
                        float x = -4.5f + k * 3f, z = -1.2f - r * 2.4f;
                        F(x, 0.72f, z, 1.5f, 0.05f, 0.75f, white, 0.4f);
                        F(x, 0, z, 0.06f, 0.72f, 0.7f, dark);
                        F(x, 0.77f, z - 0.2f, 0.6f, 0.4f, 0.04f, dark, 0.2f);
                        F(x, 0, z + 0.6f, 0.5f, 0.5f, 0.5f, new Color(0.2f, 0.3f, 0.45f));
                    }
                break;
            case Kind.Museum:
                room = NewRoom(); // statues on plinths
                for (int k = 0; k < 4; k++)
                {
                    float x = -4.5f + k * 3f;
                    F(x, 0, -1.5f, 1f, 1f, 1f, white, 0.4f);
                    room.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.25f, Height = 1.6f }, Position = new Vector3(x, Base + top + 1.85f, -1.5f), MaterialOverride = Mat(new Color(0.78f, 0.74f, 0.66f), 0.5f) });
                }
                room = NewRoom(); // paintings on the walls and benches
                foreach (var sx in new[] { -1, 1 })
                    for (int k = 0; k < 3; k++)
                        F(sx * (W / 2 - T - 0.05f), 1.6f, -3.5f + k * 3f, 0.05f, 1.4f, 1.8f, goods[(k + (sx > 0 ? 2 : 0)) % goods.Length], 0.6f);
                F(0, 0, 2f, 3f, 0.45f, 0.6f, oak, 0.5f);
                room = NewRoom(); // the centrepiece: a skeleton on a stand
                F(0, 0, -4f, 5f, 0.4f, 1.6f, dark, 0.5f);
                for (int k = 0; k < 9; k++) F(-2f + k * 0.5f, 1.4f + Mathf.Sin(k * 0.7f) * 0.3f, -4f, 0.12f, 0.9f - Mathf.Abs(k - 4) * 0.08f, 0.9f, new Color(0.9f, 0.87f, 0.8f), 0.6f);
                break;
        }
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