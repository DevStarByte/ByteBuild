using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;

// A career written to and read from JSON. Plain data only: jobs are stored without their bank link,
// and a pending decision is never saved (the game saves again once it is answered).
public class SaveGame
{
    public int Version = 1;
    public double Day, NextOffer, NextRivalGrab, DayDone;
    public int Money, Credit, Reputation, Built;
    public bool Sandbox, Overtime;
    public Dictionary<string, int> RivalHouses;
    public long BuiltValue;
    public Dictionary<string, long> RivalValue;
    public bool[] Open;
    public List<Plot> Plots;
    public List<Offer> Offers;
    public List<BidData> Bids;
    public List<Employee> Staff, Market;
    public List<SiteData> Sites;
    public List<ContractData> Backlog;

    public record BidData(int Plot, int Price, Quality Quality);
    public record JobData(int Price, string Client, string Address, Quality Quality, int PhaseIndex, double PhaseDays, bool PhasePaid, int Type = 0, int Value = 0);
    public record ContractData(JobData Job, int Plot, double Due);
    public record SiteData(int Team, JobData Job, int Plot, double Due, double Signed, double StallUntil, double HandoverAt, bool Inspected);

    static readonly JsonSerializerOptions Options = new() { IncludeFields = true };

    public string ToJson() => JsonSerializer.Serialize(this, Options);
    public static SaveGame FromJson(string json) => JsonSerializer.Deserialize<SaveGame>(json, Options);

    public static JobData Pack(Construction j) => j == null ? null : new(j.Price, j.Client, j.Address, j.Quality, j.PhaseIndex, j.PhaseDays, j.PhasePaid, j.Type, j.Value);

    public static Construction Unpack(JobData d, Account bank) => d == null ? null : new Construction
    {
        Bank = bank, Price = d.Price, Client = d.Client, Address = d.Address, Quality = d.Quality,
        Started = true, PhaseIndex = d.PhaseIndex, PhaseDays = d.PhaseDays, PhasePaid = d.PhasePaid,
        Type = d.Type, Phases = BuildingType.All[d.Type].Phases, JobName = BuildingType.All[d.Type].Name, Value = d.Value,
    };

    public static void SelfCheck()
    {
        var c = new Career(3);
        c.PlaceBid(c.Offers[0], 0.9, Quality.Premium);
        for (int i = 0; i < 700; i++) // a week: the bid is won and the house is under way
        {
            if (c.Pending != null) c.Decide(0);
            c.Tick(0.01, _ => true);
        }
        c.AddTeam();
        c.Assign(c.Staff[0], 1);
        c.Overtime = true;

        var back = Career.Load(FromJson(c.Save().ToJson()), 9);
        Trace.Assert(back.Day == c.Day && back.Money == c.Money && back.Bank.Credit == c.Bank.Credit && back.Reputation == c.Reputation, "money, day and name survive a save");
        Trace.Assert(back.Sites.Count == 2 && back.Sites[0].Job?.Address == c.Sites[0].Job?.Address && back.Sites[0].Job?.PhaseIndex == c.Sites[0].Job?.PhaseIndex, "teams and their jobs survive a save");
        Trace.Assert(back.Sites[0].Job == null || back.Sites[0].Job.Bank == back.Bank, "a loaded job pays from the loaded account");
        Trace.Assert(back.Staff.Select(e => e.Name + e.Team).SequenceEqual(c.Staff.Select(e => e.Name + e.Team)) && back.Overtime, "the crew survives a save");
        Trace.Assert(back.Plots.Select(p => p.Owner).SequenceEqual(c.Plots.Select(p => p.Owner)) && back.Offers.Count == c.Offers.Count, "the city survives a save");
    }
}
