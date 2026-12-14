using Godot;

// Draws a Company's logo: a filled shape with its initials or a trade icon. Square controls look best.
public partial class CompanyLogo : Control
{
    public Company Company;

    // Brick, forest, navy, ochre, graphite, steel blue. Orange stays reserved for "now" and focus.
    public static readonly Color[] Palette =
        { new("A8432F"), new("2F6B45"), new("243F73"), new("B98A1E"), new("2A2E31"), new("4E6E87") };

    public static readonly string[] ShapeNames = { "Roof", "Circle", "Square", "Diamond" };
    public static readonly string[] MarkNames = { "Initials", "House", "Bricks", "Crane", "Hammer", "Hard hat", "Key" };

    public override void _Draw()
    {
        float s = Mathf.Min(Size.X, Size.Y);
        var o = (Size - new Vector2(s, s)) / 2;
        Vector2 P(float x, float y) => o + new Vector2(x, y) * s;
        var color = Palette[Mathf.Clamp(Company.Color, 0, Palette.Length - 1)];
        float textY = 0.5f, textSize = 0.42f;

        switch (Company.Shape)
        {
            case 0: // a house gable
                DrawColoredPolygon(
                    new[] { P(0.5f, 0.02f), P(0.98f, 0.42f), P(0.98f, 0.98f), P(0.02f, 0.98f), P(0.02f, 0.42f) },
                    color);
                textY = 0.64f;
                textSize = 0.38f;
                break;
            case 1: DrawCircle(P(0.5f, 0.5f), s / 2, color); break;
            case 2: DrawRect(new Rect2(o, s, s), color); break;
            default:
                DrawColoredPolygon(new[] { P(0.5f, 0), P(1, 0.5f), P(0.5f, 1), P(0, 0.5f) }, color);
                textSize = 0.32f;
                break;
        }

        if (Company.Mark > 0)
        {
            // Icons are drawn in a -1..1 box around the mark's centre, scaled to fit the shape.
            DrawSetTransform(P(0.5f, textY), 0, Vector2.One * s * textSize * 0.62f);
            DrawIcon(Company.Mark, color);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            return;
        }

        int size = Mathf.Max(1, (int)(s * textSize));
        float baseline = P(0, textY).Y + (Ui.Display.GetAscent(size) - Ui.Display.GetDescent(size)) / 2;
        DrawString(Ui.Display, new Vector2(o.X, baseline), Company.Initials, HorizontalAlignment.Center, s, size,
            Ui.Chalk);
    }

    // Chalk icon in unit coordinates (y down); `hole` is the shape colour, for cut-outs.
    void DrawIcon(int mark, Color hole)
    {
        var ink = Ui.Chalk;

        void Box(float x0, float y0, float x1, float y1, Color? c = null) =>
            DrawRect(new Rect2(x0, y0, x1 - x0, y1 - y0), c ?? ink);

        void Poly(params Vector2[] p) => DrawColoredPolygon(p, ink);
        Vector2 V(float x, float y) => new(x, y);

        switch (mark)
        {
            case 1: // house with a door
                Poly(V(0, -1), V(1, -0.1f), V(0.75f, -0.1f), V(0.75f, 0.9f), V(-0.75f, 0.9f), V(-0.75f, -0.1f),
                    V(-1, -0.1f));
                Box(-0.18f, 0.3f, 0.18f, 0.9f, hole);
                break;
            case 2: // brick bond, three courses
                foreach (var (y, joints) in new[]
                         {
                             (-0.85f, new[] { -1f, -0.06f, 0.06f, 1f }),
                             (-0.23f, new[] { -1f, -0.56f, -0.44f, 0.44f, 0.56f, 1f }),
                             (0.39f, new[] { -1f, -0.06f, 0.06f, 1f })
                         })
                    for (int i = 0; i < joints.Length; i += 2)
                        Box(joints[i], y, joints[i + 1], y + 0.5f);
                break;
            case 3: // tower crane
                Box(-0.55f, -0.8f, -0.35f, 0.85f); // mast
                Box(-1, -0.8f, 1, -0.64f); // jib
                Poly(V(-0.6f, -0.8f), V(-0.45f, -1.05f), V(-0.3f, -0.8f));
                Box(-1, -0.64f, -0.7f, -0.38f); // counterweight
                Box(0.56f, -0.64f, 0.62f, 0.15f); // cable
                Box(0.44f, 0.15f, 0.74f, 0.38f); // hook block
                Box(-0.85f, 0.85f, -0.05f, 1); // base
                break;
            case 4: // hammer, head up-left, handle down-right
            {
                var turn = Transform2D.Identity.Rotated(-0.6f);

                void Tilted(float x0, float y0, float x1, float y1) =>
                    DrawColoredPolygon(new[] { turn * V(x0, y0), turn * V(x1, y0), turn * V(x1, y1), turn * V(x0, y1) },
                        ink);

                Tilted(-0.12f, -0.5f, 0.12f, 1.1f); // handle
                Tilted(-0.8f, -1f, 0.45f, -0.5f); // head
                Tilted(0.45f, -0.9f, 0.62f, -0.6f); // striking face
                break;
            }
            case 5: // hard hat
                var dome = new Vector2[13];
                for (int i = 0; i <= 12; i++)
                    dome[i] = V(Mathf.Cos(Mathf.Pi + i * Mathf.Pi / 12) * 0.8f,
                        0.3f + Mathf.Sin(Mathf.Pi + i * Mathf.Pi / 12) * 0.95f);
                Poly(dome);
                Box(-1, 0.3f, 1, 0.55f);
                Box(-0.08f, -0.55f, 0.08f, 0.3f, hole); // ridge
                break;
            case 6: // key
                DrawCircle(V(-0.5f, 0), 0.48f, ink);
                DrawCircle(V(-0.5f, 0), 0.2f, hole);
                Box(-0.1f, -0.12f, 1, 0.12f);
                Box(0.55f, 0.12f, 0.7f, 0.42f);
                Box(0.82f, 0.12f, 0.97f, 0.32f);
                break;
        }
    }
}