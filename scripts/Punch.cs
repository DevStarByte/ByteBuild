using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;

// Direct play between two home networks without a server of our own. Each game asks a public STUN server which
// address and port the internet sees for it (IPv4), and reads its own public IPv6 address. The players swap those
// as an invite code and a reply code; then both games send packets at each other, so both routers let the game in.
// Fails when a router gives every destination a new port (symmetric NAT); IPv6, where both have it, avoids that.
public static class Punch
{
    public static readonly (string Host, int Port)[] StunServers = { ("stun.l.google.com", 19302), ("stun.cloudflare.com", 3478) };
    static readonly byte[] Cookie = { 0x21, 0x12, 0xA4, 0x42 };

    public record Endpoints(string V4, int V4Port, string V6, int V6Port);

    // Blocking, a few seconds at most: run it off the main thread. Uses the UDP port the game will use, then frees it.
    // Returns the address the internet sees, and the STUN server that answered (pinging it keeps the router's mapping).
    public static (string Ip, int Port, IPEndPoint Server)? Discover(int localPort)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, localPort));
            udp.Client.ReceiveTimeout = 1500;
            foreach (var (host, port) in StunServers)
            {
                try
                {
                    var addr = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (addr == null) continue;
                    var server = new IPEndPoint(addr, port);
                    var (request, id) = Request();
                    udp.Send(request, request.Length, server);
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    if (Parse(udp.Receive(ref from), id) is { } seen) return (seen.Ip, seen.Port, server);
                }
                catch (SocketException) { } // no answer from this one: try the next
            }
        }
        catch (SocketException) { } // the port is taken or there is no network
        return null;
    }

    // A STUN binding request (RFC 5389): 20 bytes, a fresh transaction id.
    public static (byte[] Packet, byte[] Id) Request()
    {
        var id = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12);
        var p = new byte[20];
        p[1] = 0x01;
        Cookie.CopyTo(p, 4);
        id.CopyTo(p, 8);
        return (p, id);
    }

    // The IPv4 address and port in a STUN success response to our request, or null.
    public static (string Ip, int Port)? Parse(byte[] d, byte[] id)
    {
        if (d == null || d.Length < 20 || d[0] != 0x01 || d[1] != 0x01 || !d.Skip(8).Take(12).SequenceEqual(id)) return null;
        (string, int)? plain = null;
        for (int i = 20; i + 4 <= d.Length;)
        {
            int type = d[i] << 8 | d[i + 1], len = d[i + 2] << 8 | d[i + 3];
            if (i + 4 + len > d.Length) return null;
            if (type is 0x0020 or 0x0001 && len >= 8 && d[i + 5] == 0x01) // (XOR-)MAPPED-ADDRESS, IPv4
            {
                bool xor = type == 0x0020;
                int port = (d[i + 6] << 8 | d[i + 7]) ^ (xor ? 0x2112 : 0);
                var ip = Enumerable.Range(0, 4).Select(k => (byte)(d[i + 8 + k] ^ (xor ? Cookie[k] : 0))).ToArray();
                var found = (new IPAddress(ip).ToString(), port);
                if (xor) return found; // preferred: routers can't rewrite it
                plain = found;
            }
            i += 4 + len + (4 - len % 4) % 4;
        }
        return plain;
    }

    // The global IPv6 address this computer sends from, if it has one. Connecting a UDP socket sends nothing.
    public static string PublicV6()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(IPAddress.Parse("2001:4860:4860::8888"), 53);
            var a = ((IPEndPoint)s.LocalEndPoint).Address;
            return (a.GetAddressBytes()[0] & 0xE0) == 0x20 ? a.ToString() : null; // 2000::/3 is the public internet
        }
        catch (SocketException) { return null; } // no IPv6 route
    }

    // ---------- codes ----------

    // An invite or reply code: "BB" and the addresses in letters and digits (no I, L, O or U). Long, but it is pasted, not typed.
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Encode(Endpoints e)
    {
        bool v4 = e.V4 != null && IPAddress.TryParse(e.V4, out var a4) && a4.AddressFamily == AddressFamily.InterNetwork;
        bool v6 = e.V6 != null && IPAddress.TryParse(e.V6, out var a6) && a6.AddressFamily == AddressFamily.InterNetworkV6;
        if (!v4 && !v6) return null;
        var bytes = new System.Collections.Generic.List<byte> { 1, (byte)((v4 ? 1 : 0) | (v6 ? 2 : 0)) };
        if (v4) bytes.AddRange(IPAddress.Parse(e.V4).GetAddressBytes().Append((byte)(e.V4Port >> 8)).Append((byte)e.V4Port));
        if (v6) bytes.AddRange(IPAddress.Parse(e.V6).GetAddressBytes().Append((byte)(e.V6Port >> 8)).Append((byte)e.V6Port));
        var sb = new System.Text.StringBuilder("BB");
        int buffer = 0, bits = 0;
        foreach (var b in bytes)
        {
            buffer = buffer << 8 | b;
            for (bits += 8; bits >= 5; bits -= 5) sb.Append(Alphabet[buffer >> (bits - 5) & 31]);
        }
        if (bits > 0) sb.Append(Alphabet[buffer << (5 - bits) & 31]);
        return sb.ToString();
    }

    public static Endpoints Decode(string code)
    {
        var chars = (code ?? "").ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1').Where(char.IsLetterOrDigit).ToArray();
        if (chars.Length < 4 || chars[0] != 'B' || chars[1] != 'B' || chars.Skip(2).Any(c => !Alphabet.Contains(c))) return null;
        var bytes = new System.Collections.Generic.List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in chars.Skip(2))
        {
            buffer = buffer << 5 | Alphabet.IndexOf(c);
            if ((bits += 5) >= 8) bytes.Add((byte)(buffer >> (bits -= 8)));
        }
        if (bytes.Count < 2 || bytes[0] != 1) return null;
        bool v4 = (bytes[1] & 1) != 0, v6 = (bytes[1] & 2) != 0;
        if (!v4 && !v6 || bytes.Count < 2 + (v4 ? 6 : 0) + (v6 ? 18 : 0)) return null;
        int at = 2;
        string ip4 = null, ip6 = null;
        int port4 = 0, port6 = 0;
        if (v4)
        {
            ip4 = new IPAddress(bytes.GetRange(at, 4).ToArray()).ToString();
            port4 = bytes[at + 4] << 8 | bytes[at + 5];
            at += 6;
        }
        if (v6)
        {
            ip6 = new IPAddress(bytes.GetRange(at, 16).ToArray()).ToString();
            port6 = bytes[at + 16] << 8 | bytes[at + 17];
        }
        return new Endpoints(ip4, port4, ip6, port6);
    }

    public static void SelfCheck()
    {
        foreach (var e in new[]
                 {
                     new Endpoints("83.12.200.7", 27017, "2001:9e8:82d0:5a00:a270:79a0:32b8:206e", 24680),
                     new Endpoints("1.2.3.4", 1, null, 0), new Endpoints(null, 0, "2a02::1", 65535),
                 })
            Trace.Assert(Decode(Encode(e)) == e, $"invite code round trip {e}");
        var code = Encode(new Endpoints("83.12.200.7", 27017, null, 0));
        Trace.Assert(Decode(" " + code.ToLowerInvariant() + "\n") != null, "codes forgive case and stray spaces from chat");
        Trace.Assert(Decode("K3M9-PQ2") == null && Decode("BB") == null && Decode("BBZZZZ") == null && Encode(new Endpoints(null, 0, null, 0)) == null, "lobby codes and junk aren't invite codes");

        var (request, id) = Request();
        Trace.Assert(request.Length == 20 && request[1] == 1 && request[4] == 0x21, "a STUN request");
        var reply = new byte[32]; // success response with XOR-MAPPED-ADDRESS 83.12.200.7:27017
        reply[0] = 0x01; reply[1] = 0x01; reply[3] = 12;
        Cookie.CopyTo(reply, 4);
        id.CopyTo(reply, 8);
        reply[21] = 0x20; reply[23] = 8; reply[25] = 0x01;
        reply[26] = (byte)((27017 ^ 0x2112) >> 8); reply[27] = (byte)((27017 ^ 0x2112) & 255);
        byte[] ip = { 83, 12, 200, 7 };
        for (int k = 0; k < 4; k++) reply[28 + k] = (byte)(ip[k] ^ Cookie[k]);
        Trace.Assert(Parse(reply, id) == ("83.12.200.7", 27017), "the address in a STUN answer");
        Trace.Assert(Parse(reply, new byte[12]) == null && Parse(reply[..10], id) == null, "answers to other requests and cut-off packets are ignored");
    }
}
