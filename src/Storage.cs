using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Windows.Forms;
using System.Diagnostics;

namespace Campus
{
    static class Store
    {
        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Campus21");
        public static T Load<T>(string name)
            where T : class
        {
            var path = Path.Combine(Folder, name);
            if (!File.Exists(path))
                return null;
            return new JavaScriptSerializer().Deserialize<T>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)));
        }

        public static void Save(string name, object data)
        {
            Directory.CreateDirectory(Folder);
            string dest = Path.Combine(Folder, name), tmp = dest + "." + Guid.NewGuid().ToString("N");
            byte[] bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(data)), null, DataProtectionScope.CurrentUser);
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes, 0, bytes.Length);
                f.Flush(true);
            }

            if (File.Exists(dest))
                File.Replace(tmp, dest, null);
            else
                File.Move(tmp, dest);
        }

        const string Startup = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool Auto()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Startup))
                return k != null && (string)k.GetValue("Campus21") == "\"" + Application.ExecutablePath + "\"";
        }

        public static void Auto(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Startup))
            {
                string expected = "\"" + Application.ExecutablePath + "\"";
                if ((string)k.GetValue("Campus21", expected) != expected)
                    throw new InvalidOperationException();
                if (on)
                    k.SetValue("Campus21", expected);
                else
                    k.DeleteValue("Campus21", false);
            }
        }

        static string prev;
        public static void Log(string state)
        {
            try
            {
                if (state == prev)
                    return;
                prev = state;
                Directory.CreateDirectory(Folder);
                var f = Path.Combine(Folder, "events.log");
                if (File.Exists(f) && new FileInfo(f).Length > 65536)
                {
                    File.Copy(f, f + ".1", true);
                    File.Delete(f);
                }

                File.AppendAllText(f, DateTime.Now.ToString("s") + " " + state + Environment.NewLine);
            }
            catch
            {
            }
        }

        public static bool Conflict()
        {
            int self = Process.GetCurrentProcess().Id;
            return Process.GetProcessesByName("Campus").Any(p => p.Id != self) || Process.GetProcessesByName("Campus1").Any() || Process.GetProcessesByName("Campus2").Any();
        }
    }

    class Manager
    {
        public Ticket Current;
        public Ticket Backup;
        public bool Legacy;
        public bool Dirty;
        public Manager()
        {
            Current = Store.Load<Ticket>("intent.dat");
            Backup = Store.Load<Ticket>("legacy.dat");
            Dirty = Current != null;
        }

        public static bool Match(Plan p)
        {
            return p.Entry != "" && Native.Dials().Count(d => d.Name == p.Ras && d.Entry == p.Entry && d.Ppp && d.Live) == 1;
        }

        public bool Safe(Plan p, ProxyValue value)
        {
            if (Current != null)
                return !Dirty && Rules.Restore(Current, p, value);
            return value.Simple && (!value.On || Legacy);
        }

        void Record(Ticket t)
        {
            Store.Save("intent.dat", t);
            Current = t;
            Dirty = t != null && t.Pending;
        }

        public void Set(Plan p, ProxyValue old, ProxyValue next, bool direct)
        {
            if (!Match(p) || !old.Simple || !next.Simple || !Safe(p, old) || Native.Policy() || Store.Conflict())
                throw new InvalidOperationException();
            if (Current != null && next.Same(Current.After))
                return;
            if (Current != null)
                throw new InvalidOperationException();
            var t = new Ticket
            {
                Ras = p.Ras,
                Entry = p.Entry,
                Original = old,
                Before = direct ? old.Direct() : old,
                After = next,
                Pending = true,
                Legacy = direct
            };
            if (direct)
            {
                if (Backup != null && (!Rules.Restore(Backup, p, old) && !Backup.Original.Same(old) || Backup.Entry != p.Entry))
                    throw new InvalidOperationException();
                Store.Save("legacy.dat", t);
                Backup = t;
            }

            Record(t);
            if (!Match(p))
                throw new InvalidOperationException();
            if (!old.Same(next))
                Internet.Write(p.Ras, old, next);
            else if (!old.Same(Internet.Read(p.Ras)))
                throw new InvalidOperationException();
            t.Pending = false;
            Record(next.Same(t.Before) ? null : t);
            Store.Log("RAS_APPLIED");
        }

        public bool Restore(bool manual)
        {
            if (Current == null)
                return true;
            if (Dirty && !manual)
                return false;
            var t = Current;
            var p = new Plan
            {
                Ras = t.Ras,
                Entry = t.Entry
            };
            if (!Match(p) || Store.Conflict())
                return false;
            var now = Internet.Read(p.Ras);
            if (now.Same(t.Before) || (t.Pending && now.Same(t.Original)))
            {
                Record(null);
                return true;
            }

            if (!Rules.Restore(t, p, now))
                return false;
            t.Pending = true;
            Record(t);
            if (!Match(p))
                return false;
            Internet.Write(p.Ras, t.After, t.Before);
            Record(null);
            Store.Log("RAS_RESTORED");
            return true;
        }

        public bool LegacyRestore()
        {
            if (Backup == null || !Restore(true))
                return false;
            var b = Backup;
            var p = new Plan
            {
                Ras = b.Ras,
                Entry = b.Entry
            };
            if (!Match(p) || Store.Conflict())
                return false;
            var current = Internet.Read(b.Ras);
            if (!current.Same(b.Original))
            {
                if (!current.Same(b.Before))
                    return false;
                Internet.Write(p.Ras, b.Before, b.Original);
            }

            Store.Save("legacy.dat", null);
            Backup = null;
            return true;
        }
    }
}
