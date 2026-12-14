using System.Linq;
using Godot;

// A town map, bottom right: streets, river, park, harbour and every plot coloured by who builds there.
// Your teams are marked A, B, C; a ring shows where the camera looks. Click to move the camera there.
public partial class Minimap : PanelContainer
{
    public Career Career;
    public System.Func<Vector3> CameraAt;
    public System.Action<Vector3> GoTo;

    // World area shown: from the harbour to beyond Mill Lane, from the river to the park.
    static readonly Rect2 World = new(-175, -195, 390, 390);
    const float Side = 260;
    double _redraw;
    Control _map;

    static readonly Color FreePlot = new("D5D8D2"), Closed = new("E6E8E4"), Road = new("9BA0A4"), Water = new("7FA6B8"), Mine = Ui.Orange;
    static readonly Color[] RivalColours = { new(0.2f, 0.4f, 0.75f), new(0.3f, 0.6f, 0.3f) };

    public override void _Ready()
    {
        Theme = Ui.Theme;
        AnchorLeft = AnchorRight = AnchorTop = AnchorBottom = 1;
        OffsetLeft = -Side - 44;
        OffsetTop = -Side - 64;
        OffsetRight = -20;
        OffsetBottom = -20;
        AddThemeStyleboxOverride("panel", Ui.Box(Ui.Chalk, 12, 10));
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 6);
        col.AddChild(Ui.Text("Map · click to look there", Ui.Body, 13, Ui.Steel));
        _map = new Control { CustomMinimumSize = new Vector2(Side, Side), MouseFilter = MouseFilterEnum.Stop, ClipContents = true };
        _map.Draw += DrawMap;
        _map.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b) GoTo(ToWorld(b.Position));
        };
        col.AddChild(_map);
        AddChild(col);
    }

    public override void _Process(double delta)
    {
        _redraw -= delta;
        if (_redraw > 0) return;
        _redraw = 0.25; // a few times a second is plenty for a map
        _map.QueueRedraw();
    }

    static Color Colour(Career company) => CompanyLogo.Palette[Mathf.Clamp(company.Company.Color, 0, CompanyLogo.Palette.Length - 1)];
    static string Short(string name) => name.Split(' ')[0] is var w && w.Length > 9 ? w[..9] : name.Split(' ')[0];

    static Vector2 ToMap(float x, float z) => new((x - World.Position.X) / World.Size.X * Side, (z - World.Position.Y) / World.Size.Y * Side);
    static Vector3 ToWorld(Vector2 p) => new(World.Position.X + p.X / Side * World.Size.X, 0, World.Position.Y + p.Y / Side * World.Size.Y);
    static float MapScale => Side / World.Size.X;

    void DrawMap()
    {
        var m = _map;
        m.DrawRect(new Rect2(Vector2.Zero, new Vector2(Side, Side)), new Color("C7D3BC"));
        // the harbour and the river
        var quay = ToMap(0, Main.QuayZ).Y;
        if (quay > 0) m.DrawRect(new Rect2(0, 0, Side, quay), Water);
        var river = Enumerable.Range(0, 80).Select(i => Main.QuayZ + i * 6f).Select(z => ToMap(Main.RiverX(z), z)).ToArray();
        m.DrawPolyline(river, Water, Main.RiverWidth * MapScale, true);
        // streets and avenues
        foreach (var d in Career.Districts)
            m.DrawLine(ToMap(World.Position.X, d.Z + 14), ToMap(World.End.X, d.Z + 14), Road, 8 * MapScale);
        foreach (var ax in Main.Avenues)
            m.DrawLine(ToMap(ax, Main.QuayZ), ToMap(ax, World.End.Y), Road, 8 * MapScale);

        // plots: free (paler if the district is closed to you), tendered, yours, rivals'; finished ones are solid
        for (int i = 0; i < Career.Plots.Length; i++)
        {
            var p = Career.Plots[i];
            var r = new Rect2(ToMap(p.X - 7, p.Z - 6), new Vector2(14, 12) * MapScale);
            Color c = p.Owner switch
            {
                PlotOwner.Player when p.Company != Career.Index && p.Company >= 0 && p.Company < Career.Town.Companies.Count => Colour(Career.Town.Companies[p.Company]),
                PlotOwner.Player => Mine,
                PlotOwner.Rival => RivalColours[System.Array.IndexOf(Career.Rivals, p.Rival) % RivalColours.Length],
                _ => Career.Open[p.District] ? FreePlot : Closed,
            };
            if (p.Owner is PlotOwner.Player or PlotOwner.Rival && !p.Complete) c = c.Lerp(Colors.White, 0.45f); // still being built
            m.DrawRect(r, c);
            if (Career.Offers.Any(o => o.Plot == i)) m.DrawRect(r.Grow(1), Mine, false, 2); // open tender
        }
        foreach (var site in Career.Sites.Where(s => s.Job != null))
        {
            var p = Career.Plots[site.Plot];
            var at = ToMap(p.X, p.Z);
            m.DrawCircle(at, 7, Ui.Graphite);
            m.DrawString(Ui.BodyMedium, at + new Vector2(-4, 4.5f), ((char)('A' + site.Team)).ToString(), HorizontalAlignment.Left, -1, 11, Ui.Chalk);
        }
        var cam = CameraAt();
        m.DrawArc(ToMap(cam.X, cam.Z), 10, 0, Mathf.Tau, 24, Ui.Graphite, 2);

        // a small legend under the map lines up with the colours
        float y = Side - 14;
        var items = Career.Town.Companies.Where(c => c != Career).Select(c => (Short(c.Company.Name), Colour(c)))
            .Prepend(("you", Mine)).Append(("Ironclad", RivalColours[0])).Append(("Hartley", RivalColours[1])).ToArray();
        float x = 6;
        foreach (var (name, colour) in items)
        {
            m.DrawRect(new Rect2(x, y, 9, 9), colour);
            m.DrawString(Ui.Body, new Vector2(x + 12, y + 9), name, HorizontalAlignment.Left, -1, 11, Ui.Graphite);
            x += 18 + name.Length * 6;
        }
    }
}
