using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

// One game in the city: districts, money, reputation, the crew, tenders, rival builders, the current job and events.
// Pure state like Construction, so a multiplayer host can own it later.
public enum PlotOwner { Empty, Old, Player, Rival }

// A street of plots. Richer districts pay more but open only once the company has proved itself.
// Types lists the building types clients there ask for (repeats make a type more common).
// Every street has plots on both sides: the north row faces the road (+z), the row across it faces back (-z).
public record District(string Name, float Z, float[] Xs, double Budget, int OpensAtBuilt, int OpensAtRep, int[] Types);

public class Plot
{
    public float X, Z;
    public bool Across;             // on the far side of the street, facing it from the south
    public float Setback;           // how far the building sits back from its usual line, so the fronts don't form one straight wall
    public const float AcrossOffset = 28; // the far-side row sits this much further south than the street's own row
    public int District, Number, Type; // Type: what stands or is being built here (BuildingType.All)
    public PlotOwner Owner;
    public bool Complete;           // a finished building stands here
    public double RivalStart = -1;  // day a rival started building
    public string Rival;
}

public class Employee
{
    public string Name;
    public int Skill;               // 1-5
    public int Wage;                // per day
    public double Mood = 70;        // 0-100; unhappy people work slower and quit
    public double AwayUntil = -1;   // hurt: off work until this day
    public int Team;                // which site team they work on

    public bool Present(double day) => day >= AwayUntil;
    public double Output => (0.6 + 0.15 * Skill) * (Mood < 30 ? 0.7 : 1); // a skill-3 worker in a fair mood = 1.05
}

public record Offer(int Plot, string Client, int Budget, int Days, double Closes, int Type = 0); // a tender: bids close on `Closes`
public record Bid(Offer Offer, int Price, Quality Quality);
public record Contract(Construction Job, int Plot, double Due);                       // won, waiting for the crew
public record Handover(Construction Job, double Days, int DaysLate, int Penalty, int Reputation, int Bonus);

// One site team's current job. Team A exists from the start; more teams can be opened.
public class Site
{
    public int Team;
    public Construction Job;        // won and not handed over yet, or null
    public int Plot = -1;
    public double Due, Signed, StallUntil, HandoverAt = -1;
    public bool Inspected, SeenPaid;
    public int SeenPhase;
    public string SeenBlocked;
    public string Name => $"Team {(char)('A' + Team)}";
}
public record Choice(string Label, System.Action Pick);
public record Decision(string Title, string Text, Choice[] Choices);

public class Career
{
    public const int CreditLimit = 50_000;   // per team: the bank lends more to a bigger company
    public const double LatePenalty = 0.03;  // share of the price lost per day late
    public const double RivalPace = 1.25;    // rivals take this much longer than the planned schedule
    public const int MaxOffers = 4, MaxBacklog = 2, MaxStaff = 16, MarketSize = 3;
    public const int MaxTeams = 4, TeamCost = 40_000, ForemanWage = 250; // a new team: machines, a site container and a foreman
    public const double OvertimeSpeed = 1.4, OvertimePay = 1.5;
    public const string City = "Millbrook";
    public static readonly District[] Districts =
    {
        // Plots sit in two blocks either side of the middle avenue (x = 0); the outer avenues run at x = ±100.
        // In the order they open: each one asks a bit more of the company and pays a bit more.
        new("Linden Street", 0, new float[] { -80, -60, -40, -20, 20, 40, 60, 80 }, 1.0, 0, 0, new[] { 0, 0, 0, 1, 1, 6 }),
        new("Market Street", 70, new float[] { -60, -40, -20, 20, 40, 60 }, 1.15, 1, 50, new[] { 1, 1, 2, 3, 0, 6 }),
        new("Oak Avenue", -70, new float[] { -80, -60, -40, -20, 20, 40, 60, 80 }, 1.3, 3, 55, new[] { 0, 0, 1, 2, 3, 6 }),
        new("Mill Lane", 140, new float[] { -60, -40, -20, 20, 40, 60 }, 1.4, 5, 60, new[] { 5, 5, 5, 3, 1 }),
        new("Harbor Heights", -140, new float[] { -60, -40, -20, 20, 40, 60 }, 1.65, 7, 65, new[] { 0, 2, 3, 4, 4, 6 }),
    };
    public static readonly double[] BidSteps = { 0.9, 1.0, 1.1, 1.2 }; // share of the client's budget
    public static readonly string[] Rivals = { "Ironclad Construction", "Hartley & Sons" };
    static readonly string[] Clients = { "The Novak family", "Mr and Mrs Okafor", "Dr Lindqvist", "The Brennans", "Ms Haddad", "The Moreau family", "Mr Petrov", "The Kowalskis", "Mrs Achebe", "The Fischers" };
    static readonly string[] Names = { "Marco", "Jana", "Tobias", "Aylin", "Pete", "Sven", "Lena", "Kofi", "Ines", "Dmitri", "Rosa", "Hank", "Mira", "Jonas", "Femi", "Olga", "Ravi", "Greta", "Bo", "Nadia" };
    static readonly double[] DefectChance = { 0.45, 0.12, 0.04 };

    public const int StartMoney = 100_000;
    public readonly Account Bank = new() { Money = StartMoney, Credit = CreditLimit };
    public bool Sandbox;
    public double Day;
    public int Reputation = 50;      // 0-100; it counts like a discount on your bids
    public readonly Plot[] Plots;
    public readonly List<Offer> Offers = new();
    public readonly List<Bid> Bids = new();
    public readonly List<Employee> Staff = new(), Market = new();
    public bool Overtime;
    public readonly List<Site> Sites = new() { new Site() };
    public readonly List<Contract> Backlog = new();
    public int Built;
    public long BuiltValue;  // sum of the prices of everything you handed over: the race is about value, not count
    public readonly Dictionary<string, long> RivalValue = Rivals.ToDictionary(r => r, _ => 0L);
    public readonly Dictionary<string, int> RivalHouses = Rivals.ToDictionary(r => r, _ => 0);
    public readonly bool[] Open = new bool[Districts.Length];
    public bool Bankrupt, Finished;
    public Decision Pending;         // an event waiting for the player; game time stops until it is decided
    public readonly Queue<Handover> Handovers = new(); // the UI shows and removes them
    public readonly List<(string Title, string Detail, bool Alert)> Events = new();

    readonly System.Random _rng;
    double _nextOffer, _nextRivalGrab = 4, _dayDone;

    public int Money => Bank.Money;
    public int FreePlots => Plots.Count(p => p.Owner == PlotOwner.Empty);
    public string Address(int plot) => $"{Districts[Plots[plot].District].Name} {Plots[plot].Number}";
    public int RivalBuilt => RivalHouses.Values.Sum();
    public int BestRival => RivalHouses.Values.Max();
    public long BestRivalValue => RivalValue.Values.Max();
    public bool Won => BuiltValue > BestRivalValue && Reputation >= WinReputation; // built more value than any single rival, and a good name
    public static string Short(long v) => v >= 1_000_000 ? $"${v / 1e6:0.0#}M" : $"${v / 1000:N0}k";
    public const int WinReputation = 50;
    public int Commitments => Sites.Count(s => s.Job != null) + Backlog.Count + Bids.Count;
    public bool CanBid => Commitments < Sites.Count + MaxBacklog;
    public bool Stalled(Site s) => Day < s.StallUntil;
    public int DailyWages => Sandbox ? 0 : (int)(Staff.Sum(e => e.Wage) * (Overtime ? OvertimePay : 1)) + (Sites.Count - 1) * ForemanWage;
    public IEnumerable<Employee> TeamOf(int team) => Staff.Where(e => e.Team == team);
    public double WorkRate(Site s) => TeamOf(s.Team).Where(e => e.Present(Day)).Sum(e => e.Output) / 4 * (Overtime ? OvertimeSpeed : 1);
    public Bid BidFor(int plot) => Bids.FirstOrDefault(b => b.Offer.Plot == plot);

    public Career(int seed)
    {
        _rng = new System.Random(seed);
        // The town starts empty: every building in it is still to be built, by you or a rival.
        Plots = Districts.SelectMany((d, di) => d.Xs.Select((x, i) => new Plot { X = x, Z = d.Z, District = di, Number = i * 2 + 1 })
            .Concat(d.Xs.Select((x, i) => new Plot { X = x, Z = d.Z + Plot.AcrossOffset, District = di, Number = i * 2 + 2, Across = true }))).ToArray();
        var layout = new System.Random(seed ^ 0x5eed); // its own sequence: the town's shape doesn't shift the rest of the game
        foreach (var p in Plots)
        {
            p.X += (float)(layout.NextDouble() * 4 - 2);
            p.Setback = (float)(layout.NextDouble() * 3);
        }
        Open[0] = true;
        foreach (var skill in new[] { 3, 2, 3, 2 }) Staff.Add(NewPerson(skill));
        RefreshMarket();
        NewOffer();
        NewOffer();
        _nextOffer = 1.5;
    }

    public void StartSandbox()
    {
        Sandbox = true;
        Bank.Money = 1_000_000;
    }

    // ---------- the clock ----------

    // Advance the game by `days`. canWork says whether a site may work (false while it waits for machines or deliveries).
    public void Tick(double days, System.Func<Site, bool> canWork)
    {
        if (Bankrupt || Finished || Pending != null) return;
        Day += days;
        for (; _dayDone + 1 <= Day; _dayDone++) NewDay();
        if (!Sandbox && Bank.Money < -Bank.Credit)
        {
            Bankrupt = true;
            Post("Bankrupt", "The bank has closed your account.", true);
            return;
        }

        for (int d = 1; d < Districts.Length; d++)
            if (!Open[d] && Built >= Districts[d].OpensAtBuilt && Reputation >= Districts[d].OpensAtRep)
            {
                Open[d] = true;
                Post($"{Districts[d].Name} is open to you", $"Clients there pay about {Districts[d].Budget - 1:P0} more.");
            }

        foreach (var o in Offers.Where(o => Day >= o.Closes).ToList()) CloseTender(o);
        if (Day >= _nextOffer)
        {
            NewOffer();
            _nextOffer = Day + (1 + _rng.NextDouble() * 1.5) / System.Math.Sqrt(Open.Count(o => o)); // more open districts, more clients
        }
        if (Day >= _nextRivalGrab) // meanwhile rivals build in the districts still closed to you
        {
            var closed = Enumerable.Range(0, Plots.Length).Where(i => Plots[i].Owner == PlotOwner.Empty && !Open[Plots[i].District]).ToList();
            if (closed.Count > 0)
            {
                int plot = closed[_rng.Next(closed.Count)];
                GiveToRival(plot, Rivals[_rng.Next(Rivals.Length)], PickType(plot));
                Post($"{Plots[plot].Rival} builds in {Districts[Plots[plot].District].Name}", $"{Address(plot)}. Open that district to compete there.");
            }
            _nextRivalGrab = Day + 5 + _rng.NextDouble() * 4;
        }
        foreach (var p in Plots.Where(p => p.Owner == PlotOwner.Rival && !p.Complete))
            if (Construction.StageAt(Day - p.RivalStart, RivalPace, BuildingType.All[p.Type].Phases).phase >= Construction.HousePhases.Length)
            {
                p.Complete = true;
                RivalHouses[p.Rival]++;
                RivalValue[p.Rival] += (long)(BuildingType.All[p.Type].Budget * Districts[p.District].Budget);
            }

        foreach (var site in Sites)
        {
            var job = site.Job;
            if (job == null) continue;
            if (canWork(site) && !Stalled(site) && !job.Done) job.Advance(days * WorkRate(site));
            Watch(site);
            if (Pending != null) break; // one question at a time
            if (job.Done && !site.Inspected) Inspect(site);
            else if (job.Done && site.HandoverAt >= 0 && Day >= site.HandoverAt) HandOver(site);
        }

        if (Sites.All(s => s.Job == null) && Bids.Count == 0 && Plots.All(p => p.Complete))
        {
            Finished = true;
            Post($"{City} is built up", $"You built {Short(BuiltValue)}, the best rival {Short(BestRivalValue)}.");
        }
    }

    // Once a day: wages, moods, the job market, and maybe an event on site.
    void NewDay()
    {
        Bank.Money -= DailyWages;
        var working = Sites.Where(s => s.Job != null && !s.Job.Done && !Stalled(s)).ToList();
        foreach (var e in Staff.ToList())
        {
            bool busy = working.Any(s => s.Team == e.Team);
            e.Mood = System.Math.Clamp(e.Mood + (Overtime ? -7 : busy ? 2 : 5), 0, 100);
            if (e.Mood < 15)
            {
                Staff.Remove(e);
                Post($"{e.Name} quit", "Too much overtime and too little thanks.", true);
            }
        }
        if ((int)_dayDone % 3 == 2) RefreshMarket();
        if (working.Count > 0 && Pending == null && _rng.NextDouble() < (Overtime ? 0.22 : 0.15)) RandomEvent(working[_rng.Next(working.Count)]);
        else if (Pending == null && Staff.FirstOrDefault(e => e.Mood < 35) is { } sad && _rng.NextDouble() < 0.25) RaiseRequest(sad);
    }

    // ---------- tenders ----------

    // A client in a district open to you puts a building out to tender.
    void NewOffer()
    {
        var free = Enumerable.Range(0, Plots.Length)
            .Where(i => Plots[i].Owner == PlotOwner.Empty && Open[Plots[i].District] && Offers.All(o => o.Plot != i)).ToList();
        if (free.Count == 0 || Offers.Count >= MaxOffers) return;
        int plot = free[_rng.Next(free.Count)];
        var district = Districts[Plots[plot].District];
        int type = PickType(plot);
        var kind = BuildingType.All[type];
        int budget = (int)(kind.Budget * (0.9 + _rng.NextDouble() * 0.2) * district.Budget) / 1000 * 1000;
        int days = (int)System.Math.Round(kind.PlannedDays + 1 + _rng.Next((int)(kind.PlannedDays * 1.8))); // from tight to roomy
        string client = kind.Kind == Kind.Park ? $"the Town of {City}" : Clients[_rng.Next(Clients.Length)]; // parks are public works
        var o = new Offer(plot, client, budget, days, Day + 3 + _rng.NextDouble() * 3, type);
        Offers.Add(o);
        Post("New tender", $"{kind.Name} for {o.Client}, {Address(plot)}: budget ${budget:N0}");
    }

    public bool PlaceBid(Offer o, double share, Quality quality)
    {
        if (!CanBid || !Offers.Contains(o) || BidFor(o.Plot) != null) return false;
        Bids.Add(new Bid(o, (int)(o.Budget * share / 1000) * 1000, quality));
        return true;
    }

    public void WithdrawBid(Bid b) => Bids.Remove(b);

    // Reputation counts like a discount: at 50 a bid is taken at face value, at 100 it looks 15% cheaper.
    public double Effective(int price) => price * (1.15 - Reputation / 100.0 * 0.3);

    // One rival bids between these shares of the budget on every tender.
    public const double RivalLow = 0.85, RivalHigh = 1.2;
    public double WinChance(int price, int budget) => System.Math.Clamp((RivalHigh - Effective(price) / budget) / (RivalHigh - RivalLow), 0, 1);

    void CloseTender(Offer o)
    {
        Offers.Remove(o);
        var plot = Plots[o.Plot];
        if (plot.Owner != PlotOwner.Empty) return;
        int rivalBid = (int)(o.Budget * (RivalLow + _rng.NextDouble() * (RivalHigh - RivalLow)) / 1000) * 1000;
        string rival = Rivals[_rng.Next(Rivals.Length)];
        var bid = BidFor(o.Plot);
        Bids.Remove(bid);
        if (bid != null && Effective(bid.Price) <= rivalBid)
        {
            Win(bid);
            return;
        }
        GiveToRival(o.Plot, rival, o.Type);
        Post(bid != null ? $"Lost {Address(o.Plot)}" : $"{rival} took {Address(o.Plot)}",
            bid != null ? $"{rival} won with ${rivalBid:N0}. You bid ${bid.Price:N0}." : $"{o.Client} went with a rival.", bid != null);
    }

    public void ForceWin(Offer o) => Win(new Bid(o, o.Budget, Quality.Standard)); // dev screenshots only

    int PickType(int plot)
    {
        var types = Districts[Plots[plot].District].Types;
        return types[_rng.Next(types.Length)];
    }

    void GiveToRival(int plot, string rival, int type)
    {
        Plots[plot].Type = type;
        Plots[plot].Owner = PlotOwner.Rival;
        Plots[plot].RivalStart = Day;
        Plots[plot].Rival = rival;
    }

    void Win(Bid b)
    {
        var o = b.Offer;
        Plots[o.Plot].Owner = PlotOwner.Player;
        var kind = BuildingType.All[o.Type];
        Plots[o.Plot].Type = o.Type;
        var job = new Construction { Bank = Bank, Price = b.Price, Client = o.Client, Address = Address(o.Plot), Quality = b.Quality, Type = o.Type, Phases = kind.Phases, JobName = kind.Name, Value = o.Budget };
        job.Accept();
        var contract = new Contract(job, o.Plot, System.Math.Ceiling(Day + o.Days)); // due at the end of that day
        var free = Sites.FirstOrDefault(s => s.Job == null);
        Post($"Won {Address(o.Plot)}", $"${b.Price:N0}, {Construction.QualityNames[(int)b.Quality].ToLower()} materials. ${job.Upfront:N0} received"
            + (free == null ? ". It waits for a free team." : $". {free.Name} starts now."));
        if (free != null) Start(free, contract);
        else Backlog.Add(contract);
    }

    void Start(Site s, Contract c)
    {
        s.Job = c.Job;
        s.Plot = c.Plot;
        s.Signed = Day;
        s.Due = c.Due;
        s.Inspected = false;
        s.HandoverAt = -1;
        s.StallUntil = 0;
        s.SeenPhase = 0;
        s.SeenPaid = false;
        s.SeenBlocked = null;
    }

    // A new team takes the next waiting contract right away.
    public bool AddTeam()
    {
        if (Sites.Count >= MaxTeams || (!Sandbox && Bank.Money - TeamCost < -Bank.Credit)) return false;
        Bank.Money -= TeamCost;
        Bank.Credit += CreditLimit;
        var site = new Site { Team = Sites.Count };
        Sites.Add(site);
        Post($"{site.Name} founded", $"−${TeamCost:N0}. Move people onto it on the Crew tab.");
        if (Backlog.Count > 0)
        {
            Start(site, Backlog[0]);
            Backlog.RemoveAt(0);
        }
        return true;
    }

    public void Assign(Employee e, int team) => e.Team = System.Math.Clamp(team, 0, Sites.Count - 1);

    // ---------- the crew ----------

    Employee NewPerson(int skill) => new()
    {
        Name = Names[_rng.Next(Names.Length)],
        Skill = skill,
        Wage = 150 + 60 * skill + _rng.Next(-30, 31),
        Mood = 60 + _rng.Next(25),
    };

    void RefreshMarket()
    {
        Market.Clear();
        for (int i = 0; i < MarketSize; i++) Market.Add(NewPerson(1 + _rng.Next(5)));
    }

    public bool Hire(Employee e)
    {
        if (Staff.Count >= MaxStaff || !Market.Remove(e)) return false;
        e.Team = Sites.OrderBy(s => TeamOf(s.Team).Count()).First().Team; // joins the smallest team
        Staff.Add(e);
        Post($"{e.Name} hired", $"Skill {e.Skill}, ${e.Wage:N0} a day");
        return true;
    }

    public int Severance(Employee e) => 3 * e.Wage;

    public void Fire(Employee e)
    {
        if (!Staff.Remove(e)) return;
        Bank.Money -= Severance(e);
        foreach (var x in Staff) x.Mood = System.Math.Max(0, x.Mood - 5); // the others notice
        Post($"{e.Name} let go", $"−${Severance(e):N0} severance");
    }

    // ---------- events ----------

    public void Decide(int choice)
    {
        var d = Pending;
        Pending = null;
        d?.Choices[choice].Pick();
    }

    void Ask(string title, string text, params Choice[] choices) => Pending = new Decision(title, text, choices);

    void Stall(Site s, double days) => s.StallUntil = System.Math.Max(s.StallUntil, Day) + days;

    void RandomEvent(Site site)
    {
        int phase = site.Job.PhaseIndex;
        string where = Sites.Count > 1 ? $" at {site.Job.Address} ({site.Name})" : "";
        int roll = _rng.Next(3);
        if (roll == 0 && phase is 0 or 1 or 3)
            Ask("Heavy rain", $"A storm is coming. Rain will stop work{where} for two days.",
                new Choice("Wait it out (2 days lost)", () => Stall(site, 2)),
                new Choice("Tarps and pumps (−$6,000, half a day lost)", () => { Bank.Money -= 6_000; Stall(site, 0.5); }));
        else if (roll == 1 && phase is 2 or 3)
        {
            string what = phase == 2 ? "bricks" : "roof tiles";
            Ask("Supplier delay", $"The next load of {what}{where} will come three days late.",
                new Choice("Wait (3 days lost)", () => Stall(site, 3)),
                new Choice("Buy from another supplier (−$9,000)", () => Bank.Money -= 9_000));
        }
        else if (TeamOf(site.Team).ToList() is { Count: > 0 } team)
        {
            var hurt = team[_rng.Next(team.Count)];
            Ask($"Accident: {hurt.Name} is hurt", $"{hurt.Name} fell from the scaffolding and is off work for five days."
                                                   + (Overtime ? " The crew is tired from overtime." : ""),
                new Choice("Pay the bills and a bonus (−$3,000, crew mood +15)", () => { Bank.Money -= 3_000; Cheer(15); hurt.AwayUntil = Day + 5; }),
                new Choice("Carry on (crew mood −15)", () => { Cheer(-15); hurt.AwayUntil = Day + 5; }));
        }
    }

    void RaiseRequest(Employee e) =>
        Ask($"{e.Name} wants a raise", $"{e.Name} is unhappy and asks for $60 more a day.",
            new Choice("Give the raise (+$60 a day, mood +30)", () => { e.Wage += 60; e.Mood += 30; }),
            new Choice("Refuse (mood −10)", () => e.Mood -= 10));

    void Cheer(int amount)
    {
        foreach (var e in Staff) e.Mood = System.Math.Clamp(e.Mood + amount, 0, 100);
    }

    // The client's inspection when the building is done. Cheap materials and a weak crew find more defects.
    void Inspect(Site site)
    {
        var job = site.Job;
        site.Inspected = true;
        var team = TeamOf(site.Team).ToList();
        double avgSkill = team.Count > 0 ? team.Average(e => e.Skill) : 1;
        double chance = DefectChance[(int)job.Quality] + (avgSkill < 2.5 ? 0.1 : 0);
        if (_rng.NextDouble() >= chance) { site.HandoverAt = Day; return; }
        Ask("Inspection found defects", $"{job.Client} found cracks and a leaking window at {job.Address}.",
            new Choice("Fix it properly (−$8,000, 2 days)", () => { Bank.Money -= 8_000; site.HandoverAt = Day + 2; }),
            new Choice("Patch it quickly (−$2,000, reputation −10)", () => { Bank.Money -= 2_000; Reputation = System.Math.Max(0, Reputation - 10); site.HandoverAt = Day; }));
    }

    void Watch(Site s)
    {
        var job = s.Job;
        string who = Sites.Count > 1 ? $" ({s.Name})" : "";
        for (; s.SeenPhase < job.PhaseIndex; s.SeenPhase++) { Post($"{job.Phases[s.SeenPhase].Name} finished{who}", $"+${job.Installment(s.SeenPhase):N0} from {job.Client}"); s.SeenPaid = false; }
        if (!job.Done && job.PhasePaid && !s.SeenPaid) { s.SeenPaid = true; Post($"{job.Current.Name} started{who}", $"${job.CurrentCost:N0} paid"); }
        if (job.Blocked != s.SeenBlocked)
        {
            s.SeenBlocked = job.Blocked;
            if (s.SeenBlocked != null) Post($"Work stopped{who}", s.SeenBlocked, true);
        }
    }

    void HandOver(Site site)
    {
        var job = site.Job;
        int late = System.Math.Max(0, (int)System.Math.Ceiling(Day - site.Due - 0.01));
        int penalty = (int)(job.Price * System.Math.Min(LatePenalty * late, 0.3));
        int bonus = job.Quality == Quality.Premium && late == 0 ? job.Price / 20 : 0;
        int rep = (late == 0 ? 10 : -System.Math.Min(5 * late, 25)) + (job.Quality == Quality.Premium ? 5 : 0);
        Bank.Money += bonus - penalty;
        Reputation = System.Math.Clamp(Reputation + rep, 0, 100);
        Plots[site.Plot].Complete = true;
        Built++;
        BuiltValue += job.Value > 0 ? job.Value : job.Price;
        Handovers.Enqueue(new Handover(job, Day - site.Signed, late, penalty, rep, bonus));
        Post($"{job.JobName} handed over", late == 0 ? $"${job.Installment(job.Phases.Length - 1) + bonus:N0} final payment, on time" : $"{late} {(late == 1 ? "day" : "days")} late: −${penalty:N0}", late > 0);
        site.Job = null;
        site.Plot = -1;
        if (Backlog.Count > 0)
        {
            Start(site, Backlog[0]);
            Backlog.RemoveAt(0);
            var next = site.Job;
            Post($"Next job started ({site.Name})", site.Due >= Day ? $"{next.Address}, due in {site.Due - Day:0} days" : $"{next.Address}, already {Day - site.Due:0} days late", site.Due - Day < 12);
        }
    }

    void Post(string title, string detail = null, bool alert = false) => Events.Add((title, detail, alert));

    double Rate(Site s) => System.Math.Max(WorkRate(s), 0.1);

    // The earliest day a team could start one more job, after its current job and everything already waiting.
    public double FreeOn()
    {
        var free = Sites.Select(s => s.Job == null ? Day
            : Day + (s.Job.Phases.Skip(s.Job.PhaseIndex).Sum(p => p.Days) - s.Job.PhaseDays) / Rate(s)).ToList();
        var waiting = Backlog.Select(c => c.Job.Phases.Sum(p => p.Days)).Concat(Bids.Select(b => BuildingType.All[b.Offer.Type].PlannedDays));
        foreach (var days in waiting)
        {
            int k = free.IndexOf(free.Min());
            free[k] += days / Rate(Sites[k]);
        }
        return free.Min();
    }

    // ---------- saving ----------

    public SaveGame Save() => new()
    {
        Day = Day, NextOffer = _nextOffer, NextRivalGrab = _nextRivalGrab, DayDone = _dayDone,
        Money = Bank.Money, Credit = Bank.Credit, Reputation = Reputation, Built = Built, Sandbox = Sandbox, Overtime = Overtime,
        RivalHouses = new Dictionary<string, int>(RivalHouses), Open = (bool[])Open.Clone(),
        BuiltValue = BuiltValue, RivalValue = new Dictionary<string, long>(RivalValue),
        Plots = Plots.ToList(), Offers = Offers.ToList(), Staff = Staff.ToList(), Market = Market.ToList(),
        Bids = Bids.Select(b => new SaveGame.BidData(b.Offer.Plot, b.Price, b.Quality)).ToList(),
        Sites = Sites.Select(s => new SaveGame.SiteData(s.Team, SaveGame.Pack(s.Job), s.Plot, s.Due, s.Signed, s.StallUntil, s.HandoverAt, s.Inspected)).ToList(),
        Backlog = Backlog.Select(c => new SaveGame.ContractData(SaveGame.Pack(c.Job), c.Plot, c.Due)).ToList(),
    };

    // A career from a save. The random numbers start fresh, so what happens next differs from before the save.
    public static Career Load(SaveGame g, int seed)
    {
        var c = new Career(seed);
        c.Day = g.Day;
        c._nextOffer = g.NextOffer;
        c._nextRivalGrab = g.NextRivalGrab;
        c._dayDone = g.DayDone;
        c.Bank.Money = g.Money;
        c.Bank.Credit = g.Credit;
        c.Reputation = g.Reputation;
        c.Built = g.Built;
        c.Sandbox = g.Sandbox;
        c.Overtime = g.Overtime;
        foreach (var (k, v) in g.RivalHouses) c.RivalHouses[k] = v;
        c.BuiltValue = g.BuiltValue;
        if (g.RivalValue != null) foreach (var (k, v) in g.RivalValue) c.RivalValue[k] = v;
        for (int i = 0; i < c.Open.Length && i < g.Open.Length; i++) c.Open[i] = g.Open[i];
        for (int i = 0; i < c.Plots.Length && i < g.Plots.Count; i++) c.Plots[i] = g.Plots[i];
        c.Offers.Clear();
        c.Offers.AddRange(g.Offers);
        c.Bids.Clear();
        foreach (var b in g.Bids)
            if (c.Offers.FirstOrDefault(o => o.Plot == b.Plot) is { } offer) c.Bids.Add(new Bid(offer, b.Price, b.Quality));
        c.Staff.Clear();
        c.Staff.AddRange(g.Staff);
        c.Market.Clear();
        c.Market.AddRange(g.Market);
        c.Sites.Clear();
        foreach (var s in g.Sites)
            c.Sites.Add(new Site
            {
                Team = s.Team, Job = SaveGame.Unpack(s.Job, c.Bank), Plot = s.Plot, Due = s.Due, Signed = s.Signed,
                StallUntil = s.StallUntil, HandoverAt = s.HandoverAt, Inspected = s.Inspected,
                SeenPhase = s.Job?.PhaseIndex ?? 0, SeenPaid = s.Job?.PhasePaid ?? false, // don't announce old news again
            });
        c.Backlog.Clear();
        c.Backlog.AddRange(g.Backlog.Select(x => new Contract(SaveGame.Unpack(x.Job, c.Bank), x.Plot, x.Due)));
        c.Events.Clear();
        return c;
    }

    // ---------- checks ----------

    // Dev balance check: simple players for every tender. Run with "-- --balance".
    public static string Balance(int games, double share, Quality quality, bool careful, bool grow = false)
    {
        int wins = 0, bankrupt = 0, late = 0, handovers = 0;
        long money = 0;
        double days = 0, townShare = 0;
        for (int seed = 0; seed < games; seed++)
        {
            var c = new Career(seed);
            for (int i = 0; i < 25_000 && !c.Finished && !c.Bankrupt; i++) // at most 250 days
            {
                if (c.Pending != null) c.Decide(c.Money > 30_000 ? 1 : 0); // pay to save time when there is money
                if (careful && grow && c.Sites.Count < MaxTeams && c.Backlog.Count > 0 && c.Money > 150_000 && c.AddTeam())
                    for (int k = 0; k < c.Staff.Count; k++) c.Assign(c.Staff[k], k % c.Sites.Count);
                if (careful && c.Staff.Count < (grow ? 5 : 6) * c.Sites.Count && c.Money > 40_000 && c.Market.OrderByDescending(e => e.Skill).FirstOrDefault(e => e.Skill >= 3) is { } good) c.Hire(good);
                foreach (var o in c.Offers.ToList())
                    if (!careful || c.FreeOn() + BuildingType.All[o.Type].PlannedDays + 1 <= c.Day + o.Days) c.PlaceBid(o, share, quality);
                c.Tick(0.01, _ => true);
                while (c.Handovers.TryDequeue(out var h)) { handovers++; if (h.DaysLate > 0) late++; }
            }
            if (c.Bankrupt) bankrupt++;
            else if (c.Won) wins++;
            money += c.Money;
            days += c.Day;
            townShare += (double)c.BuiltValue / System.Math.Max(1, c.BuiltValue + c.RivalValue.Values.Sum());
        }
        return $"{games} games: {wins} won, {bankrupt} bankrupt, {games - wins - bankrupt} lost; {late}/{handovers} late; average bank ${money / games:N0}; {days / games:0} days, your share of the town {townShare / games:P0}";
    }

    static void Run(Career c, double days, int choice = 0)
    {
        for (double t = 0; t < days; t += 0.01)
        {
            if (c.Pending != null) c.Decide(choice);
            c.Tick(0.01, _ => true);
        }
    }

    public static void SelfCheck()
    {
        var c = new Career(1);
        Trace.Assert(c.Offers.Count == 2 && c.FreePlots == 68 && c.Staff.Count == 4 && c.Open.Count(o => o) == 1, "two tenders, an empty town of 68 plots, four workers, one open district at the start");
        Trace.Assert(c.Offers.All(o => c.Plots[o.Plot].District == 0), "tenders only come from open districts");
        Trace.Assert(c.DailyWages > 900 && c.DailyWages < 1_500 && System.Math.Abs(c.WorkRate(c.Sites[0]) - 0.975) < 0.01, "a fair starting crew");
        var o = c.Offers[0];
        Trace.Assert(c.PlaceBid(o, 0.9, Quality.Standard) && !c.PlaceBid(o, 1.0, Quality.Standard), "one bid per tender");
        Run(c, o.Closes - c.Day + 0.05);
        Trace.Assert(c.Sites[0].Job?.Price == (int)(o.Budget * 0.9 / 1000) * 1000, "a low bid with a fair name wins");

        c.Overtime = true;
        Trace.Assert(System.Math.Abs(c.WorkRate(c.Sites[0]) - 0.975 * OvertimeSpeed) < 0.01, "overtime speeds the crew up");
        c.Overtime = false;

        var f = c.Staff[0];
        int before = c.Money;
        c.Fire(f);
        Trace.Assert(c.Staff.Count == 3 && c.Money == before - 3 * f.Wage, "firing costs three days' wages");
        var hire = c.Market[0];
        Trace.Assert(c.Hire(hire) && c.Staff.Contains(hire) && !c.Market.Contains(hire), "hiring moves a person onto the crew");

        c.Pending = new Decision("Test", "", new[] { new Choice("ok", () => { }) });
        double day = c.Day;
        c.Tick(1, _ => true);
        Trace.Assert(c.Day == day, "time stops while a decision waits");
        c.Decide(0);
        Run(c, 30, 1);
        Trace.Assert(c.Built >= 1, "the won job gets built and handed over");

        var high = new Career(2);
        high.PlaceBid(high.Offers[0], 1.2, Quality.Standard);
        Run(high, 8);
        Trace.Assert(high.Plots.Any(p => p.Owner == PlotOwner.Rival) && high.Built == 0 && high.Sites[0].Job == null, "a greedy bid loses to rivals");

        var cheap = new Construction { Quality = Quality.Cheap };
        var premium = new Construction { Quality = Quality.Premium };
        Trace.Assert(cheap.TotalCost < 128_000 && premium.TotalCost > 128_000, "materials change the cost");

        var broke = new Career(5);
        broke.Bank.Money = -CreditLimit + 2 * broke.DailyWages;
        Run(broke, 5);
        Trace.Assert(broke.Bankrupt, "wages past the credit limit end in bankruptcy");

        var sandbox = new Career(4);
        sandbox.StartSandbox();
        Run(sandbox, 30);
        Trace.Assert(!sandbox.Bankrupt && sandbox.Money == 1_000_000, "sandbox has no wages");
        for (int i = 0; i < 6000 && !sandbox.Finished; i++) sandbox.Tick(0.1, _ => true);
        Trace.Assert(sandbox.Finished && sandbox.RivalBuilt == 68, "the city finishes once every plot is built");
        Trace.Assert(sandbox.RivalValue.Values.Sum() > 68 * 120_000L && sandbox.BuiltValue == 0 && !sandbox.Won, "rivals score the value of what they build");

        var rising = new Career(6) { Built = 1, Reputation = 50 };
        rising.Tick(0.01, _ => true);
        Trace.Assert(rising.Open[1] && !rising.Open[2], "Market Street opens with the first building; Oak Avenue needs more");

        var two = new Career(7);
        int wages = two.DailyWages;
        Trace.Assert(two.AddTeam() && two.Sites.Count == 2 && two.Money == StartMoney - TeamCost && two.DailyWages == wages + ForemanWage, "a second team costs money and a foreman");
        two.Assign(two.Staff[0], 1);
        two.Assign(two.Staff[1], 1);
        Trace.Assert(two.CanBid && two.WorkRate(two.Sites[1]) > 0 && two.WorkRate(two.Sites[0]) < 0.975, "each team works at its own members' pace");
        foreach (var x in two.Offers.ToList()) two.PlaceBid(x, 0.8, Quality.Standard); // below any rival bid: these must be won
        Run(two, 7);
        Trace.Assert(two.Sites.Count(s => s.Job != null) == 2, "two teams build two buildings at once");
    }
}
