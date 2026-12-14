using Godot;

// Hydraulic cylinder between two anchors: a fixed-length barrel at A and a chrome rod reaching to B, re-aimed every frame.
public partial class Piston : Node3D
{
    Node3D _a, _b;
    MeshInstance3D _rod;

    public static Piston Make(Node3D parent, Node3D a, Node3D b, float radius, float barrelLength, Material barrel,
        Material rod)
    {
        var p = new Piston { _a = a, _b = b, TopLevel = true };
        p.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = barrelLength },
            Position = new Vector3(barrelLength / 2, 0, 0), RotationDegrees = new Vector3(0, 0, 90),
            MaterialOverride = barrel
        });
        p._rod = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius * 0.55f, BottomRadius = radius * 0.55f, Height = 1 },
            RotationDegrees = new Vector3(0, 0, 90), MaterialOverride = rod
        };
        p.AddChild(p._rod);
        parent.AddChild(p);
        return p;
    }

    public override void _Process(double delta)
    {
        Vector3 pa = _a.GlobalPosition, pb = _b.GlobalPosition, d = pb - pa;
        float len = d.Length();
        if (len < 0.01f) return;
        var x = d / len;
        var up = Mathf.Abs(x.Dot(Vector3.Up)) > 0.9f ? Vector3.Right : Vector3.Up;
        var z = x.Cross(up).Normalized();
        GlobalTransform = new Transform3D(new Basis(x, z.Cross(x), z), pa);
        _rod.Position = new Vector3(len / 2, 0, 0);
        _rod.Scale = new Vector3(1, len, 1); // the mesh is rotated, so its height axis is local Y
    }
}