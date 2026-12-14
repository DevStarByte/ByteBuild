using System.Diagnostics;
using System.Linq;

// Pure game state, no Godot nodes: later the multiplayer host owns this and clients only draw it.
public record Phase(string Name, double Days, int Cost);

public class Account
{
    public int Money;
    public int Credit; // how far below zero the bank lets the company go
}

public enum Quality { Cheap, Standard, Premium }

public class Construction
{
    public static readonly string[] QualityNames = { "Cheap", "Standard", "Premium" };
    public static readonly double[] QualityCost = { 0.8, 1.0, 1.25 }; // material cost factor
    public static readonly Phase[] HousePhases =
    {
        new("Digging", 1, 8_000),
        new("Foundation", 2, 25_000),
        new("Walls", 4, 45_000),
        new("Roof", 2, 20_000),
        new("Finishing", 3, 30_000),
    };

    public const double UpfrontShare = 0.2; // share of the price paid when the contract is signed; the rest comes as phases are finished

    public string JobName = "Family house", Address = "Linden Street 4", Client = "";
    public int Price = 180_000;
    public int Value; // the client's budget: what the building is worth on the market, whatever it was won for
    public int Upfront => (int)(Price * UpfrontShare);

    // The client's payment when phase i is finished: the rest of the price, split by what each phase costs to build.
    public int Installment(int i)
    {
        int rest = Price - Upfront;
        int total = Phases.Sum(p => p.Cost);
        int before = Phases.Take(i).Sum(p => p.Cost);
        return i == Phases.Length - 1 ? rest - (int)((long)rest * before / total) : (int)((long)rest * Phases[i].Cost / total);
    }
    public Quality Quality = Quality.Standard;
    public int Type; // index into BuildingType.All
    public Phase[] Phases = HousePhases; // this job's schedule; bigger buildings take longer
    public int PhaseCost(int i) => (int)(Phases[i].Cost * QualityCost[(int)Quality]);
    public int CurrentCost => PhaseCost(PhaseIndex);
    public int TotalCost => System.Linq.Enumerable.Range(0, Phases.Length).Sum(PhaseCost);

    public Account Bank = new() { Money = 80_000 }; // shared with the company, so every job pays from one account

    public int Money
    {
        get => Bank.Money;
        set => Bank.Money = value;
    }

    public bool Started;
    public int PhaseIndex; // == Phases.Length when the building is done
    public double PhaseDays; // days worked in the current phase
    public bool PhasePaid;
    public string Blocked; // why work stopped, or null

    public bool Done => PhaseIndex >= Phases.Length;
    public Phase Current => Done ? null : Phases[PhaseIndex];
    public double Progress => Done ? 1 : PhaseDays / Current.Days;

    public void Accept()
    {
        if (Started) return;
        Started = true;
        Money += Upfront;
    }

    public void Advance(double days)
    {
        while (Started && !Done && days > 0)
        {
            if (!PhasePaid)
            {
                if (Money - CurrentCost < -Bank.Credit)
                {
                    Blocked = $"Not enough money for {Current.Name}";
                    return;
                }

                Money -= CurrentCost;
                PhasePaid = true;
                Blocked = null;
            }

            double step = System.Math.Min(days, Current.Days - PhaseDays);
            PhaseDays += step;
            days -= step;
            if (PhaseDays >= Current.Days)
            {
                Money += Installment(PhaseIndex);
                PhaseIndex++;
                PhaseDays = 0;
                PhasePaid = false;
            }
        }
    }

    // Where a house built at normal pace would be after `days` of work, slowed by `pace` (> 1 is slower). For rivals.
    public static (int phase, float progress) StageAt(double days, double pace) => StageAt(days, pace, HousePhases);

    public static (int phase, float progress) StageAt(double days, double pace, Phase[] phases)
    {
        for (int i = 0; i < phases.Length; i++)
        {
            double d = phases[i].Days * pace;
            if (days < d) return (i, (float)(days / d));
            days -= d;
        }

        return (phases.Length, 1);
    }

    public static void SelfCheck()
    {
        var c = new Construction();
        c.Advance(5);
        Trace.Assert(c.PhaseIndex == 0 && c.Money == 80_000, "nothing happens before the contract is signed");
        c.Accept();
        Trace.Assert(c.Money == 116_000, "upfront payment");
        c.Advance(0.5);
        Trace.Assert(c.PhaseIndex == 0 && c.Money == 108_000, "first phase paid once");
        Trace.Assert(Enumerable.Range(0, c.Phases.Length).Sum(c.Installment) == c.Price - c.Upfront, "the installments add up to the rest of the price");
        c.Advance(100);
        Trace.Assert(c.Done && c.Money == 80_000 + 180_000 - 128_000, "final profit");

        Trace.Assert(
            StageAt(0.5, 1) == (0, 0.5f) && StageAt(2, 1) == (1, 0.5f) && StageAt(99, 1).phase == HousePhases.Length,
            "rival stages");

        var cheap = new Construction { Quality = Quality.Cheap };
        Trace.Assert(cheap.TotalCost == 102_400 && cheap.PhaseCost(0) == 6_400, "cheap materials cost 80%");

        var poor = new Construction { Money = 0, Started = true };
        poor.Advance(1);
        Trace.Assert(poor.Blocked != null && poor.PhaseDays == 0, "no work without money");
    }
}