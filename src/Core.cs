using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Globalization;
using System.Net;

namespace Campus
{
    public class Plan
    {
        public string Name = "", Kind = "", Port = "", Owner = "", Tun = "", Ras = "", Entry = "";
        public bool Proxy, Fix;
        public Plan Copy()
        {
            return (Plan)MemberwiseClone();
        }
    }

    public class Settings
    {
        public List<Plan> Plans = new List<Plan>();
        public int Selected;
        public static Settings New()
        {
            var s = new Settings();
            foreach (string label in new[]
            {
                "EternalNetwork",
                "FlClash",
                "自定义"
            }

            )
                s.Plans.Add(new Plan { Name = label, Kind = label, Port = label == "EternalNetwork" ? "18800" : "" });
            return s;
        }
    }

    public class ProxyValue
    {
        public int Flags;
        public string Server = "", Bypass = "", Pac = "";
        public bool Same(ProxyValue b)
        {
            return b != null && Flags == b.Flags && Server == b.Server && Bypass == b.Bypass && Pac == b.Pac;
        }

        public bool Simple
        {
            get
            {
                return (Flags == 1 || Flags == 2 || Flags == 3) && Pac == "";
            }
        }

        public bool On
        {
            get
            {
                return (Flags & 2) != 0;
            }
        }

        public ProxyValue Direct()
        {
            return new ProxyValue
            {
                Flags = 1,
                Server = Server,
                Bypass = Bypass
            };
        }

        public ProxyValue Local(int port)
        {
            return new ProxyValue
            {
                Flags = 3,
                Server = "127.0.0.1:" + port,
                Bypass = Bypass
            };
        }

        public int LocalPort()
        {
            if (!Simple || !On)
                return 0;
            var parts = Server.Split(';').Select(x => x.Trim()).Where(x => x != "").ToArray();
            if (parts.Length == 1 && !parts[0].Contains("="))
                return Endpoint(parts[0]);
            int http = 0, https = 0;
            foreach (var p in parts)
            {
                var a = p.Split('=');
                if (a.Length != 2 || Endpoint(a[1]) == 0)
                    return 0;
                if (a[0].Equals("http", StringComparison.OrdinalIgnoreCase) && http == 0)
                    http = Endpoint(a[1]);
                else if (a[0].Equals("https", StringComparison.OrdinalIgnoreCase) && https == 0)
                    https = Endpoint(a[1]);
                else
                    return 0;
            }

            return http == https ? http : 0;
        }

        static int Endpoint(string s)
        {
            if (!s.StartsWith("127.0.0.1:", StringComparison.Ordinal))
                return 0;
            int v;
            return Rules.Port(s.Substring(10), false, out v) == "" && s == "127.0.0.1:" + v ? v : 0;
        }
    }

    public class Ticket
    {
        public string Ras, Entry;
        public ProxyValue Original, Before, After;
        public bool Pending, Legacy;
    }

    class Dial
    {
        public string Name = "", Entry = "", Session = "";
        public bool Ppp;
        public bool Live
        {
            get
            {
                return Session != "";
            }
        }

        public override string ToString()
        {
            return Name + "   ·   " + (Live ? (Ppp ? "已连接" : "非 PPPoE") : "未连接");
        }
    }

    class Nic
    {
        public string Alias = "", Description = "", Id = "", V4 = "", Gateway = "", Context = "";
        public bool Eligible, Up, Ppp, Ignore, Known, Ignore6;
        public int Defaults, Index;
        public ulong Luid;
        public string Binding
        {
            get
            {
                return Rules.Hash(Id, Description, Luid, V4, Gateway);
            }
        }

        public override string ToString()
        {
            return Alias + "  ·  " + (Up ? "活动" : "未连接") + "  ·  " + (Defaults > 0 ? "有 IPv4 默认路由" : "无 IPv4 默认路由") + "  ·  " + Description;
        }
    }

    class Snapshot
    {
        public List<Dial> Dials = new List<Dial>();
        public List<Nic> Cards = new List<Nic>();
        public List<ulong> Best = new List<ulong>();
        public int Total, Skipped;
        public string Network = "";
        public Dial Active(Plan p)
        {
            return Dials.SingleOrDefault(x => x.Name == p.Ras && x.Entry == p.Entry && x.Live && x.Ppp);
        }

        public Nic Adapter(Plan p)
        {
            return Cards.SingleOrDefault(x => x.Binding == p.Tun && x.Eligible);
        }

        public Nic Wan(Plan p)
        {
            return Cards.SingleOrDefault(x => x.Ppp && x.Up && x.Alias == p.Ras);
        }

        public string Key(Plan p)
        {
            var d = Active(p);
            var n = Adapter(p);
            var w = Wan(p);
            if (d == null || n == null || w == null)
                return "";
            return Rules.Hash(d.Entry, d.Session, n.Binding, n.Index, n.Context, w.Id, w.Luid, w.V4, w.Gateway, Network);
        }

        public bool DirectOnly(Plan p)
        {
            var w = Wan(p);
            return Active(p) != null && w != null && w.Defaults == 1 && Total == 1 && Best.Count >= 2 && Best.All(x => x == w.Luid);
        }
    }

    enum RouteState
    {
        Offline,
        Missing,
        Split,
        Conflict,
        Normal,
        Repair,
        Wrong,
        Already
    }

    class Rules
    {
        public static string Hash(params object[] parts)
        {
            using (var sha = SHA256.Create())
            {
                var b = Encoding.UTF8.GetBytes(string.Concat(parts.Select(x => x.ToString().Length + ":" + x)));
                return BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "");
            }
        }

        public static string Port(string s, bool optional, out int port)
        {
            s = (s ?? "").Trim();
            port = 0;
            if (s == "")
                return optional ? "" : "请填写 HTTP 或混合端口。";
            if (s.Contains(":") || s.Contains("/"))
                return "只填端口号，不要粘贴地址或链接。";
            if (s.Any(c => c < '0' || c > '9'))
                return "端口只能包含十进制数字，不能有符号或小数点。";
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
                return "端口范围为 1–65535。";
            return "";
        }

        public static RouteState Route(Snapshot s, Plan p)
        {
            var n = s.Adapter(p);
            var w = s.Wan(p);
            if (s.Active(p) == null || w == null || w.V4 == "")
                return RouteState.Offline;
            if (n == null || !n.Up || n.V4 == "" || !n.Known)
                return RouteState.Missing;
            if (n.Defaults == 0)
                return RouteState.Split;
            if (n.Defaults != 1 || w.Defaults != 1 || s.Total != 2 || s.Best.Count < 2 || s.Dials.Count(x => x.Live) != 1)
                return RouteState.Conflict;
            if (s.Best.All(x => x == n.Luid))
                return n.Ignore ? RouteState.Already : RouteState.Normal;
            if (!s.Best.All(x => x == w.Luid))
                return RouteState.Conflict;
            return n.Ignore ? RouteState.Repair : RouteState.Wrong;
        }

        public static string Explain(RouteState r)
        {
            switch (r)
            {
                case RouteState.Normal:
                    return "IPv4 标志 Disabled，默认路由已选中目标 TUN";
                case RouteState.Repair:
                    return "TUN 标志 Enabled，默认路由仍走拨号";
                case RouteState.Already:
                    return "已走目标 TUN，无需改动";
                case RouteState.Offline:
                    return "请选择已连接的 PPPoE 拨号";
                case RouteState.Missing:
                    return "目标 TUN 未就绪或身份已变，请重新选择";
                case RouteState.Split:
                    return "目标 TUN 没有 IPv4 默认路由，仅诊断";
                case RouteState.Wrong:
                    return "标志已为 Disabled，仍走拨号，请检查客户端";
                default:
                    return "出口冲突或有效样本不足，仅诊断";
            }
        }

        public static string Sync(Plan p, ProxyValue lan, int port, string owner)
        {
            if (!p.Proxy)
                return "未启用代理同步";
            if (lan == null || !lan.Simple)
                return "系统代理未知或含自动配置，停止写入";
            if (!lan.On)
                return "off";
            int actual = lan.LocalPort();
            if (actual == 0)
                return "系统代理不是明确的本机 HTTP/HTTPS 设置";
            if (actual != port)
                return "系统代理 " + actual + " 与方案 " + port + " 不一致，已暂停同步";
            if (owner == "" || p.Owner == "" || owner != p.Owner)
                return "监听程序已变化或无法确认，已暂停同步";
            return "on";
        }

        public static bool Restore(Ticket t, Plan p, ProxyValue now)
        {
            return t != null && p.Ras == t.Ras && p.Entry == t.Entry && t.After.Same(now);
        }
    }

    class Gate
    {
        string last = "";
        DateTime since;
        public bool Blocked;
        Dictionary<string, List<DateTime>> writes = new Dictionary<string, List<DateTime>>();
        public void Reset()
        {
            last = "";
        }

        public bool Ready(string key, string id, DateTime now)
        {
            if (Blocked || key == "")
            {
                Reset();
                return false;
            }

            if (last != key)
            {
                last = key;
                since = now;
                return false;
            }

            if ((now - since).TotalSeconds < 2)
                return false;
            if (!writes.ContainsKey(id))
                writes[id] = new List<DateTime>();
            var q = writes[id];
            q.RemoveAll(t => (now - t).TotalSeconds >= 60);
            if (q.Count >= 2)
            {
                Blocked = true;
                return false;
            }

            q.Add(now);
            Reset();
            return true;
        }
    }
}
