using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

// One game in the city: districts, money, reputation, the crew, tenders, rival builders, the current job and events.
// Pure state like Construction, so a multiplayer host can own it later.
public enum PlotOwner { Empty, Old, Player, Rival }

// A street of plots. Richer districts pay more but open only once the company has proved itself.
public record District(string Name, float Z, float[] Xs, int[] Old, double Budget, int OpensAtBuilt, int OpensAtRep);

public class Plot
{
    public float X, Z;
    public int District, Number;
    public PlotOwner Owner;
    public bool Complete;           // a finished house stands here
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

    public bool Present(double day) => day >= AwayUntil;
    public double Output => (0.6 + 0.15 * Skill) * (Mood < 30 ? 0.7 : 1); // a skill-3 worker in a fair mood = 1.05
}

public record Offer(int Plot, string Client, int Budget, int Days, double Closes); // a tender: bids close on `Closes`
public record Bid(Offer Offer, int Price, Quality Quality);
public record Contract(Construction Job, int Plot, double Due);                       // won, waiting for the crew
public record Handover(Construction Job, double Days, int DaysLate, int Penalty, int Reputation, int Bonus);
public record Choice(string Label, System.Action Pick);
public record Decision(string Title, string Text, Choice[] Choices);

public class Career
{
    public const int CreditLimit = 50_000;   // the bank covers this much below zero, no more
    public const double LatePenalty = 0.03;  // share of the price lost per day late
    public const double RivalPace = 1.25;    // rivals take this much longer than the planned schedule
    public const int MaxOffers = 3, MaxBacklog = 2, MaxStaff = 8, MarketSize = 3;
    public const double OvertimeSpeed = 1.4, OvertimePay = 1.5;
    public const string City = "Millbrook";
    public static readonly District[] Districts =
    {
        new("Linden Street", 0, new float[] { -60, -40, -20, 0, 20, 40, 60 }, new[] { 1, 5 }, 1.0, 0, 0),
        new("Oak Avenue", -70, new float[] { -60, -40, -20, 0, 20, 40, 60 }, new[] { 3 }, 1.3, 2, 55),
        new("Harbor Heights", -140, new float[] { -50, -30, -10, 10, 30, 50 }, new[] { 0, 5 }, 1.65, 5, 65),
    };
    public static readonly double[] BidSteps = { 0.9, 1.0, 1.1, 1.2 }; // share of the client's budget
    public static readonly string[] Rivals = { "Ironclad Construction", "Hartley & Sons" };
    static readonly string[] Clients = { "The Novak family", "Mr and Mrs Okafor", "Dr Lindqvist", "The Brennans", "Ms Haddad", "The Moreau family", "Mr Petrov", "The Kowalskis", "Mrs Achebe", "The Fischers" };
    static readonly string[] Names = { "Marco", "Jana", "Tobias", "Aylin", "Pete", "Sven", "Lena", "Kofi", "Ines", "Dmitri", "Rosa", "Hank", "Mira", "Jonas", "Femi", "Olga", "Ravi", "Greta", "Bo", "Nadia" };
    static readonly double[] DefectChance = { 0.45, 0.12, 0.04 };

    public const int StartMoney = 100_000;
    public readonly Account Bank = new() { Money = StartMoney };
    public bool Sandbox;
    public double Day;
    public int Reputation = 50;      // 0-100; it counts like a discount on your bids
    public readonly Plot[] Plots;
    public readonly List<Offer> Offers = new();
    public readonly List<Bid> Bids = new();
    public readonly List<Employee> Staff = new(), Market = new();
    public bool Overtime;
    public Construction Job;         // won and not handed over yet, or null
    public int JobPlot = -1;
    public double JobDue, JobSigned;
    public readonly List<Contract> Backlog = new();
    public int Built;
    public readonly Dictionary<string, int> RivalHouses = Rivals.ToDictionary(r => r, _ => 0);
    public readonly bool[] Open = new bool[Districts.Length];
    public bool Bankrupt, Finished;
    public Decision Pending;         // an event waiting for the player; game time stops until it is decided
    public Handover LastHandover;    // set at each handover; the UI clears it after showing it
    public readonly List<(string Title, string Detail, bool Alert)> Events = new();

    readonly System.Random _rng;
    double _nextOffer, _nextRivalGrab = 4, _dayDone, _stallUntil, _handoverAt = -1;
    bool _inspected;
    int _seenPhase;
    bool _seenPaid;
    string _seenBlocked;

    public int Money => Bank.Money;
    public int FreePlots => Plots.Count(p => p.Owner == PlotOwner.Empty);
    public string Address(int plot) => $"{Districts[Plots[plot].District].Name} {Plots[plot].Number}";
    public int RivalBuilt => RivalHouses.Values.Sum();
    public int BestRival => RivalHouses.Values.Max();
    public bool Won => Built > BestRival && Reputation >= WinReputation; // more houses than any single rival, and a good name
    public const int WinReputation = 50;
    public int Commitments => (Job != null ? 1 : 0) + Backlog.Count + Bids.Count;
    public bool CanBid => Commitments < 1 + MaxBacklog;
    public bool Stalled => Day < _stallUntil;
    public int DailyWages => Sandbox ? 0 : (int)(Staff.Sum(e => e.Wage) * (Overtime ? OvertimePay : 1));
    public double WorkRate => Staff.Where(e => e.Present(Day)).Sum(e => e.Output) / 4 * (Overtime ? OvertimeSpeed : 1);
    public Bid BidFor(int plot) => Bids.FirstOrDefault(b => b.Offer.Plot == plot);
    public static readonly double PlannedDays = Construction.HousePhases.Sum(p => p.Days);

    public Career(int seed)
    {
        _rng = new System.Random(seed);
        Plots = Districts.SelectMany((d, di) => d.Xs.Select((x, i) => new Plot
        {
            X = x, Z = d.Z, District = di, Number = i * 2 + 1,
            Owner = d.Old.Contains(i) ? PlotOwner.Old : PlotOwner.Empty, Complete = d.Old.Contains(i),
        })).ToArray();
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

    // Advance the game by `days`. canWork is false while the site waits for machines or deliveries.
    public void Tick(double days, bool canWork)
    {
        if (Bankrupt || Finished || Pending != null) return;
        Day += days;
        for (; _dayDone + 1 <= Day; _dayDone++) NewDay();
        if (!Sandbox && Bank.Money < -CreditLimit)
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
            _nextOffer = Day + 1 + _rng.NextDouble() * 1.5;
        }
        if (Day >= _nextRivalGrab) // meanwhile rivals build in the districts still closed to you
        {
            var closed = Enumerable.Range(0, Plots.Length).Where(i => Plots[i].Owner == PlotOwner.Empty && !Open[Plots[i].District]).ToList();
            if (closed.Count > 0)
            {
                int plot = closed[_rng.Next(closed.Count)];
                GiveToRival(plot, Rivals[_rng.Next(Rivals.Length)]);
                Post($"{Plots[plot].Rival} builds in {Districts[Plots[plot].District].Name}", $"{Address(plot)}. Open that district to compete there.");
            }
            _nextRivalGrab = Day + 5 + _rng.NextDouble() * 3;
        }
        foreach (var p in Plots.Where(p => p.Owner == PlotOwner.Rival && !p.Complete))
            if (Construction.StageAt(Day - p.RivalStart, RivalPace).phase >= Construction.HousePhases.Length)
            {
                p.Complete = true;
                RivalHouses[p.Rival]++;
            }

        if (Job != null)
        {
            if (canWork && !Stalled && !Job.Done) Job.Advance(days * WorkRate);
            WatchJob();
            if (Job.Done && !_inspected) Inspect();
            else if (Job.Done && _handoverAt >= 0 && Day >= _handoverAt) HandOver();
        }

        if (Job == null && Bids.Count == 0 && Plots.All(p => p.Complete))
        {
            Finished = true;
            Post($"{City} is built up", $"You built {Built}, the best rival {BestRival}.");
        }
    }

    // Once a day: wages, moods, the job market, and maybe an event on site.
    void NewDay()
    {
        Bank.Money -= DailyWages;
        bool working = Job != null && !Job.Done;
        foreach (var e in Staff.ToList())
        {
            e.Mood = System.Math.Clamp(e.Mood + (Overtime ? -7 : working ? 2 : 5), 0, 100);
            if (e.Mood < 15)
            {
                Staff.Remove(e);
                Post($"{e.Name} quit", "Too much overtime and too little thanks.", true);
            }
        }
        if ((int)_dayDone % 3 == 2) RefreshMarket();
        if (working && Pending == null && !Stalled && _rng.NextDouble() < (Overtime ? 0.22 : 0.15)) RandomEvent();
        else if (Pending == null && Staff.FirstOrDefault(e => e.Mood < 35) is { } sad && _rng.NextDouble() < 0.25) RaiseRequest(sad);
    }

    // ---------- tenders ----------

    // A client in a district open to you puts a house out to tender.
    void NewOffer()
    {
        var free = Enumerable.Range(0, Plots.Length)
            .Where(i => Plots[i].Owner == PlotOwner.Empty && Open[Plots[i].District] && Offers.All(o => o.Plot != i)).ToList();
        if (free.Count == 0 || Offers.Count >= MaxOffers) return;
        int plot = free[_rng.Next(free.Count)];
        var district = Districts[Plots[plot].District];
        int budget = (int)((165_000 + _rng.Next(40_000)) * district.Budget) / 1000 * 1000;
        int days = 13 + _rng.Next(22);
        var o = new Offer(plot, Clients[_rng.Next(Clients.Length)], budget, days, Day + 3 + _rng.NextDouble() * 3);
        Offers.Add(o);
        Post("New tender", $"{o.Client}, {Address(plot)}: budget ${budget:N0}");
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
    public const double RivalLow = 0.88, RivalHigh = 1.2;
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
        GiveToRival(o.Plot, rival);
        Post(bid != null ? $"Lost {Address(o.Plot)}" : $"{rival} took {Address(o.Plot)}",
            bid != null ? $"{rival} won with ${rivalBid:N0}. You bid ${bid.Price:N0}." : $"{o.Client} went with a rival.", bid != null);
    }

    public void ForceWin(Offer o) => Win(new Bid(o, o.Budget, Quality.Standard)); // dev screenshots only

    void GiveToRival(int plot, string rival)
    {
        Plots[plot].Owner = PlotOwner.Rival;
        Plots[plot].RivalStart = Day;
        Plots[plot].Rival = rival;
    }

    void Win(Bid b)
    {
        var o = b.Offer;
        Plots[o.Plot].Owner = PlotOwner.Player;
        var job = new Construction { Bank = Bank, Price = b.Price, Client = o.Client, Address = Address(o.Plot), Quality = b.Quality, Credit = CreditLimit };
        job.Accept();
        var contract = new Contract(job, o.Plot, System.Math.Ceiling(Day + o.Days)); // due at the end of that day
        Post($"Won {Address(o.Plot)}", $"${b.Price:N0}, {Construction.QualityNames[(int)b.Quality].ToLower()} materials. ${job.Upfront:N0} received"
            + (Job != null ? ". It starts after the current job." : "."));
        if (Job == null) Start(contract);
        else Backlog.Add(contract);
    }

    void Start(Contract c)
    {
        Job = c.Job;
        JobPlot = c.Plot;
        JobSigned = Day;
        JobDue = c.Due;
        _inspected = false;
        _handoverAt = -1;
        _stallUntil = 0;
        _seenPhase = 0;
        _seenPaid = false;
        _seenBlocked = null;
    }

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

    void Stall(double days) => _stallUntil = System.Math.Max(_stallUntil, Day) + days;

    void RandomEvent()
    {
        int phase = Job.PhaseIndex;
        int roll = _rng.Next(3);
        if (roll == 0 && phase is 0 or 1 or 3)
            Ask("Heavy rain", "A storm is coming. Rain will stop work for two days.",
                new Choice("Wait it out (2 days lost)", () => Stall(2)),
                new Choice("Tarps and pumps (−$6,000, half a day lost)", () => { Bank.Money -= 6_000; Stall(0.5); }));
        else if (roll == 1 && phase is 2 or 3)
        {
            string what = phase == 2 ? "bricks" : "roof tiles";
            Ask("Supplier delay", $"The next load of {what} will come three days late.",
                new Choice("Wait (3 days lost)", () => Stall(3)),
                new Choice("Buy from another supplier (−$9,000)", () => Bank.Money -= 9_000));
        }
        else if (Staff.Count > 0)
        {
            var hurt = Staff[_rng.Next(Staff.Count)];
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

    // The client's inspection when the house is done. Cheap materials and a weak crew find more defects.
    void Inspect()
    {
        _inspected = true;
        double avgSkill = Staff.Count > 0 ? Staff.Average(e => e.Skill) : 1;
        double chance = DefectChance[(int)Job.Quality] + (avgSkill < 2.5 ? 0.1 : 0);
        if (_rng.NextDouble() >= chance) { _handoverAt = Day; return; }
        Ask("Inspection found defects", $"{Job.Client} found cracks and a leaking window at {Job.Address}.",
            new Choice("Fix it properly (−$8,000, 2 days)", () => { Bank.Money -= 8_000; _handoverAt = Day + 2; }),
            new Choice("Patch it quickly (−$2,000, reputation −10)", () => { Bank.Money -= 2_000; Reputation = System.Math.Max(0, Reputation - 10); _handoverAt = Day; }));
    }

    void WatchJob()
    {
        for (; _seenPhase < Job.PhaseIndex; _seenPhase++) { Post($"{Construction.HousePhases[_seenPhase].Name} finished"); _seenPaid = false; }
        if (!Job.Done && Job.PhasePaid && !_seenPaid) { _seenPaid = true; Post($"{Job.Current.Name} started", $"${Job.CurrentCost:N0} paid"); }
        if (Job.Blocked != _seenBlocked)
        {
            _seenBlocked = Job.Blocked;
            if (_seenBlocked != null) Post("Work stopped", _seenBlocked, true);
        }
    }

    void HandOver()
    {
        int late = System.Math.Max(0, (int)System.Math.Ceiling(Day - JobDue - 0.01));
        int penalty = (int)(Job.Price * System.Math.Min(LatePenalty * late, 0.3));
        int bonus = Job.Quality == Quality.Premium && late == 0 ? Job.Price / 20 : 0;
        int rep = (late == 0 ? 10 : -System.Math.Min(5 * late, 25)) + (Job.Quality == Quality.Premium ? 5 : 0);
        Bank.Money += bonus - penalty;
        Reputation = System.Math.Clamp(Reputation + rep, 0, 100);
        Plots[JobPlot].Complete = true;
        Built++;
        LastHandover = new Handover(Job, Day - JobSigned, late, penalty, rep, bonus);
        Post("House handed over", late == 0 ? $"${Job.Price - Job.Upfront + bonus:N0} received, on time" : $"{late} {(late == 1 ? "day" : "days")} late: −${penalty:N0}", late > 0);
        Job = null;
        JobPlot = -1;
        if (Backlog.Count > 0)
        {
            Start(Backlog[0]);
            Backlog.RemoveAt(0);
            Post("Next job started", JobDue >= Day ? $"{Job.Address}, due in {JobDue - Day:0} days" : $"{Job.Address}, already {Day - JobDue:0} days late", JobDue - Day < 12);
        }
    }

    void Post(string title, string detail = null, bool alert = false) => Events.Add((title, detail, alert));

    // The day the crew would be free for a new job, at the crew's current pace.
    public double FreeOn()
    {
        double rate = System.Math.Max(WorkRate, 0.1);
        double left = Job == null ? 0 : (Construction.HousePhases.Skip(Job.PhaseIndex).Sum(p => p.Days) - Job.PhaseDays) / rate;
        return Day + left + (Backlog.Count + Bids.Count) * PlannedDays / rate;
    }

    // ---------- checks ----------

    // Dev balance check: simple players for every tender. Run with "-- --balance".
    public static string Balance(int games, double share, Quality quality, bool careful)
    {
        int wins = 0, bankrupt = 0, late = 0, handovers = 0;
        long money = 0;
        for (int seed = 0; seed < games; seed++)
        {
            var c = new Career(seed);
            for (int i = 0; i < 25_000 && !c.Finished && !c.Bankrupt; i++) // at most 250 days
            {
                if (c.Pending != null) c.Decide(c.Money > 30_000 ? 1 : 0); // pay to save time when there is money
                if (careful && c.Staff.Count < 6 && c.Money > 40_000 && c.Market.OrderByDescending(e => e.Skill).FirstOrDefault(e => e.Skill >= 3) is { } good) c.Hire(good);
                foreach (var o in c.Offers.ToList())
                    if (!careful || c.FreeOn() + PlannedDays / System.Math.Max(c.WorkRate, 0.1) + 1 <= c.Day + o.Days) c.PlaceBid(o, share, quality);
                c.Tick(0.01, true);
                if (c.LastHandover != null) { handovers++; if (c.LastHandover.DaysLate > 0) late++; c.LastHandover = null; }
            }
            if (c.Bankrupt) bankrupt++;
            else if (c.Won) wins++;
            money += c.Money;
        }
        return $"{games} games: {wins} won, {bankrupt} bankrupt, {games - wins - bankrupt} lost; {late}/{handovers} late; average bank ${money / games:N0}";
    }

    static void Run(Career c, double days, int choice = 0)
    {
        for (double t = 0; t < days; t += 0.01)
        {
            if (c.Pending != null) c.Decide(choice);
            c.Tick(0.01, true);
        }
    }

    public static void SelfCheck()
    {
        var c = new Career(1);
        Trace.Assert(c.Offers.Count == 2 && c.FreePlots == 15 && c.Staff.Count == 4 && c.Open.Count(o => o) == 1, "two tenders, fifteen free plots, four workers, one open district at the start");
        Trace.Assert(c.Offers.All(o => c.Plots[o.Plot].District == 0), "tenders only come from open districts");
        Trace.Assert(c.DailyWages > 900 && c.DailyWages < 1_500 && System.Math.Abs(c.WorkRate - 0.975) < 0.01, "a fair starting crew");
        var o = c.Offers[0];
        Trace.Assert(c.PlaceBid(o, 0.9, Quality.Standard) && !c.PlaceBid(o, 1.0, Quality.Standard), "one bid per tender");
        Run(c, o.Closes - c.Day + 0.05);
        Trace.Assert(c.Job != null && c.Job.Price == (int)(o.Budget * 0.9 / 1000) * 1000, "a low bid with a fair name wins");

        c.Overtime = true;
        Trace.Assert(System.Math.Abs(c.WorkRate - 0.975 * OvertimeSpeed) < 0.01, "overtime speeds the crew up");
        c.Overtime = false;

        var f = c.Staff[0];
        int before = c.Money;
        c.Fire(f);
        Trace.Assert(c.Staff.Count == 3 && c.Money == before - 3 * f.Wage, "firing costs three days' wages");
        var hire = c.Market[0];
        Trace.Assert(c.Hire(hire) && c.Staff.Contains(hire) && !c.Market.Contains(hire), "hiring moves a person onto the crew");

        c.Pending = new Decision("Test", "", new[] { new Choice("ok", () => { }) });
        double day = c.Day;
        c.Tick(1, true);
        Trace.Assert(c.Day == day, "time stops while a decision waits");
        c.Decide(0);
        Run(c, 30, 1);
        Trace.Assert(c.Built >= 1, "the won job gets built and handed over");

        var high = new Career(2);
        high.PlaceBid(high.Offers[0], 1.2, Quality.Standard);
        Run(high, 8);
        Trace.Assert(high.Plots.Any(p => p.Owner == PlotOwner.Rival) && high.Built == 0 && high.Job == null, "a greedy bid loses to rivals");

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
        for (int i = 0; i < 1000 && !sandbox.Finished; i++) sandbox.Tick(0.1, true);
        Trace.Assert(sandbox.Finished && sandbox.RivalBuilt == 15, "the city finishes once every plot is built");

        var rising = new Career(6) { Built = 2, Reputation = 55 };
        rising.Tick(0.01, true);
        Trace.Assert(rising.Open[1] && !rising.Open[2], "Oak Avenue opens at two houses and reputation 55");
    }
}
