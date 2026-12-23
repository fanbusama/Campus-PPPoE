using System;
using System.Linq;

namespace Campus
{
    class Tests
    {
        static int count;
        static void Check(bool ok, string name)
        {
            if (!ok)
                throw new Exception("FAIL " + name);
            Console.WriteLine("PASS " + name);
            count++;
        }

        static void Main()
        {
            foreach (string v in new[]
            {
                "1",
                "65535",
                " 18800 ",
                "00001"
            }

            )
            {
                int port;
                Check(Rules.Port(v, false, out port) == "" && port > 0, "port " + v);
            }

            foreach (string v in new[]
            {
                "",
                "  ",
                "0",
                "65536",
                "-1",
                "1.5",
                "http://127.0.0.1:7890",
                "127.0.0.1:123",
                "+90",
                "1x",
                "７",
                "4294967298"
            }

            )
            {
                int port;
                Check(Rules.Port(v, false, out port) != "", "reject " + v);
            }

            int value;
            Check(Rules.Port(" ", true, out value) == "" && value == 0, "optional TUN port");
            var profiles = Settings.New();
            var p = profiles.Plans[0];
            var f = profiles.Plans[1];
            p.Owner = "child.exe";
            p.Tun = "private";
            p.Proxy = p.Fix = true;
            Check(f.Port == "" && f.Owner == "" && f.Tun == "" && !f.Proxy && !f.Fix, "plan isolation");
            var copy = p.Copy();
            copy.Owner = "other";
            Check(p.Owner == "child.exe", "detached draft");
            var off = new ProxyValue
            {
                Flags = 1,
                Bypass = "<local>"
            };
            var on = off.Local(18800);
            Check(on.Bypass == off.Bypass && on.Direct().Bypass == off.Bypass, "bypass preserved");
            Check(Rules.Sync(p, off, 18800, p.Owner) == "off", "still listening with switch off");
            Check(Rules.Sync(p, on, 18800, p.Owner) == "on", "confirmed local proxy");
            Check(Rules.Sync(p, on, 18800, "intruder") != "on", "owner mismatch");
            Check(Rules.Sync(p, on, 18800, "") != "on", "missing PID");
            Check(Rules.Sync(p, on, 7890, p.Owner).Contains("18800"), "port mismatch");
            Check(Rules.Sync(p, null, 18800, p.Owner) != "off", "query failed");
            Check(new ProxyValue { Flags = 9 }.Simple == false, "auto detect");
            Check(new ProxyValue { Flags = 3, Pac = "proxy.js" }.LocalPort() == 0, "PAC");
            Check(new ProxyValue { Flags = 3, Server = "http=127.0.0.1:1;https=127.0.0.1:1" }.LocalPort() == 1, "paired HTTP HTTPS");
            foreach (var bad in new[]
            {
                "socks=127.0.0.1:1",
                "http=127.0.0.1:1",
                "http=127.0.0.1:1;https=127.0.0.1:2",
                "user@127.0.0.1:1",
                "127.0.0.1:1/path",
                "remote:18800",
                "127.0.0.1:18800;garbage",
                "127.0.0.1:0"
            }

            )
                Check(new ProxyValue { Flags = 3, Server = bad }.LocalPort() == 0, "reject proxy " + bad);
            var s = new Snapshot();
            var n = new Nic
            {
                Eligible = true,
                Id = "T",
                Alias = "tun",
                Description = "virtual",
                V4 = "Taddr",
                Luid = 2,
                Index = 15,
                Up = true,
                Known = true,
                Ignore = true,
                Defaults = 1
            };
            var w = new Nic
            {
                Ppp = true,
                Id = "W",
                Alias = "拨号",
                V4 = "Waddr",
                Luid = 1,
                Up = true,
                Defaults = 1
            };
            var d = new Dial
            {
                Name = "拨号",
                Ppp = true,
                Session = "S",
                Entry = "E"
            };
            p.Entry = d.Entry;
            p.Ras = d.Name;
            p.Tun = n.Binding;
            s.Cards.Add(n);
            s.Cards.Add(w);
            s.Total = 2;
            s.Best.AddRange(new ulong[] { 1, 1 });
            Check(Rules.Route(s, p) == RouteState.Offline, "no PPPoE");
            s.Dials.Add(d);
            Check(Rules.Route(s, p) == RouteState.Repair, "two default samples via PPP");
            s.Skipped = 2;
            Check(Rules.Route(s, p) == RouteState.Repair, "more specific routes skipped");
            s.Best.RemoveAt(1);
            Check(Rules.Route(s, p) == RouteState.Conflict, "not enough samples");
            s.Best.Add(2);
            Check(Rules.Route(s, p) == RouteState.Conflict, "different paths");
            s.Best[0] = 2;
            Check(Rules.Route(s, p) == RouteState.Already, "TUN already selected");
            n.Ignore = false;
            Check(Rules.Route(s, p) == RouteState.Normal, "self repair");
            n.Ignore6 = true;
            Check(Rules.Route(s, p) == RouteState.Normal, "ignore IPv6");
            s.Best[0] = s.Best[1] = 1;
            Check(Rules.Route(s, p) == RouteState.Wrong, "wrong with flag disabled");
            n.Ignore = true;
            s.Total = 3;
            Check(Rules.Route(s, p) == RouteState.Conflict, "extra default");
            s.Total = 2;
            n.Defaults = 0;
            Check(Rules.Route(s, p) == RouteState.Split, "no /0");
            s.Total = 1;
            Check(s.DirectOnly(p), "only PPPoE default");
            n.Defaults = 1;
            s.Total = 2;
            string key = s.Key(p);
            d.Session = "S2";
            Check(s.Key(p) != key, "redial invalidates undo");
            d.Session = "S";
            s.Network = "wifi2";
            Check(s.Key(p) != key, "uplink changed");
            s.Network = "";
            n.Luid = 88;
            Check(Rules.Route(s, p) == RouteState.Missing, "ifIndex reuse");
            n.Luid = 2;
            n.Id = "X";
            Check(Rules.Route(s, p) == RouteState.Missing, "same alias wrong GUID");
            n.Id = "T";
            n.Eligible = false;
            Check(Rules.Route(s, p) == RouteState.Missing, "excluded interface");
            n.Eligible = true;
            n.Up = false;
            Check(Rules.Route(s, p) == RouteState.Missing, "disconnected TUN");
            n.Up = true;
            var gate = new Gate();
            var now = DateTime.UtcNow;
            Check(!gate.Ready(key, n.Id, now), "first sample");
            Check(!gate.Ready(key, n.Id, now.AddSeconds(1)), "settling");
            Check(!gate.Ready("other", n.Id, now.AddSeconds(3)), "stale event rejected");
            gate.Reset();
            Check(!gate.Ready(key, n.Id, now.AddSeconds(4)), "after pause");
            Check(gate.Ready(key, n.Id, now.AddSeconds(7)), "confirmed anomaly");
            gate.Ready(key, n.Id, now.AddSeconds(10));
            Check(gate.Ready(key, n.Id, now.AddSeconds(13)), "second repair");
            gate.Ready(key, n.Id, now.AddSeconds(18));
            Check(!gate.Ready(key, n.Id, now.AddSeconds(21)) && gate.Blocked, "rate limit");
            var denied = new Gate
            {
                Blocked = true
            };
            Check(!denied.Ready(key, n.Id, now) && !denied.Ready(key, n.Id, now.AddSeconds(10)), "UAC rejected");
            var t = new Ticket
            {
                Ras = p.Ras,
                Entry = p.Entry,
                Original = off,
                Before = off,
                After = on
            };
            Check(Rules.Restore(t, p, on), "owned proxy");
            Check(!Rules.Restore(t, p, off), "third party change");
            p.Entry = "new";
            Check(!Rules.Restore(t, p, on), "recreated RAS");
            Console.WriteLine("TOTAL " + count);
        }
    }
}
