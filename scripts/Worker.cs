using System.Collections.Generic;
using Godot;

// A construction worker: walks a path, then does a short piece of work. Driven by Crew.Tick, so it follows game speed.
public partial class Worker : Node3D
{
    public enum Anim
    {
        Idle,
        Hammer,
        Shovel,
        Reach,
        Wave,
        Plaster
    }

    public record Step(List<Vector3> Path, float WorkSeconds, Anim Work, Vector3 Face, Material Carry);

    public readonly Queue<Step> Steps = new();
    public bool Busy => Steps.Count > 0;
    public float Speed = 1.4f;

    Node3D _legL, _legR, _armL, _armR, _torso;
    MeshInstance3D _carry;
    Step _step;
    int _wp;
    float _work, _t;

    // A builder (hi-vis vest in `vest` colour, hard hat) or, with casual set, a passer-by in everyday clothes with hair.
    public static Worker Make(Color hat, Color skin, Color? vest = null, bool casual = false, Color? legs = null)
    {
        var w = new Worker();
        var top = House.Mat(vest ?? new Color(1f, 0.42f, 0.05f), 0.6f);
        var pants = House.Mat(legs ?? new Color(0.16f, 0.2f, 0.32f), 0.9f);
        var boots = House.Mat(new Color(0.12f, 0.09f, 0.07f), 0.8f);
        var skinMat = House.Mat(skin, 0.7f);
        var stripe = House.Mat(new Color(0.85f, 0.87f, 0.85f), 0.2f, 0.5f);

        Node3D Limb(Node3D parent, Vector3 at, Vector3 size, Material m, Material end, float endH)
        {
            var pivot = new Node3D { Position = at };
            parent.AddChild(pivot);
            House.MakeBox(pivot, new Vector3(0, -size.Y / 2, 0), size, m);
            House.MakeBox(pivot, new Vector3(0, -size.Y + endH / 2, -0.02f),
                new Vector3(size.X + 0.02f, endH, size.Z + 0.06f), end);
            return pivot;
        }

        w._legL = Limb(w, new Vector3(-0.1f, 0.92f, 0), new Vector3(0.15f, 0.92f, 0.17f), pants, boots, 0.12f);
        w._legR = Limb(w, new Vector3(0.1f, 0.92f, 0), new Vector3(0.15f, 0.92f, 0.17f), pants, boots, 0.12f);

        w._torso = new Node3D { Position = new Vector3(0, 0.92f, 0) };
        w.AddChild(w._torso);
        House.MakeBox(w._torso, new Vector3(0, 0.32f, 0), new Vector3(0.42f, 0.62f, 0.24f), top);
        if (!casual)
        {
            House.MakeBox(w._torso, new Vector3(0, 0.2f, 0), new Vector3(0.43f, 0.05f, 0.25f), stripe);
            House.MakeBox(w._torso, new Vector3(0, 0.42f, 0), new Vector3(0.43f, 0.05f, 0.25f), stripe);
        }
        House.MakeBox(w._torso, new Vector3(0, 0.66f, 0), new Vector3(0.1f, 0.08f, 0.1f), skinMat); // neck
        w._torso.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.12f, Height = 0.26f }, Position = new Vector3(0, 0.8f, 0),
            MaterialOverride = skinMat
        });
        var hatMat = House.Mat(hat, 0.35f);
        w._torso.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = casual ? 0.125f : 0.14f, Height = casual ? 0.13f : 0.14f, IsHemisphere = true },
            Position = new Vector3(0, casual ? 0.83f : 0.86f, 0), MaterialOverride = casual ? House.Mat(hat, 0.9f) : hatMat // hair or hard hat
        });
        if (!casual)
            w._torso.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.17f, BottomRadius = 0.17f, Height = 0.02f },
                Position = new Vector3(0, 0.86f, -0.02f), MaterialOverride = hatMat
            });
        w._armL = Limb(w._torso, new Vector3(-0.27f, 0.6f, 0), new Vector3(0.11f, 0.6f, 0.11f), top, skinMat, 0.1f);
        w._armR = Limb(w._torso, new Vector3(0.27f, 0.6f, 0), new Vector3(0.11f, 0.6f, 0.11f), top, skinMat, 0.1f);

        w._carry = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.36f, 0.22f, 0.26f) }, Position = new Vector3(0, 0.42f, -0.5f),
            Visible = false
        };
        w._torso.AddChild(w._carry);
        return w;
    }

    public void Tick(float dt)
    {
        _t += dt;
        if (_step == null && Steps.Count > 0)
        {
            _step = Steps.Dequeue();
            _wp = 0;
            _work = 0;
        }

        if (_step == null)
        {
            Pose(Anim.Idle, false);
            return;
        }

        _carry.Visible = _step.Carry != null;
        if (_step.Carry != null) _carry.MaterialOverride = _step.Carry;

        if (_wp < _step.Path.Count)
        {
            var to = _step.Path[_wp] - Position;
            float step = Speed * dt;
            if (to.Length() <= step)
            {
                Position = _step.Path[_wp];
                _wp++;
            }
            else
            {
                var dir = to.Normalized();
                Position += dir * step;
                if (new Vector2(dir.X, dir.Z).Length() > 0.1f) Face(dir, dt);
            }

            Pose(Anim.Idle, true);
            return;
        }

        Face(_step.Face - Position, dt);
        Pose(_step.Work, false);
        _work += dt;
        if (_work >= _step.WorkSeconds) _step = null;
    }

    void Face(Vector3 d, float dt)
    {
        if (new Vector2(d.X, d.Z).Length() < 0.01f) return;
        Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, Mathf.Atan2(-d.X, -d.Z), 8 * dt),
            0); // model looks along -Z
    }

    void Pose(Anim a, bool walking)
    {
        float s = Mathf.Sin(_t * 7);
        bool carrying = _carry.Visible;
        _legL.Rotation = new Vector3(walking ? s * 0.55f : 0, 0, 0);
        _legR.Rotation = new Vector3(walking ? -s * 0.55f : 0, 0, 0);
        _torso.Rotation = Vector3.Zero;
        _torso.Position = new Vector3(0, 0.92f + (walking ? Mathf.Abs(s) * 0.03f : 0), 0);
        float armL = walking ? -s * 0.45f : 0, armR = walking ? s * 0.45f : 0, sideR = 0;
        if (carrying) armL = armR = 1.3f;
        switch (a)
        {
            case Anim.Hammer:
                armR = 1.7f + Mathf.Sin(_t * 11) * 0.6f;
                armL = 1.1f;
                break;
            case Anim.Shovel:
                armL = armR = 0.9f + Mathf.Sin(_t * 3.5f) * 0.5f;
                _torso.Rotation = new Vector3(-0.35f - Mathf.Sin(_t * 3.5f) * 0.2f, 0, 0);
                break;
            case Anim.Reach:
                armL = armR = 2.7f + Mathf.Sin(_t * 5) * 0.2f;
                break;
            case Anim.Plaster:
                armR = 1.6f + Mathf.Sin(_t * 4) * 0.35f;
                sideR = Mathf.Cos(_t * 4) * 0.4f;
                break;
            case Anim.Wave:
                armR = 2.9f;
                sideR = Mathf.Sin(_t * 5) * 0.35f;
                break;
        }

        _armL.Rotation = new Vector3(armL, 0, 0);
        _armR.Rotation = new Vector3(armR, 0, sideR);
    }
}