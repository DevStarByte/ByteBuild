using System.Diagnostics;

// Pure game state, no Godot nodes: later the multiplayer host owns this and clients only draw it.
public record Phase(string Name, double Days, int Cost);

public class Construction
{
    public static readonly Phase[] HousePhases =
    {
        new("Digging", 1, 8_000),
        new("Foundation", 2, 25_000),
        new("Walls", 4, 45_000),
        new("Roof", 2, 20_000),
        new("Finishing", 3, 30_000),
    };

    public const string JobName = "Family house", Address = "Linden Street 4";
    public const int ContractPrice = 180_000;
    public const double Upfront = 0.3; // share of the price paid when the contract is signed

    public int Money = 80_000;
    public bool Started;
    public int PhaseIndex;     // == HousePhases.Length when the house is done
    public double PhaseDays;   // days worked in the current phase
    public bool PhasePaid;
    public string Blocked;     // why work stopped, or null

    public bool Done => PhaseIndex >= HousePhases.Length;
    public Phase Current => Done ? null : HousePhases[PhaseIndex];
    public double Progress => Done ? 1 : PhaseDays / Current.Days;

    public void Accept()
    {
        if (Started) return;
        Started = true;
        Money += (int)(ContractPrice * Upfront);
    }

    public void Advance(double days)
    {
        while (Started && !Done && days > 0)
        {
            if (!PhasePaid)
            {
                if (Money < Current.Cost) { Blocked = $"Not enough money for {Current.Name}"; return; }
                Money -= Current.Cost;
                PhasePaid = true;
                Blocked = null;
            }
            double step = System.Math.Min(days, Current.Days - PhaseDays);
            PhaseDays += step;
            days -= step;
            if (PhaseDays >= Current.Days)
            {
                PhaseIndex++;
                PhaseDays = 0;
                PhasePaid = false;
                if (Done) Money += ContractPrice - (int)(ContractPrice * Upfront);
            }
        }
    }

    public static void SelfCheck()
    {
        var c = new Construction();
        c.Advance(5);
        Trace.Assert(c.PhaseIndex == 0 && c.Money == 80_000, "nothing happens before the contract is signed");
        c.Accept();
        Trace.Assert(c.Money == 134_000, "upfront payment");
        c.Advance(0.5);
        Trace.Assert(c.PhaseIndex == 0 && c.Money == 126_000, "first phase paid once");
        c.Advance(100);
        Trace.Assert(c.Done && c.Money == 80_000 + 180_000 - 128_000, "final profit");

        var poor = new Construction { Money = 0, Started = true };
        poor.Advance(1);
        Trace.Assert(poor.Blocked != null && poor.PhaseDays == 0, "no work without money");
    }
}
