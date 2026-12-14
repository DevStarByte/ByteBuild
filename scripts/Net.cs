using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Godot;

// Multiplayer, on the same network or over the internet. One player hosts: their game runs the town and sends it
// to the others a few times a second; joined players send what they click. Players on the same team run one
// company together, teams compete for the town. Lives under the root, so it survives the reload that starts the game.
public partial class Net : Node
{
    public const int Port = 24680, MaxPlayers = 4, Teams = 4;
    const double SendEvery = 0.25; // seconds between updates to the joined players

    public class Player
    {
        public long Peer;
        public string Name;
        public int Shape, Color, Mark, Team;
    }

    public static Net I { get; private set; }
    public static bool Online => I?.Started == true; // a multiplayer game is running
    public static bool IsHost => I?.Host == true;

    public List<Player> Players = new();
    public bool Host, Started, Sandbox;
    public int Seed, Speed = 1;
    public string Code, InternetCode; // lobby codes for the same network and, if the router opens the port, the internet
    public string VpnCode;            // lobby code for players on the same Tailscale (or ZeroTier) network, when this computer is on one
    public string InviteCode;         // for friends on other networks: they answer with a reply code (see Punch)
    public string ReplyCode;          // a joining player's answer to an invite code, for the host to paste
    public string Status;             // a line for the lobby board: connecting, errors
    public System.Action Changed;     // the lobby changed
    public System.Action Lost;        // the host went away during the game
    public Town Town;
    public Career Mine;               // the company this player runs

    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    double _sendIn;
    Upnp _upnp;
    int _session;                     // bumped by Leave: work started for an earlier lobby finds out it is stale
    record Target(Punch.Endpoints To, double Until);
    readonly List<Target> _punches = new(); // addresses to send packets at, so the routers on both ends let the game through
    double _punchIn, _keepAliveAt;
    System.Net.IPEndPoint _stun;      // host: pinged now and then so the router keeps the invite code's port
    Punch.Endpoints _direct;          // joining with an invite code: the host's addresses
    string _myV6;
    int _localPort, _attempt;
    double _joinUntil;
    static readonly byte[] Hello1 = { 0xBB };
    static double Now => Time.GetTicksMsec() / 1000.0;

    public static Net Get(SceneTree tree)
    {
        if (I != null) return I;
        I = new Net { Name = "Net", ProcessMode = ProcessModeEnum.Always };
        tree.Root.AddChild(I);
        return I;
    }

    public override void _Ready()
    {
        Multiplayer.PeerDisconnected += id =>
        {
            if (!Host) return;
            if (!Started) Players.RemoveAll(p => p.Peer == id);
            else if (Players.FirstOrDefault(p => p.Peer == id) is { } gone) // their company stays in the game
                foreach (var c in Town.Active.Where(c => c.Index == CompanyOf(gone.Team))) c.Post($"{gone.Name} left the game", "Their company stays in the town.");
            SendLobby();
        };
        Multiplayer.ConnectedToServer += () =>
        {
            ReplyCode = null;
            _joinUntil = 0;
            RpcId(1, MethodName.Hello, JsonSerializer.Serialize(Me(0), Json));
        };
        Multiplayer.ConnectionFailed += () =>
        {
            if (_direct != null && Now < _joinUntil) // the host may not have let us in yet: keep knocking
            {
                Callable.From(() =>
                {
                    if (_direct == null) return;
                    (Multiplayer.MultiplayerPeer as ENetMultiplayerPeer)?.Close(); // frees the port for the next try
                    ConnectDirect();
                }).CallDeferred();
                return;
            }
            Fail(_direct != null ? "Couldn't get through to the host. Check that the host pasted your reply code. Some routers never let direct connections through; then use Tailscale."
                : "Could not reach the host. Check the code; over the internet the host's router must let the game through.");
        };
        Multiplayer.ServerDisconnected += () =>
        {
            if (Started) Lost?.Invoke();
            else Fail("The host closed the lobby.");
        };
    }

    static Player Me(long peer) => new()
    {
        Peer = peer, Name = Settings.Company.Name, Shape = Settings.Company.Shape, Color = Settings.Company.Color, Mark = Settings.Company.Mark,
    };

    public Player Self => Players.FirstOrDefault(p => p.Peer == Multiplayer.GetUniqueId());

    // ---------- lobby ----------

    // Opens a lobby. The invite code needs this computer's internet address first, so the server opens a moment later.
    public void HostLobby()
    {
        Leave();
        int session = _session;
        Host = true;
        Players = new() { Me(1) };
        var (lan, vpn) = Addresses();
        Code = Encode(lan);
        VpnCode = Encode(vpn);
        Status = "Opening the lobby…";
        System.Threading.Tasks.Task.Run(() => // asks the STUN server with the game's own port, before ENet takes it
        {
            var seen = Punch.Discover(Port);
            var v6 = Punch.PublicV6();
            Callable.From(() => { if (_session == session) OpenServer(seen, v6); }).CallDeferred();
        });
    }

    void OpenServer((string Ip, int Port, System.Net.IPEndPoint Server)? seen, string v6)
    {
        var peer = new ENetMultiplayerPeer();
        var err = peer.CreateServer(Port, MaxPlayers - 1);
        if (err != Error.Ok)
        {
            Fail($"Could not open port {Port} ({err}). Is another game hosting on this computer?");
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
        _stun = seen?.Server;
        _myV6 = v6;
        InviteCode = Punch.Encode(new Punch.Endpoints(seen?.Ip, seen?.Port ?? 0, v6, Port));
        Status = InviteCode == null ? "No internet connection found: only players on this network can join." : null;
        Changed?.Invoke();
        var upnp = _upnp = new Upnp();
        System.Threading.Tasks.Task.Run(() => // if the router allows it, a short code works over the internet too
        {
            string ext = null;
            if (upnp.Discover(2000, 2, "InternetGatewayDevice") == (int)Upnp.UpnpResult.Success && upnp.GetGateway()?.IsValidGateway() == true
                && upnp.AddPortMapping(Port, Port, "ByteBuild", "UDP", 0) == (int)Upnp.UpnpResult.Success)
                ext = upnp.QueryExternalAddress();
            Callable.From(() =>
            {
                if (_upnp != upnp) return; // left the lobby meanwhile
                InternetCode = Encode(ext);
                if (InternetCode != null) Changed?.Invoke();
            }).CallDeferred();
        });
    }

    // Host: a friend's reply code. Both games now send packets at each other for two minutes until the friend is in.
    public void LetIn(string reply)
    {
        var friend = Punch.Decode(reply);
        if (!Host || friend == null)
        {
            Status = "That reply code doesn't look right. It starts with BB.";
            Changed?.Invoke();
            return;
        }
        _punches.Add(new Target(friend, Now + 120));
        Status = "Letting your friend in… this usually takes a few seconds.";
        Changed?.Invoke();
    }

    public override void _Process(double delta)
    {
        if (Multiplayer.MultiplayerPeer is not ENetMultiplayerPeer { Host: { } enet }) return;
        if ((_punchIn -= delta) > 0) return;
        _punchIn = 0.25;
        _punches.RemoveAll(t => Now > t.Until);
        foreach (var t in _punches) // from the game's own socket, so the routers learn this exact address and port
        {
            if (t.To.V4 != null) enet.SocketSend(t.To.V4, t.To.V4Port, Hello1);
            if (t.To.V6 != null && _myV6 != null) enet.SocketSend(t.To.V6, t.To.V6Port, Hello1);
        }
        if (Host && _stun != null && Now > _keepAliveAt) // routers forget an idle port after a minute or two
        {
            _keepAliveAt = Now + 20;
            enet.SocketSend(_stun.Address.ToString(), _stun.Port, Punch.Request().Packet);
        }
    }

    public void Join(string code)
    {
        if (Punch.Decode(code) is { } invite)
        {
            JoinDirect(invite);
            return;
        }
        Leave();
        var address = Decode(code);
        if (address == null)
        {
            Fail("That code doesn't look right. A lobby code has 7 letters and numbers, like K3M9-PQ2; an invite code starts with BB.");
            return;
        }
        var peer = new ENetMultiplayerPeer();
        if (peer.CreateClient(address, Port) != Error.Ok)
        {
            Fail("Could not start the connection.");
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
        Status = "Connecting…";
        Changed?.Invoke();
    }

    // With an invite code: find our own internet address, show the reply code, and keep knocking at the host.
    void JoinDirect(Punch.Endpoints host)
    {
        Leave();
        int session = _session;
        _direct = host;
        Status = "Finding your internet address…";
        Changed?.Invoke();
        int local = 20000 + (int)(GD.Randi() % 40000);
        System.Threading.Tasks.Task.Run(() =>
        {
            var seen = Punch.Discover(local);
            var v6 = Punch.PublicV6();
            Callable.From(() =>
            {
                if (_session != session) return;
                _localPort = local;
                _myV6 = v6;
                if ((host.V4 == null || seen == null) && (host.V6 == null || v6 == null))
                {
                    Fail("You and the host have no internet connection in common (one of you only has IPv6, or the internet check failed).");
                    return;
                }
                ReplyCode = Punch.Encode(new Punch.Endpoints(seen?.Ip, seen?.Port ?? 0, v6, local));
                _punches.Add(new Target(host, Now + 180));
                _joinUntil = Now + 180;
                Status = "Send your reply code to the host. You're in as soon as the host pastes it (give up after 3 minutes).";
                ConnectDirect();
                Changed?.Invoke();
            }).CallDeferred();
        });
    }

    // One try at the host; tries alternate between IPv6 and IPv4 when both could work.
    void ConnectDirect()
    {
        bool v6 = _direct.V6 != null && _myV6 != null && (_attempt % 2 == 0 || _direct.V4 == null);
        _attempt++;
        var peer = new ENetMultiplayerPeer();
        if (peer.CreateClient(v6 ? _direct.V6 : _direct.V4, v6 ? _direct.V6Port : _direct.V4Port, 0, 0, 0, _localPort) != Error.Ok)
        {
            Fail("Could not start the connection.");
            return;
        }
        Multiplayer.MultiplayerPeer = peer;
    }

    // Back to playing alone: closes the connection and the router's port.
    public void Leave()
    {
        _session++;
        _punches.Clear();
        _direct = null;
        _stun = null;
        _myV6 = null;
        _attempt = 0;
        _joinUntil = 0;
        InviteCode = ReplyCode = null;
        if (Multiplayer.MultiplayerPeer is ENetMultiplayerPeer peer) peer.Close();
        Multiplayer.MultiplayerPeer = new OfflineMultiplayerPeer();
        if (_upnp is { } upnp)
        {
            _upnp = null;
            System.Threading.Tasks.Task.Run(() => upnp.DeletePortMapping(Port, "UDP"));
        }
        Host = Started = false;
        Players = new();
        Code = InternetCode = VpnCode = Status = null;
        Town = null;
        Mine = null;
    }

    void Fail(string why)
    {
        Leave();
        Status = why;
        Changed?.Invoke();
    }

    public void PickTeam(int team)
    {
        if (Host) ChangeTeam(team);
        else RpcId(1, MethodName.ChangeTeam, team);
    }

    public void SetSandbox(bool on)
    {
        Sandbox = on;
        SendLobby();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Hello(string json)
    {
        long peer = Multiplayer.GetRemoteSenderId();
        if (!Host) return;
        var p = JsonSerializer.Deserialize<Player>(json, Json);
        if (Started || Players.Count >= MaxPlayers || p == null)
        {
            (Multiplayer.MultiplayerPeer as ENetMultiplayerPeer)?.DisconnectPeer((int)peer);
            return;
        }
        // Another machine's name and logo: clean them like the new-company board does.
        p.Name = (p.Name ?? "").Trim();
        if (p.Name.Length is 0 or > Company.MaxName) p.Name = "Builder";
        p.Shape = Mathf.Clamp(p.Shape, 0, Company.Shapes - 1);
        p.Color = Mathf.Clamp(p.Color, 0, Company.Colors - 1);
        p.Mark = Mathf.Clamp(p.Mark, 0, Company.Marks - 1);
        p.Peer = peer;
        p.Team = Enumerable.Range(0, Teams).FirstOrDefault(t => Players.All(x => x.Team != t)); // a company of their own to start with
        Players.Add(p);
        SendLobby();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void ChangeTeam(int team)
    {
        if (!Host || Started) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (Players.FirstOrDefault(p => p.Peer == (peer == 0 ? 1 : peer)) is { } p) p.Team = Mathf.Clamp(team, 0, Teams - 1);
        SendLobby();
    }

    void SendLobby()
    {
        if (!Host) return;
        if (!Started) Rpc(MethodName.Lobby, JsonSerializer.Serialize(Players, Json), Sandbox);
        Changed?.Invoke();
    }

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Lobby(string players, bool sandbox)
    {
        Players = JsonSerializer.Deserialize<List<Player>>(players, Json) ?? new();
        Sandbox = sandbox;
        Status = null;
        Changed?.Invoke();
    }

    // ---------- the game ----------

    public List<int> TeamsInUse => Players.Select(p => p.Team).Distinct().OrderBy(t => t).ToList();
    public int CompanyOf(int team) => TeamsInUse.IndexOf(team);

    public void Start()
    {
        if (!Host || Players.Count < 2) return;
        int seed = (int)(new RandomNumberGenerator().Randi() >> 1);
        string players = JsonSerializer.Serialize(Players, Json);
        Rpc(MethodName.Begin, seed, players, Sandbox);
        Begin(seed, players, Sandbox);
    }

    // Everyone, host included: the same seed and players, then the scene reloads and Main builds the shared town.
    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Begin(int seed, string players, bool sandbox)
    {
        Seed = seed;
        Players = JsonSerializer.Deserialize<List<Player>>(players, Json) ?? new();
        Sandbox = sandbox;
        Started = true;
        Changed = null; // the lobby board is about to go
        GetTree().Paused = false;
        GetTree().ReloadCurrentScene();
    }

    // The town every machine starts from: one company per team, named after its first player.
    public Career StartTown()
    {
        Town = new Town(Seed) { Online = Host };
        foreach (var team in TeamsInUse)
        {
            var lead = Players.First(p => p.Team == team);
            string name = lead.Name;
            for (int n = 2; Town.Companies.Any(c => c.Company.Name == name); n++) name = $"{lead.Name} {n}"; // two players kept the default name
            var c = new Career(Town) { Company = new Company { Name = name, Shape = lead.Shape, Color = lead.Color, Mark = lead.Mark } };
            if (Sandbox) c.StartSandbox();
        }
        Town.Begin();
        Mine = Town.Companies[CompanyOf(Self?.Team ?? 0)];
        if (!Host) Mine.Remote = (what, args) => RpcId(1, MethodName.Command, what, args);
        Speed = 1;
        return Mine;
    }

    public void SetSpeed(int speed)
    {
        Speed = speed;
        if (!Host) RpcId(1, MethodName.Command, "speed", new double[] { speed });
    }

    // On the host: a joined player clicked something. Only their own company's actions count.
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Command(string what, double[] args)
    {
        if (!Host || Town == null || args == null || args.Length > 4) return;
        var player = Players.FirstOrDefault(p => p.Peer == Multiplayer.GetRemoteSenderId());
        if (player == null) return;
        if (what == "speed" && args.Length == 1) Speed = Mathf.Clamp((int)args[0], 0, 3);
        else if (CompanyOf(player.Team) is var i and >= 0 && !Town.Companies[i].Bankrupt) Town.Companies[i].Do(what, args);
    }

    // Sent alongside the town: what each player's own company was told, and the questions waiting anywhere.
    public class Extras
    {
        public int Speed;
        public List<string[]> Pending;  // per company: title, text, question number, choices; null when nothing waits
        public List<Note> Events;
        public List<HandoverData> Handovers;
    }
    public record Note(string Title, string Detail, bool Alert);
    public record HandoverData(SaveGame.JobData Job, double Days, int DaysLate, int Penalty, int Reputation, int Bonus);

    // Host, every frame: now and then the town goes out to everyone.
    public void Send(double delta)
    {
        if (!Host || Town == null) return;
        _sendIn -= delta;
        if (_sendIn > 0) return;
        _sendIn = SendEvery;
        var game = Pack(Town.Save().ToJson());
        var pending = Town.Companies.Select(c => c.Pending is { } d ? d.Choices.Select(x => x.Label).Prepend(c.Asked.ToString()).Prepend(d.Text).Prepend(d.Title).ToArray() : null).ToList();
        var news = Town.Companies.Select(c =>
        {
            var x = new Extras
            {
                Speed = Speed, Pending = pending,
                Events = c.SentEvents.Select(e => new Note(e.Title, e.Detail, e.Alert)).ToList(),
                Handovers = c.SentHandovers.Select(h => new HandoverData(SaveGame.Pack(h.Job), h.Days, h.DaysLate, h.Penalty, h.Reputation, h.Bonus)).ToList(),
            };
            c.SentEvents.Clear();
            c.SentHandovers.Clear();
            return JsonSerializer.Serialize(x, Json);
        }).ToList();
        foreach (var p in Players.Where(p => p.Peer != 1 && Multiplayer.GetPeers().Contains((int)p.Peer)))
            RpcId(p.Peer, MethodName.Update, game, news[CompanyOf(p.Team)]);
    }

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    void Update(byte[] game, string extras)
    {
        if (Host || Town == null) return;
        var g = SaveGame.FromJson(Unpack(game));
        while (Town.Companies.Count < g.Companies.Count) new Career(Town);
        Town.Apply(g);
        var x = JsonSerializer.Deserialize<Extras>(extras, Json);
        Speed = x.Speed;
        for (int i = 0; i < Town.Companies.Count && i < x.Pending.Count; i++)
        {
            var c = Town.Companies[i];
            var d = x.Pending[i];
            if (d == null || d.Length < 3) c.Pending = null;
            else if (c.Pending?.Title != d[0] || c.Pending.Text != d[1] || c.Asked.ToString() != d[2]) // a new question; the same one keeps its object so the card isn't rebuilt
            {
                c.Pending = new Decision(d[0], d[1], d.Skip(3).Select(label => new Choice(label, () => { })).ToArray());
                c.Asked = int.TryParse(d[2], out var n) ? n : 0;
            }
        }
        foreach (var e in x.Events) Mine.Events.Add((e.Title, e.Detail, e.Alert));
        foreach (var h in x.Handovers) Mine.Handovers.Enqueue(new Handover(SaveGame.Unpack(h.Job, Mine.Bank), h.Days, h.DaysLate, h.Penalty, h.Reputation, h.Bonus));
    }

    static byte[] Pack(string text)
    {
        using var mem = new MemoryStream();
        using (var zip = new GZipStream(mem, CompressionLevel.Fastest)) zip.Write(System.Text.Encoding.UTF8.GetBytes(text));
        return mem.ToArray();
    }

    static string Unpack(byte[] data)
    {
        using var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var reader = new StreamReader(zip);
        return reader.ReadToEnd();
    }

    // ---------- lobby codes ----------

    // A code is the host's IPv4 address in 7 letters and digits (no I, L, O or U, so it reads aloud safely).
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Encode(string ip)
    {
        if (ip == null || !System.Net.IPAddress.TryParse(ip, out var a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
        long n = a.GetAddressBytes().Aggregate(0L, (acc, b) => acc << 8 | b);
        var c = new char[7];
        for (int i = 6; i >= 0; i--, n >>= 5) c[i] = Alphabet[(int)(n & 31)];
        return $"{new string(c, 0, 4)}-{new string(c, 4, 3)}";
    }

    // Takes a code, or a plain address typed in instead.
    public static string Decode(string code)
    {
        code = (code ?? "").Trim();
        if (code == "localhost" || (System.Net.IPAddress.TryParse(code, out var typed) && typed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && code.Count(ch => ch == '.') == 3)) return code;
        var chars = code.ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1').Where(char.IsLetterOrDigit).ToArray();
        if (chars.Length != 7 || chars.Any(ch => !Alphabet.Contains(ch))) return null;
        long n = chars.Aggregate(0L, (acc, ch) => acc << 5 | (long)Alphabet.IndexOf(ch));
        if (n >> 32 != 0) return null;
        return $"{n >> 24 & 255}.{n >> 16 & 255}.{n >> 8 & 255}.{n & 255}";
    }

    // This computer's address on the local network, and on a Tailscale or ZeroTier network if it is on one.
    static (string lan, string vpn) Addresses()
    {
        var all = IP.GetLocalInterfaces().SelectMany(i => ((string[])i["addresses"]).Select(a => (name: $"{i["name"]} {i["friendly"]}", a))).ToList();
        var ips = all.Where(x => System.Net.IPAddress.TryParse(x.a, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !x.a.StartsWith("127.")).ToList();
        var vpn = ips.FirstOrDefault(x => IsVpn(x.name, x.a)).a;
        var home = ips.Where(x => !IsVpn(x.name, x.a) && !x.name.StartsWith("docker") && !x.name.StartsWith("br-")).Select(x => x.a).ToList(); // container bridges aren't the home network
        var lan = home.FirstOrDefault(a => a.StartsWith("192.168.") || a.StartsWith("10.") || System.Text.RegularExpressions.Regex.IsMatch(a, @"^172\.(1[6-9]|2\d|3[01])\.")) ?? home.FirstOrDefault() ?? "127.0.0.1";
        return (lan, vpn);
    }

    // Tailscale hands out 100.64.0.0/10 addresses; ZeroTier's adapters are named zt… or ZeroTier.
    static bool IsVpn(string iface, string ip)
    {
        iface = iface.ToLowerInvariant();
        var b = System.Net.IPAddress.TryParse(ip, out var a) ? a.GetAddressBytes() : null;
        return iface.Contains("tailscale") || iface.Contains("zerotier") || iface.StartsWith("zt") || (b?.Length == 4 && b[0] == 100 && (b[1] & 0xC0) == 64);
    }

    public static void SelfCheck()
    {
        foreach (var ip in new[] { "192.168.1.20", "10.0.0.1", "255.255.255.255", "0.0.0.0", "84.17.203.9" })
            Trace.Assert(Decode(Encode(ip)) == ip, $"lobby code round trip {ip}");
        Trace.Assert(Encode("192.168.1.20").Length == 8 && Decode(Encode("192.168.1.20").ToLowerInvariant().Replace("-", " ")) == "192.168.1.20", "codes forgive case and spacing");
        Trace.Assert(Decode("hello") == null && Decode("ZZZZ-ZZZ") == null && Decode("") == null, "bad codes are refused");
        Trace.Assert(Decode("127.0.0.1") == "127.0.0.1" && Decode("localhost") == "localhost", "a typed address works too");
        Trace.Assert(Encode("::1") == null && Encode(null) == null, "only IPv4 makes a code");
        Punch.SelfCheck();
        Trace.Assert(IsVpn("tailscale0 tailscale0", "100.101.5.7") && IsVpn("eth9 Tailscale", "100.64.0.1") && IsVpn("ztabcd1234 ztabcd1234", "10.147.17.4"), "Tailscale and ZeroTier are recognised");
        Trace.Assert(!IsVpn("wlan0 wlan0", "192.168.178.89") && !IsVpn("eth0 eth0", "100.128.0.1") && !IsVpn("eth0 eth0", "100.63.255.1"), "home networks and other 100.x addresses aren't");
    }
}
