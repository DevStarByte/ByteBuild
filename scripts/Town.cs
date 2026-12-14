using System.Collections.Generic;
using System.Linq;

// The shared town: the clock, the plots, the tenders, the AI rivals and every company building here.
// A single-player game has one company; in multiplayer the host runs the town with up to four.
public class Town
{
    public readonly List<Career> Companies = new();
    public double Day;
    public readonly Plot[] Plots;
    public readonly List<Offer> Offers = new();
    public readonly Dictionary<string, long> RivalValue = Career.Rivals.ToDictionary(r => r, _ => 0L);
    public readonly Dictionary<string, int> RivalHouses = Career.Rivals.ToDictionary(r => r, _ => 0);
    public bool Finished;
    public bool Online; // multiplayer host: companies also keep what they post for players on other machines
    internal readonly System.Random Rng;
    internal double DayDone, NextOffer, NextRivalGrab = 4;
    internal int NextId = 1; // employee ids: commands from other machines name people by id

    public Town(int seed)
    {
        Rng = new System.Random(seed);
        // The town starts empty: every building in it is still to be built, by a company or a rival.
        Plots = Career.Districts.SelectMany((d, di) => d.Xs.Select((x, i) => new Plot { X = x, Z = d.Z, District = di, Number = i * 2 + 1 })
            .Concat(d.Xs.Select((x, i) => new Plot { X = x, Z = d.Z + Plot.AcrossOffset, District = di, Number = i * 2 + 2, Across = true }))).ToArray();
        var layout = new System.Random(seed ^ 0x5eed); // its own sequence: the town's shape doesn't shift the rest of the game
        foreach (var p in Plots)
        {
            p.X += (float)(layout.NextDouble() * 4 - 2);
            p.Setback = (float)(layout.NextDouble() * 3);
        }
    }

    // Once every company is in: the first tenders.
    public void Begin()
    {
        NewOffer();
        NewOffer();
        NextOffer = 1.5;
    }

    public IEnumerable<Career> Active => Companies.Where(c => !c.Bankrupt);
    public bool OpenToAny(int district) => Active.Any(c => c.Open[district]);
    public Career Deciding => Companies.FirstOrDefault(c => c.Pending != null); // the whole town waits for an answer

    // Advance the town by `days`. canWork says whether a company's site may work (false while it waits for machines or deliveries).
    public void Tick(double days, System.Func<Career, Site, bool> canWork)
    {
        if (Finished || Deciding != null || !Active.Any()) return;
        Day += days;
        for (; DayDone + 1 <= Day; DayDone++)
            foreach (var c in Active.ToList()) c.NewDay((int)DayDone);
        foreach (var c in Active.ToList()) c.CheckBank();
        if (!Active.Any()) return;
        foreach (var c in Active) c.OpenDistricts();

        foreach (var o in Offers.Where(o => Day >= o.Closes).ToList()) CloseTender(o);
        if (Day >= NextOffer)
        {
            NewOffer();
            NextOffer = Day + (1 + Rng.NextDouble() * 1.5) / System.Math.Sqrt(Enumerable.Range(0, Career.Districts.Length).Count(OpenToAny)); // more open districts, more clients
        }
        if (Day >= NextRivalGrab) // meanwhile rivals build in the districts still closed to every company
        {
            var closed = Enumerable.Range(0, Plots.Length).Where(i => Plots[i].Owner == PlotOwner.Empty && !OpenToAny(Plots[i].District)).ToList();
            if (closed.Count > 0)
            {
                int plot = closed[Rng.Next(closed.Count)];
                GiveToRival(plot, Career.Rivals[Rng.Next(Career.Rivals.Length)], PickType(plot));
                Post($"{Plots[plot].Rival} builds in {Career.Districts[Plots[plot].District].Name}", $"{Address(plot)}. Open that district to compete there.");
            }
            NextRivalGrab = Day + 5 + Rng.NextDouble() * 4;
        }
        foreach (var p in Plots.Where(p => p.Owner == PlotOwner.Rival && !p.Complete))
            if (Construction.StageAt(Day - p.RivalStart, Career.RivalPace, BuildingType.All[p.Type].Phases).phase >= Construction.HousePhases.Length)
            {
                p.Complete = true;
                RivalHouses[p.Rival]++;
                RivalValue[p.Rival] += (long)(BuildingType.All[p.Type].Budget * Career.Districts[p.District].Budget);
            }

        foreach (var c in Active) c.Work(days, s => canWork(c, s));

        if (Plots.All(p => p.Complete))
        {
            Finished = true;
            foreach (var c in Companies) c.Post($"{Career.City} is built up", $"You built {Career.Short(c.BuiltValue)}, the best rival {Career.Short(c.BestRivalValue)}.");
        }
    }

    public string Address(int plot) => $"{Career.Districts[Plots[plot].District].Name} {Plots[plot].Number}";

    // To every company still in the game; with a district, only to those it is open to.
    void Post(string title, string detail, int district = -1)
    {
        foreach (var c in Active)
            if (district < 0 || c.Open[district]) c.Post(title, detail);
    }

    // ---------- tenders ----------

    // A client in a district open to some company puts a building out to tender.
    void NewOffer()
    {
        var free = Enumerable.Range(0, Plots.Length)
            .Where(i => Plots[i].Owner == PlotOwner.Empty && OpenToAny(Plots[i].District) && Offers.All(o => o.Plot != i)).ToList();
        if (free.Count == 0 || Offers.Count >= Career.MaxOffers) return;
        int plot = free[Rng.Next(free.Count)];
        var district = Career.Districts[Plots[plot].District];
        int type = PickType(plot);
        var kind = BuildingType.All[type];
        int budget = (int)(kind.Budget * (0.9 + Rng.NextDouble() * 0.2) * district.Budget) / 1000 * 1000;
        int days = (int)System.Math.Round(kind.PlannedDays + 1 + Rng.Next((int)(kind.PlannedDays * 1.8))); // from tight to roomy
        string client = kind.Kind == Kind.Park ? $"the Town of {Career.City}" : Career.Clients[Rng.Next(Career.Clients.Length)]; // parks are public works
        var o = new Offer(plot, client, budget, days, Day + 3 + Rng.NextDouble() * 3, type);
        Offers.Add(o);
        Post("New tender", $"{kind.Name} for {o.Client}, {Address(plot)}: budget ${budget:N0}", Plots[plot].District);
    }

    // The best bid wins: the lowest price after each company's reputation, if it beats the AI rival's.
    void CloseTender(Offer o)
    {
        Offers.Remove(o);
        if (Plots[o.Plot].Owner != PlotOwner.Empty) return;
        int rivalBid = (int)(o.Budget * (Career.RivalLow + Rng.NextDouble() * (Career.RivalHigh - Career.RivalLow)) / 1000) * 1000;
        string rival = Career.Rivals[Rng.Next(Career.Rivals.Length)];
        var bids = Active.Select(c => (c, bid: c.BidFor(o.Plot))).Where(x => x.bid != null).ToList();
        foreach (var (c, bid) in bids) c.Bids.Remove(bid);
        var best = bids.OrderBy(x => x.c.Effective(x.bid.Price)).FirstOrDefault();
        if (best.bid != null && best.c.Effective(best.bid.Price) <= rivalBid)
        {
            best.c.Win(best.bid);
            foreach (var (c, bid) in bids.Where(x => x.c != best.c))
                c.Post($"Lost {Address(o.Plot)}", $"{best.c.Company.Name} won the tender. You bid ${bid.Price:N0}.", true);
            return;
        }
        GiveToRival(o.Plot, rival, o.Type);
        foreach (var c in Active.Where(c => c.Open[Plots[o.Plot].District]))
        {
            var bid = bids.FirstOrDefault(x => x.c == c).bid;
            c.Post(bid != null ? $"Lost {Address(o.Plot)}" : $"{rival} took {Address(o.Plot)}",
                bid != null ? $"{rival} won with ${rivalBid:N0}. You bid ${bid.Price:N0}." : $"{o.Client} went with a rival.", bid != null);
        }
    }

    internal int PickType(int plot)
    {
        var types = Career.Districts[Plots[plot].District].Types;
        return types[Rng.Next(types.Length)];
    }

    internal void GiveToRival(int plot, string rival, int type)
    {
        Plots[plot].Type = type;
        Plots[plot].Owner = PlotOwner.Rival;
        Plots[plot].Company = -1;
        Plots[plot].RivalStart = Day;
        Plots[plot].Rival = rival;
    }

    // ---------- saving and multiplayer updates ----------

    public SaveGame Save() => new()
    {
        Day = Day, NextOffer = NextOffer, NextRivalGrab = NextRivalGrab, DayDone = DayDone, NextId = NextId, Finished = Finished,
        RivalHouses = new Dictionary<string, int>(RivalHouses), RivalValue = new Dictionary<string, long>(RivalValue),
        Plots = Plots.ToList(), Offers = Offers.ToList(),
        Companies = Companies.Select(c => new SaveGame.CompanyData
        {
            Name = c.Company.Name, Shape = c.Company.Shape, Color = c.Company.Color, Mark = c.Company.Mark,
            Money = c.Bank.Money, Credit = c.Bank.Credit, Reputation = c.Reputation, Built = c.Built, BuiltValue = c.BuiltValue,
            Sandbox = c.Sandbox, Overtime = c.Overtime, Bankrupt = c.Bankrupt, Open = (bool[])c.Open.Clone(),
            Bids = c.Bids.Select(b => new SaveGame.BidData(b.Offer.Plot, b.Price, b.Quality)).ToList(),
            Staff = c.Staff.ToList(), Market = c.Market.ToList(),
            Sites = c.Sites.Select(s => new SaveGame.SiteData(s.Team, SaveGame.Pack(s.Job), s.Plot, s.Due, s.Signed, s.StallUntil, s.HandoverAt, s.Inspected)).ToList(),
            Backlog = c.Backlog.Select(x => new SaveGame.ContractData(SaveGame.Pack(x.Job), x.Plot, x.Due)).ToList(),
        }).ToList(),
    };

    // Takes over a saved or sent state, in place: a joined player's menus and 3D rigs keep their objects.
    // The town must already have one company per saved company.
    public void Apply(SaveGame g)
    {
        Day = g.Day;
        NextOffer = g.NextOffer;
        NextRivalGrab = g.NextRivalGrab;
        DayDone = g.DayDone;
        NextId = System.Math.Max(NextId, g.NextId);
        Finished = g.Finished;
        foreach (var (k, v) in g.RivalHouses) RivalHouses[k] = v;
        foreach (var (k, v) in g.RivalValue) RivalValue[k] = v;
        for (int i = 0; i < Plots.Length && i < g.Plots.Count; i++) Plots[i] = g.Plots[i];
        Offers.Clear();
        Offers.AddRange(g.Offers);
        for (int ci = 0; ci < Companies.Count && ci < g.Companies.Count; ci++)
        {
            var c = Companies[ci];
            var d = g.Companies[ci];
            c.Company.Name = d.Name;
            c.Company.Shape = d.Shape;
            c.Company.Color = d.Color;
            c.Company.Mark = d.Mark;
            c.Bank.Money = d.Money;
            c.Bank.Credit = d.Credit;
            c.Reputation = d.Reputation;
            c.Built = d.Built;
            c.BuiltValue = d.BuiltValue;
            c.Sandbox = d.Sandbox;
            c.SetOvertime(d.Overtime);
            c.Bankrupt = d.Bankrupt;
            for (int i = 0; i < c.Open.Length && i < d.Open.Length; i++) c.Open[i] = d.Open[i];
            c.Bids.Clear();
            foreach (var b in d.Bids)
                if (Offers.FirstOrDefault(o => o.Plot == b.Plot) is { } offer) c.Bids.Add(new Bid(offer, b.Price, b.Quality));
            c.Staff.Clear();
            c.Staff.AddRange(d.Staff);
            c.Market.Clear();
            c.Market.AddRange(d.Market);
            for (int i = 0; i < d.Sites.Count; i++)
            {
                var s = d.Sites[i];
                if (i == c.Sites.Count) c.Sites.Add(new Site());
                var site = c.Sites[i];
                var job = site.Job;
                if (s.Job != null && job != null && job.Address == s.Job.Address && job.Price == s.Job.Price) // the same job, further on
                {
                    job.PhaseIndex = s.Job.PhaseIndex;
                    job.PhaseDays = s.Job.PhaseDays;
                    job.PhasePaid = s.Job.PhasePaid;
                }
                else
                {
                    site.Job = SaveGame.Unpack(s.Job, c.Bank);
                    site.SeenPhase = s.Job?.PhaseIndex ?? 0; // don't announce old news again
                    site.SeenPaid = s.Job?.PhasePaid ?? false;
                }
                site.Team = s.Team;
                site.Plot = s.Plot;
                site.Due = s.Due;
                site.Signed = s.Signed;
                site.StallUntil = s.StallUntil;
                site.HandoverAt = s.HandoverAt;
                site.Inspected = s.Inspected;
            }
            c.Sites.RemoveRange(d.Sites.Count, c.Sites.Count - d.Sites.Count);
            c.Backlog.Clear();
            c.Backlog.AddRange(d.Backlog.Select(x => new Contract(SaveGame.Unpack(x.Job, c.Bank), x.Plot, x.Due)));
        }
    }

    // Two companies bid on the same tender: the better bid wins, the other company hears who beat it.
    public static void SelfCheck()
    {
        var town = new Town(11);
        var a = new Career(town) { Company = new Company { Name = "Alpha Build" } };
        var b = new Career(town) { Company = new Company { Name = "Beta Works" } };
        town.Begin();
        var o = town.Offers[0];
        System.Diagnostics.Trace.Assert(a.PlaceBid(o, 0.9, Quality.Standard) && b.PlaceBid(o, 0.8, Quality.Standard), "both companies may bid on one tender");
        for (int i = 0; i < 1000 && town.Offers.Contains(o); i++) town.Tick(0.01, (_, _) => true);
        System.Diagnostics.Trace.Assert(b.Sites[0].Job != null && a.Sites[0].Job == null && town.Plots[o.Plot].Company == 1, "the lower bid wins");
        System.Diagnostics.Trace.Assert(a.Events.Any(e => e.Title.StartsWith("Lost") && e.Detail.Contains("Beta Works")), "the loser hears who won");
        System.Diagnostics.Trace.Assert(b.BestRivalValue == 0 && a.Staff.Select(e => e.Id).Intersect(b.Staff.Select(e => e.Id)).Count() == 0, "every person has their own id");

        // Actions from another machine are checked like clicks.
        var next = town.Offers.First(x => x != o && a.Open[town.Plots[x.Plot].District]);
        a.Do("bid", new[] { next.Plot, 0.01, 0 });
        System.Diagnostics.Trace.Assert(a.BidFor(next.Plot) == null, "a bid below the offered steps is refused");
        a.Do("bid", new[] { next.Plot, 0.9, 1 });
        System.Diagnostics.Trace.Assert(a.BidFor(next.Plot)?.Price == (int)(next.Budget * 0.9 / 1000) * 1000, "a fair bid from another machine is placed");
        a.Do("hire", new double[] { -5 });
        a.Do("fire", new double[] { b.Staff[0].Id });
        System.Diagnostics.Trace.Assert(a.Staff.Count == 4 && b.Staff.Count == 4, "unknown people and other companies' people are left alone");
        a.Pending = new Decision("Test", "", new[] { new Choice("ok", () => { }) });
        a.Asked = 7;
        a.Do("decide", new double[] { 0, 6 });
        System.Diagnostics.Trace.Assert(a.Pending != null, "a late answer to an earlier question is ignored");
        a.Do("decide", new double[] { 0, 7 });
        System.Diagnostics.Trace.Assert(a.Pending == null, "the answer to this question counts");

        b.Bank.Money = -b.Bank.Credit - 1;
        town.Tick(0.01, (_, _) => true);
        System.Diagnostics.Trace.Assert(b.Bankrupt && b.Sites[0].Job == null && town.Plots[o.Plot].Owner == PlotOwner.Rival && !a.Bankrupt, "a bankrupt company's site goes to a rival, the others play on");
    }
}
