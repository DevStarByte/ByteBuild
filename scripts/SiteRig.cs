using Godot;

// One site team in the world: its machines, crew figures, site container and pallets. It drives to the team's
// current plot and shows the work there; Career decides what happens, this only shows it.
public partial class SiteRig : Node3D
{
    public int Team;
    public Color? Vest; // another company's crew wears its colour
    Vehicle _excavator, _truck, _mixer, _flatbed;
    Node3D _bricks, _tiles;
    Crew _crew;
    Construction _job;
    double _bucketT;
    bool _toTruck;
    float _truckLoad;
    int _delivered = -1; // phase whose materials the flatbed has already brought

    // Called every frame with game-scaled time. A new job moves the rig to its plot and starts it fresh.
    public void Tick(double dt, Site site, Career career, string waitingFor)
    {
        if (site.Job != _job)
        {
            _job = site.Job;
            if (_job != null)
            {
                var plot = career.Plots[site.Plot];
                Position = new Vector3(plot.X, 0, plot.Z);
                Rotation = new Vector3(0, plot.Across ? Mathf.Pi : 0, 0); // far-side plots face the road from the south
                _crew.Position = new Vector3(0, 0, -plot.Setback); // the crew works round the building, which sits back by its setback
                _truckLoad = 0;
                _crew.SetType(BuildingType.All[_job.Type]);
                // A job loaded mid-way through walls or roof already has its materials on site.
                _delivered = _job.PhaseIndex is 2 or 3 && (_job.PhaseDays > 0 || _job.PhasePaid) ? _job.PhaseIndex : -1;
            }
        }
        UpdateVehicles(dt, _job);
        _crew.Tick((float)dt, _job != null ? _job.PhaseIndex : -1, _job != null ? (float)_job.Progress : 0,
            waitingFor == null && !career.Stalled(site), System.Linq.Enumerable.Count(career.TeamOf(Team), e => e.Present(career.Day)));
    }

    public override void _Ready()
    {
        _excavator = Vehicle.Excavator();
        _excavator.Park = new Vector3(-2, 0, 7.6f);
        _excavator.ParkYaw = Mathf.Pi / 2; // arm toward the pit
        _excavator.Speed = 6;
        _truck = Vehicle.DumpTruck();
        _truck.Park = new Vector3(-3, 0, 12); // bed right behind the excavator
        _truck.OnArrive = () => _truckLoad = 0;
        _mixer = Vehicle.MixerTruck();
        _mixer.Park = new Vector3(3, 0, 8.8f);
        _flatbed = Vehicle.Flatbed();
        _flatbed.Park = new Vector3(12, 0, 12);
        _flatbed.OnArrive = () =>
        {
            bool tiles = _job?.PhaseIndex == 3;
            _flatbed.Cargo.Visible = !tiles;
            _flatbed.CargoTiles.Visible = tiles;
        };
        foreach (var v in new[] { _excavator, _truck, _mixer, _flatbed }) AddChild(v);
        AddChild(_crew = new Crew { Vest = Vest });
        _bricks = Vehicle.Pallets(this, new Vector3(9.5f, 0, 3), 5, 1.6f, false);
        _tiles = Vehicle.Pallets(this, new Vector3(9.5f, 0, 3), 5, 1.6f, true);
        _bricks.RotationDegrees = _tiles.RotationDegrees = new Vector3(0, 90, 0);
    }

    // Vehicles come and go with the phases; this is only the show, the money logic lives in Construction.
    void UpdateVehicles(double delta, Construction job)
    {
        int phase = job != null ? job.PhaseIndex : -1;
        float p = job != null ? (float)job.Progress : 0;
        _excavator.Wanted = phase == 0;
        _truck.Wanted = phase == 0 && _excavator.IsParked; // don't block the excavator's way in
        _mixer.Wanted = phase == 1;
        int deliver = phase is 2 or 3 ? phase : -1;
        _flatbed.Wanted = deliver >= 0 && _delivered != deliver;
        if (_flatbed.Wanted && _flatbed.IsParked && _flatbed.ParkedFor > 3)
        {
            _delivered = deliver;
            _flatbed.Cargo.Visible = _flatbed.CargoTiles.Visible = false;
        }

        ShowPallets(_bricks, phase == 2 && _delivered == 2, 1 - p);
        ShowPallets(_tiles, phase == 3 && _delivered == 3, 1 - Mathf.Clamp((p - 0.3f) / 0.7f, 0, 1));

        _truck.Load.Visible = _truckLoad > 0;
        _truck.Load.Scale = new Vector3(1, Mathf.Max(_truckLoad, 0.001f), 1);
        if (_excavator.IsParked) Dig(delta);
        else
        {
            _bucketT = 0;
            _toTruck = false;
            _excavator.Upper.Rotation = Vector3.Zero;
            _excavator.Boom.Rotation = new Vector3(0, 0, 0.3f);
            _excavator.Stick.RotationDegrees = new Vector3(0, 0, 20);
            _excavator.Bucket.RotationDegrees = new Vector3(0, 0, 60); // tucked in for driving
            _excavator.BucketDirt.Visible = _excavator.Dust.Emitting = _excavator.DirtFall.Emitting = false;
        }
    }

    // Excavator dig cycle, one row per pose: time (s), swing (0 = pit, 1 = truck), boom (rad), stick (deg), bucket (deg; + = curled).
    static readonly float[][] DigKeys =
    {
        new[] { 0.0f, 0, 0.25f, 20, 0 },
        new[] { 1.0f, 0, 0.05f, 55, -50 }, // reach out, bucket open
        new[] { 2.1f, 0, -0.8f, -10, 35 }, // drag the bucket through the soil
        new[] { 2.8f, 0, 0.35f, 5, 95 },   // curl it closed and lift
        new[] { 3.9f, 1, 0.45f, 25, 95 },  // swing over the truck
        new[] { 4.4f, 1, 0.45f, 35, -60 }, // open: dump
        new[] { 5.0f, 1, 0.45f, 35, -60 },
        new[] { 5.9f, 0, 0.3f, 20, 0 },    // swing back
        new[] { 6.4f, 0, 0.25f, 20, 0 },
    };

    const float DigCycle = 6.4f, DumpAt = 4.4f;

    void Dig(double delta)
    {
        double prev = _bucketT;
        _bucketT += delta;
        if (_bucketT >= DigCycle)
        {
            _bucketT -= DigCycle;
            prev = 0;
            _toTruck = _truck.IsParked && _truckLoad < 1;
        }

        float t = (float)_bucketT;
        int k = 0;
        while (k < DigKeys.Length - 2 && t >= DigKeys[k + 1][0]) k++;
        var a = DigKeys[k];
        var b = DigKeys[k + 1];
        float s = Smooth(Mathf.Clamp((t - a[0]) / (b[0] - a[0]), 0, 1));
        float P(int i) => Mathf.Lerp(a[i], b[i], s);

        var ex = _excavator;
        ex.Upper.Rotation = new Vector3(0, P(1) * (_toTruck ? Mathf.Pi : 0.5f), 0); // no truck: dump beside the pit
        ex.Boom.Rotation = new Vector3(0, 0, P(2));
        ex.Stick.RotationDegrees = new Vector3(0, 0, P(3));
        ex.Bucket.RotationDegrees = new Vector3(0, 0, P(4));
        ex.BucketDirt.Visible = t > 2.1f && t < DumpAt + 0.15f;
        ex.Dust.Emitting = t > 1.3f && t < 2.6f;
        ex.DirtFall.Emitting = t > DumpAt - 0.15f && t < DumpAt + 0.5f;
        if (_toTruck && prev < DumpAt + 0.2 && _bucketT >= DumpAt + 0.2) _truckLoad = Mathf.Min(1, _truckLoad + 1 / 3f);
        if (_toTruck && prev < 5.6 && _bucketT >= 5.6 && _truckLoad >= 0.99f) _truck.Leave();
    }

    public string WaitingFor(Construction job)
    {
        if (job == null || job.Done) return null;
        return job.PhaseIndex switch
        {
            0 when !_excavator.IsParked => "the excavator",
            1 when !_mixer.IsParked => "the concrete mixer",
            2 when _delivered != 2 => "the brick delivery",
            3 when _delivered != 3 => "the roof tile delivery",
            _ => null,
        };
    }

    static float Smooth(float x) => x * x * (3 - 2 * x);

    static void ShowPallets(Node3D row, bool show, float left)
    {
        row.Visible = show;
        int n = row.GetChildCount();
        for (int i = 0; i < n; i++) row.GetChild<Node3D>(i).Visible = i < Mathf.CeilToInt(left * n);
    }
}
