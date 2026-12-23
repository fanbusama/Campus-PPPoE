using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace Campus
{
    // One pipe, one verified repair, at most one undo. No file or command payloads.
    class Assistant : IDisposable
    {
        [DllImport("kernel32.dll")]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle h, out int id);
        [DllImport("kernel32.dll")]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle h, out int id);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr h, int access, out IntPtr t);
        static bool Peer(int pid)
        {
            using (var p = Process.GetProcessById(pid))
            {
                if (p.SessionId != Process.GetCurrentProcess().SessionId || !string.Equals(Native.PathOf(pid), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                    return false;
                IntPtr t;
                if (!OpenProcessToken(p.Handle, 8, out t))
                    return false;
                try
                {
                    using (var w = new WindowsIdentity(t))
                        return w.User.Equals(WindowsIdentity.GetCurrent().User);
                }
                finally
                {
                    Native.CloseHandle(t);
                }
            }
        }

        public static bool IsAdmin()
        {
            return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        }

        NamedPipeServerStream pipe;
        public string Key;
        const string Prefix = "Campus21-";
        public void Dispose()
        {
            var p = Interlocked.Exchange(ref pipe, null);
            if (p != null)
                p.Dispose();
        }

        static int Receive(PipeStream s, int timeout)
        {
            byte[] r = new byte[1];
            var task = s.ReadAsync(r, 0, 1);
            return task.Wait(timeout) && task.Result == 1 ? r[0] : -1;
        }

        public int Start(string key, CancellationToken token)
        {
            if (!Valid(key))
                return -1;
            Key = key;
            var sid = WindowsIdentity.GetCurrent().User;
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
            string nonce = Guid.NewGuid().ToString("N");
            var s = pipe = new NamedPipeServerStream(Prefix + nonce, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 128, 128, acl);
            using (token.Register(Dispose))
            {
                token.ThrowIfCancellationRequested();
                var wait = s.BeginWaitForConnection(null, null);
                var info = new ProcessStartInfo(Application.ExecutablePath, "--once " + nonce + " " + key + " " + Process.GetCurrentProcess().Id)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = Environment.SystemDirectory
                };
                using (var child = Process.Start(info))
                {
                    if (!wait.AsyncWaitHandle.WaitOne(12000))
                        return -1;
                    s.EndWaitForConnection(wait);
                    int pid;
                    if (!GetNamedPipeClientProcessId(s.SafePipeHandle, out pid) || pid != child.Id || child.HasExited)
                        return -1;
                    token.ThrowIfCancellationRequested();
                    s.WriteByte(1);
                    if (Receive(s, 120000) != 5)
                        return -1;
                    token.ThrowIfCancellationRequested();
                    s.WriteByte(6);
                    return Receive(s, 12000);
                }
            }
        }

        public bool Undo()
        {
            try
            {
                var s = pipe;
                s.WriteByte(2);
                return Receive(s, 15000) == 2;
            }
            catch
            {
                return false;
            }
            finally
            {
                Dispose();
            }
        }

        public static bool Valid(string key)
        {
            return key != null && key.Length == 64 && key.All(c => "0123456789ABCDEF".Contains(c));
        }

        static Plan Resolve(Snapshot s, string key, RouteState wanted)
        {
            var d = s.Dials.SingleOrDefault(x => x.Live && x.Ppp);
            if (d == null)
                return null;
            foreach (var n in s.Cards.Where(x => x.Eligible && x.Up && x.Defaults == 1))
            {
                var p = new Plan
                {
                    Ras = d.Name,
                    Entry = d.Entry,
                    Tun = n.Binding
                };
                if (s.Key(p) == key && Rules.Route(s, p) == wanted)
                    return p;
            }

            return null;
        }

        static bool Connected(NamedPipeClientStream s, int id)
        {
            int pid;
            return s.IsConnected && GetNamedPipeServerProcessId(s.SafePipeHandle, out pid) && pid == id && Peer(pid);
        }

        public static int Run(string[] args)
        {
            int id;
            Guid nonce;
            if (args.Length != 4 || args[0] != "--once" || !Guid.TryParseExact(args[1], "N", out nonce) || !Valid(args[2]) || !int.TryParse(args[3], out id) || !IsAdmin() || !Peer(id))
                return 1;
            string key = args[2];
            using (var parent = Process.GetProcessById(id))
            using (var s = new NamedPipeClientStream(".", Prefix + args[1], PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
            {
                parent.EnableRaisingEvents = true;
                parent.Exited += delegate
                {
                    Environment.Exit(1);
                };
                s.Connect(6000);
                if (!Connected(s, id) || Receive(s, 5000) != 1)
                    return 1;
                var a = Native.Read();
                var plan = Resolve(a, key, RouteState.Repair);
                if (plan == null)
                    return 1;
                Thread.Sleep(2100);
                var b = Native.Read();
                if (Resolve(b, key, RouteState.Repair) == null || !Connected(s, id))
                    return 1;
                // Confirm even when invoked manually by another program with the same user token.
                if (MessageBox.Show("拨号  " + plan.Ras + "\n虚拟网卡  " + b.Adapter(plan).Alias + "\n\n仅本次将 IPv4 IgnoreDefaultRoutes 从 Enabled 改为 Disabled。\n可能短暂断网。主程序可在当前会话内撤销。", "Campus 2.1  ·  确认本次修复", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return 1;
                s.WriteByte(5);
                if (Receive(s, 3000) != 6)
                    return 1;
                b = Native.Read();
                if (Resolve(b, key, RouteState.Repair) == null || !Connected(s, id) || parent.HasExited)
                    return 1;
                if (!Native.Change(b.Adapter(plan), false))
                {
                    s.WriteByte(4);
                    return 1;
                }

                bool ok = false;
                for (int i = 0; i < 6; i++)
                {
                    Thread.Sleep(400);
                    var check = Native.Read();
                    if (check.Key(plan) != key)
                        return 1;
                    if (Rules.Route(check, plan) == RouteState.Normal)
                    {
                        ok = true;
                        break;
                    }
                }

                s.WriteByte((byte)(ok ? 1 : 3));
                // Keep only the undo receipt in this process. Forget it on any observed context change.
                var cmd = new byte[1];
                var pending = s.ReadAsync(cmd, 0, 1);
                while (!pending.Wait(2500))
                {
                    var snap = Native.Read();
                    if (parent.HasExited || snap.Key(plan) != key || snap.Adapter(plan).Ignore)
                        return 1;
                }

                if (pending.Result != 1 || cmd[0] != 2 || !Connected(s, id))
                    return 1;
                var now = Native.Read();
                var state = Rules.Route(now, plan);
                if (now.Key(plan) != key || (state != RouteState.Normal && state != RouteState.Wrong) || parent.HasExited)
                    return 1;
                if (!Native.Change(now.Adapter(plan), true))
                    return 1;
                s.WriteByte(2);
                return 0;
            }
        }
    }
}
