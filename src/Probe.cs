using System;
using System.Linq;

namespace Campus
{
    class Probe
    {
        static void Main()
        {
            var s = Native.Read();
            Console.WriteLine("Entries {0} / live PPPoE {1} / default routes {2} / valid probes {3}", s.Dials.Count, s.Dials.Count(d => d.Live && d.Ppp), s.Total, s.Best.Count);
            foreach (var n in s.Cards.Where(n => n.Up))
            {
                Console.WriteLine("type {0} eligible {1} PPP {2} addr {3} default {4} wins {5} ignored {6} prefix {7} metric {8}", n.Luid >> 48, n.Eligible, n.Ppp, n.V4 != "", n.Defaults, s.Best.Count(x => x == n.Luid), n.Ignore, n.Known ? BitConverter.ToUInt32(Convert.FromBase64String(n.Context), 144) : 0, n.Known ? BitConverter.ToUInt32(Convert.FromBase64String(n.Context), 148) : 0);
            }

            Console.WriteLine("LAN flags {0} / policy {1}", Internet.Read(null).Flags, Native.Policy());
            foreach (var d in s.Dials.Where(x => x.Live && x.Ppp))
            {
                Console.WriteLine("RAS flags {0}", Internet.Read(d.Name).Flags);
                foreach (var n in s.Cards.Where(x => x.Eligible))
                {
                    var p = new Plan
                    {
                        Ras = d.Name,
                        Entry = d.Entry,
                        Tun = n.Binding
                    };
                    Console.WriteLine("Decision {0}, stable {1}", Rules.Route(s, p), s.Key(p) != "" && s.Key(p) == Native.Read().Key(p));
                }
            }
        }
    }
}
