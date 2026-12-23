using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using System.Text;

namespace Campus
{
    static class Native
    {
        const string IP = "iphlpapi.dll";
        [DllImport("rasapi32.dll")]
        static extern int RasEnumConnectionsW(IntPtr b, ref int size, out int count);
        [DllImport("rasapi32.dll")]
        static extern int RasEnumEntriesW(IntPtr z, IntPtr a, IntPtr b, ref int size, out int count);
        [DllImport("rasapi32.dll")]
        public static extern int RasConnectionNotificationW(IntPtr conn, IntPtr evt, int flags);
        [DllImport(IP)]
        static extern int GetIpForwardTable2(ushort family, out IntPtr table);
        [DllImport(IP)]
        static extern void FreeMibTable(IntPtr table);
        [DllImport(IP)]
        static extern int GetBestRoute2(IntPtr luid, int index, IntPtr source, byte[] dest, int opt, [Out] byte[] row, [Out] byte[] src);
        [DllImport(IP)]
        static extern int GetIpInterfaceEntry([In, Out] byte[] row);
        [DllImport(IP)]
        static extern int SetIpInterfaceEntry([In, Out] byte[] row);
        [DllImport(IP)]
        static extern int GetIfEntry2([In, Out] byte[] row);
        [DllImport(IP)]
        static extern int ConvertInterfaceIndexToLuid(int index, out ulong luid);
        [DllImport(IP)]
        static extern int ConvertInterfaceLuidToGuid(ref ulong luid, out Guid id);
        public delegate void Changed(IntPtr c, IntPtr row, int kind);
        [DllImport(IP)]
        public static extern int NotifyRouteChange2(ushort family, Changed cb, IntPtr ctx, byte initial, out IntPtr handle);
        [DllImport(IP)]
        public static extern int CancelMibChangeNotify2(IntPtr handle);
        [DllImport(IP)]
        static extern int GetExtendedTcpTable(IntPtr table, ref int bytes, bool order, int family, int kind, int reserved);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(int rights, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder path, ref int size);
        static void Check(int e)
        {
            if (e != 0)
                throw new Win32Exception(e);
        }

        static string W(IntPtr b, int offset)
        {
            return Marshal.PtrToStringUni(IntPtr.Add(b, offset));
        }

        static Guid G(IntPtr b, int offset)
        {
            return (Guid)Marshal.PtrToStructure(IntPtr.Add(b, offset), typeof(Guid));
        }

        // ras.h uses pack(4) even on x64. Read only the public entry and session identifiers.
        static void ReadRas(bool live, List<Dial> result)
        {
            int stride = live ? 1388 : 1048, bytes = stride * 8;
            for (int k = 0; k < 3; k++)
            {
                IntPtr b = Marshal.AllocHGlobal(bytes);
                try
                {
                    Marshal.WriteInt32(b, stride);
                    int count;
                    int e = live ? RasEnumConnectionsW(b, ref bytes, out count) : RasEnumEntriesW(IntPtr.Zero, IntPtr.Zero, b, ref bytes, out count);
                    if (e == 603)
                        continue;
                    Check(e);
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr ptr = IntPtr.Add(b, i * stride);
                        string name = W(ptr, live ? 12 : 4);
                        if (!live)
                        {
                            result.Add(new Dial { Name = name, Entry = Rules.Hash(name, W(ptr, 524)) });
                            continue;
                        }

                        var entries = result.Where(x => x.Name == name).ToArray();
                        if (entries.Length != 1 || entries[0].Live)
                            throw new InvalidOperationException("RAS ambiguity");
                        var d = entries[0];
                        d.Ppp = string.Equals(W(ptr, 526), "PPPoE", StringComparison.OrdinalIgnoreCase);
                        d.Entry = Rules.Hash(d.Entry, G(ptr, 1344));
                        d.Session = Rules.Hash(G(ptr, 1372), Marshal.ReadInt64(ptr, 4), Marshal.ReadInt64(ptr, 1364));
                    }

                    return;
                }
                finally
                {
                    Marshal.FreeHGlobal(b);
                }
            }

            throw new InvalidOperationException();
        }

        public static List<Dial> Dials()
        {
            var ds = new List<Dial>();
            ReadRas(false, ds);
            ReadRas(true, ds);
            return ds;
        }

        // MIB_IPINTERFACE_ROW x64. DisableDefaultRoutes is byte 166, not AdvertiseDefaultRoute.
        static byte[] Row(ulong luid, int family)
        {
            byte[] row = new byte[168];
            row[0] = (byte)family;
            BitConverter.GetBytes(luid).CopyTo(row, 8);
            Check(GetIpInterfaceEntry(row));
            return row;
        }

        static string Stable(byte[] row)
        {
            return Convert.ToBase64String(row, 0, 156);
        }

        public static bool Change(Nic n, bool restore)
        {
            byte[] r = Row(n.Luid, 2);
            Guid guid;
            Check(ConvertInterfaceLuidToGuid(ref n.Luid, out guid));
            if (guid.ToString() != n.Id || Stable(r) != n.Context || BitConverter.ToInt32(r, 16) != n.Index || r[166] != (restore ? 0 : 1) || BitConverter.ToUInt32(r, 144) != 0)
                throw new InvalidOperationException();
            string before = Stable(r);
            r[166] = (byte)(restore ? 1 : 0);
            Check(SetIpInterfaceEntry(r));
            var after = Row(n.Luid, 2);
            return Stable(after) == before && after[166] == (restore ? 1 : 0);
        }

        static Nic ReadNic(NetworkInterface a)
        {
            if (!a.Supports(NetworkInterfaceComponent.IPv4) || a.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                return null;
            var props = a.GetIPProperties();
            int i = props.GetIPv4Properties().Index;
            ulong l;
            Check(ConvertInterfaceIndexToLuid(i, out l));
            Guid g;
            Check(ConvertInterfaceLuidToGuid(ref l, out g));
            if (g != new Guid(a.Id))
                throw new InvalidOperationException();
            byte[] meta = new byte[1504];
            BitConverter.GetBytes(l).CopyTo(meta, 0);
            Check(GetIfEntry2(meta));
            int type = BitConverter.ToInt32(meta, 1128);
            bool hw = (meta[1152] & 1) != 0;
            var n = new Nic
            {
                Alias = a.Name,
                Description = a.Description,
                Index = i,
                Id = g.ToString(),
                Luid = l,
                Up = a.OperationalStatus == OperationalStatus.Up,
                Ppp = type == 23
            };
            n.Eligible = !hw && (type == 53 || type == 131) && !System.Text.RegularExpressions.Regex.IsMatch(n.Alias + " " + n.Description, @"tailscale|wireguard|openvpn|zerotier|wan miniport|teredo|isatap|6to4|iphttps|vpn", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            n.V4 = string.Join(",", props.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && u.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred).Select(u => u.Address.ToString()).Where(s => !s.StartsWith("169.254.") && !s.StartsWith("127.") && s != "0.0.0.0").OrderBy(s => s));
            if (n.Eligible || n.Ppp)
            {
                var r = Row(l, 2);
                n.Known = r[166] <= 1;
                n.Ignore = r[166] == 1;
                n.Context = Stable(r);
                try
                {
                    n.Ignore6 = Row(l, 23)[166] != 0;
                }
                catch (Win32Exception)
                {
                }
            }

            return n;
        }

        public static readonly string[] Targets =
        {
            "8.8.8.8",
            "1.1.1.1",
            "9.9.9.9",
            "208.67.222.222"
        };
        public static Snapshot Read()
        {
            var s = new Snapshot
            {
                Dials = Dials()
            };
            foreach (var a in NetworkInterface.GetAllNetworkInterfaces())
            {
                var n = ReadNic(a);
                if (n != null)
                    s.Cards.Add(n);
            }

            IntPtr t;
            Check(GetIpForwardTable2(2, out t));
            try
            {
                for (int i = 0; i < Marshal.ReadInt32(t); i++)
                {
                    var ptr = IntPtr.Add(t, 8 + 104 * i);
                    if (Marshal.ReadByte(ptr, 40) != 0)
                        continue;
                    s.Total++;
                    var n = s.Cards.SingleOrDefault(x => x.Luid == unchecked((ulong)Marshal.ReadInt64(ptr)));
                    if (n != null)
                    {
                        n.Defaults++;
                        n.Gateway = new IPAddress(unchecked((uint)Marshal.ReadInt32(ptr, 48))).ToString() + "/" + Marshal.ReadInt32(ptr, 84);
                    }
                }
            }
            finally
            {
                FreeMibTable(t);
            }

            foreach (var target in Targets)
            {
                byte[] dest = new byte[28], row = new byte[104];
                dest[0] = 2;
                IPAddress.Parse(target).GetAddressBytes().CopyTo(dest, 4);
                if (GetBestRoute2(IntPtr.Zero, 0, IntPtr.Zero, dest, 0, row, new byte[28]) != 0 || row[40] != 0)
                {
                    s.Skipped++;
                    continue;
                }

                s.Best.Add(BitConverter.ToUInt64(row, 0));
            }

            s.Network = Rules.Hash(string.Join("|", s.Cards.Where(x => x.Up && !x.Eligible && !x.Ppp).Select(x => x.Binding).OrderBy(x => x)));
            return s;
        }

        public static string PathOf(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero)
                return "";
            try
            {
                var sb = new StringBuilder(32768);
                int len = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref len) ? sb.ToString() : "";
            }
            finally
            {
                CloseHandle(h);
            }
        }

        static int Listener(int port)
        {
            int bytes = 0;
            int e = GetExtendedTcpTable(IntPtr.Zero, ref bytes, false, 2, 3, 0);
            if (e != 122 || bytes < 4)
                return 0;
            IntPtr b = Marshal.AllocHGlobal(bytes);
            try
            {
                Check(GetExtendedTcpTable(b, ref bytes, false, 2, 3, 0));
                var ids = new HashSet<int>();
                for (int i = 0; i < Marshal.ReadInt32(b); i++)
                {
                    var p = IntPtr.Add(b, 4 + i * 24);
                    int addr = Marshal.ReadInt32(p, 4);
                    if ((addr == 0 || addr == 0x0100007f) && (Marshal.ReadByte(p, 8) * 256 + Marshal.ReadByte(p, 9) == port))
                        ids.Add(Marshal.ReadInt32(p, 20));
                }

                return ids.Count == 1 ? ids.First() : 0;
            }
            finally
            {
                Marshal.FreeHGlobal(b);
            }
        }

        public static string Detect(int port, out int pid)
        {
            pid = Listener(port);
            if (pid == 0)
                return "";
            string path = PathOf(pid);
            return pid == Listener(port) ? path : "";
        }

        public static bool Policy()
        {
            foreach (var root in new[]
            {
                Registry.CurrentUser,
                Registry.LocalMachine
            }

            )
            {
                using (var key = root.OpenSubKey(@"Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings"))
                    if (key != null && (Convert.ToInt32(key.GetValue("ProxySettingsPerUser", 1)) == 0 || key.GetValueNames().Any(n => n.StartsWith("Proxy", StringComparison.OrdinalIgnoreCase) && n != "ProxySettingsPerUser")))
                        return true;
                using (var key = root.OpenSubKey(@"Software\Policies\Microsoft\Internet Explorer\Control Panel"))
                    if (key != null && Convert.ToInt32(key.GetValue("Proxy", 0)) != 0)
                        return true;
            }

            return false;
        }
    }

    static class Internet
    {
        [StructLayout(LayoutKind.Sequential)]
        struct ListOpt
        {
            public int Size;
            public IntPtr Name;
            public int Count, Error;
            public IntPtr Options;
        }

        [DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetQueryOptionW(IntPtr h, int option, ref ListOpt list, ref int size);
        [DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetSetOptionW(IntPtr h, int option, ref ListOpt list, int size);
        [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", SetLastError = true)]
        static extern bool Notify(IntPtr h, int option, IntPtr b, int size);
        [DllImport("kernel32.dll")]
        static extern IntPtr GlobalFree(IntPtr p);
        static ProxyValue Options(string ras, ProxyValue put, int flags)
        {
            var l = new ListOpt
            {
                Size = Marshal.SizeOf(typeof(ListOpt)),
                Name = Marshal.StringToHGlobalUni(ras),
                Count = put == null ? 4 : 2,
                Options = Marshal.AllocHGlobal(64)
            };
            try
            {
                Marshal.Copy(new byte[64], 0, l.Options, 64);
                for (int i = 0; i < l.Count; i++)
                    Marshal.WriteInt32(l.Options, i * 16, i == 0 ? flags : i + 1);
                int size = l.Size;
                if (put != null)
                {
                    if (string.IsNullOrWhiteSpace(ras) || !put.Simple || Native.Policy())
                        throw new InvalidOperationException();
                    Marshal.WriteInt32(l.Options, 8, put.Flags);
                    Marshal.WriteIntPtr(l.Options, 24, Marshal.StringToHGlobalUni(put.Server));
                    if (!InternetSetOptionW(IntPtr.Zero, 75, ref l, size))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    bool changed = Notify(IntPtr.Zero, 39, IntPtr.Zero, 0);
                    if (!Notify(IntPtr.Zero, 37, IntPtr.Zero, 0) || !changed)
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    return null;
                }

                if (!InternetQueryOptionW(IntPtr.Zero, 75, ref l, ref size))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                return new ProxyValue
                {
                    Flags = Marshal.ReadInt32(l.Options, 8),
                    Server = Str(l.Options, 24),
                    Bypass = Str(l.Options, 40),
                    Pac = Str(l.Options, 56)
                };
            }
            finally
            {
                for (int i = 1; i < l.Count; i++)
                {
                    var p = Marshal.ReadIntPtr(l.Options, i * 16 + 8);
                    if (p != IntPtr.Zero)
                    {
                        if (put == null)
                            GlobalFree(p);
                        else
                            Marshal.FreeHGlobal(p);
                    }
                }

                Marshal.FreeHGlobal(l.Options);
                Marshal.FreeHGlobal(l.Name);
            }
        }

        static string Str(IntPtr p, int i)
        {
            return Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i)) ?? "";
        }

        public static ProxyValue Read(string name)
        {
            try
            {
                return Options(name, null, 10);
            }
            catch (Win32Exception e)
            {
                if (e.NativeErrorCode != 87 && e.NativeErrorCode != 12009)
                    throw;
                return Options(name, null, 1);
            }
        }

        public static void Write(string name, ProxyValue before, ProxyValue after)
        {
            if (!before.Simple || !before.Same(Read(name)) || after.Bypass != before.Bypass)
                throw new InvalidOperationException();
            Options(name, after, 1);
            if (!after.Same(Read(name)))
                throw new InvalidOperationException();
        }
    }
}
