using System.Linq;
using Godot;

// The site schedule: one bar per phase on a day axis, finished work filled in, an orange line at today.
public partial class ScheduleChart : Control
{
    public Construction Site;

    const float Axis = 22, Row = 30, NameW = 92, CostW = 72, Gap = 10;

    public override void _Ready() => CustomMinimumSize = new Vector2(0, Axis + Row * Construction.HousePhases.Length);

    public override void _Draw()
    {
        if (Site == null) return;
        var phases = Site.Phases;
        double total = phases.Sum(p => p.Days);
        float left = NameW, width = Size.X - NameW - CostW - Gap;
        float X(double day) => left + (float)(day / total) * width;

        int step = (int)System.Math.Ceiling(total / 13); // long jobs: a line every few days so the numbers stay readable
        for (int d = 0; d <= total; d += step)
        {
            DrawLine(new Vector2(X(d), Axis - 4), new Vector2(X(d), Size.Y), new Color(Ui.Rule, 0.7f), 1);
            if (d + step <= total + 0.01) DrawString(Ui.Body, new Vector2(X(d), Axis - 8), (d + 1).ToString(), HorizontalAlignment.Center, X(d + step) - X(d), 12, Ui.Steel);
        }

        double start = 0, today = Site.Done ? total : 0;
        for (int i = 0; i < phases.Length; i++)
        {
            var p = phases[i];
            float y = Axis + i * Row;
            bool done = i < Site.PhaseIndex, current = Site.Started && i == Site.PhaseIndex;

            DrawString(current ? Ui.BodyMedium : Ui.Body, new Vector2(0, y + 20), p.Name, HorizontalAlignment.Left, NameW - 6, 15,
                done || current ? Ui.Graphite : Ui.Steel);
            DrawString(Ui.Body, new Vector2(Size.X - CostW, y + 20), $"${Site.PhaseCost(i):N0}", HorizontalAlignment.Right, CostW, 15,
                done ? Ui.Steel : Ui.Graphite);

            var bar = new Rect2(X(start), y + 8, X(start + p.Days) - X(start), Row - 16);
            if (done) DrawRect(bar, Ui.Graphite);
            else
            {
                DrawRect(bar, current ? Ui.Graphite : Ui.Steel, false, 1.5f);
                if (current) DrawRect(new Rect2(bar.Position, bar.Size.X * (float)Site.Progress, bar.Size.Y), Ui.Graphite);
            }
            if (current) today = start + Site.PhaseDays;
            start += p.Days;
        }

        if (Site.Started && !Site.Done)
        {
            float x = X(today);
            DrawLine(new Vector2(x, Axis - 2), new Vector2(x, Size.Y), Ui.Orange, 2);
            DrawColoredPolygon(new[] { new Vector2(x - 5, Axis - 8), new Vector2(x + 5, Axis - 8), new Vector2(x, Axis - 2) }, Ui.Orange);
        }
    }
}
