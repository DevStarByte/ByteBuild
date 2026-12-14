using System.Linq;

// What can be built. Same five phases for every type; bigger buildings take longer and cost more.
// Pure data: Career uses the schedule and money, House draws the shape.
public enum Kind { House, Shop, Apartments, Office, Museum, Warehouse, Park }

public record BuildingType(Kind Kind, string Name, float W, float D, int Floors, float FloorH, bool FlatRoof,
    double DaysFactor, double CostFactor, int Budget, float DoorX, string[] PhaseNames = null)
{
    public static readonly BuildingType[] All =
    {
        new(Kind.House, "Family house", 12, 10, 1, 2.75f, false, 1.0, 1.0, 185_000, 0.8f),
        new(Kind.Shop, "Corner shop", 12, 10, 1, 3.5f, true, 0.8, 0.75, 140_000, 0),
        new(Kind.Apartments, "Apartment block", 13, 11, 3, 2.75f, true, 1.6, 1.9, 350_000, 0),
        new(Kind.Office, "Office building", 14, 11, 3, 3f, true, 1.7, 2.1, 390_000, 0),
        new(Kind.Museum, "Museum", 15, 12, 1, 6f, true, 2.0, 2.6, 470_000, 0),
        new(Kind.Warehouse, "Warehouse", 15, 12, 1, 6f, true, 1.4, 1.5, 290_000, 0),
        new(Kind.Park, "Town park", 15, 12, 1, 0.1f, true, 0.8, 0.55, 115_000, 0, new[] { "Clearing", "Paths", "Planting", "Water & benches", "Lawn" }),
    };

    public float H => Floors * FloorH; // wall height above the floor slab

    // The house schedule, stretched in time and money for this type.
    public Phase[] Phases => Construction.HousePhases
        .Select((p, i) => new Phase(PhaseNames?[i] ?? p.Name, System.Math.Round(p.Days * DaysFactor, 1), (int)(p.Cost * CostFactor / 1000) * 1000)).ToArray();

    public double PlannedDays => Phases.Sum(p => p.Days);
}
