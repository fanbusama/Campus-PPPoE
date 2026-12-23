using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Linq;

namespace Campus
{
    partial class Window
    {
        internal void TestSwitch()
        {
            manager = new Manager();
            selected.Owner = "one";
            selected.Tun = "card A";
            LoadPlan();
            var old = scan.Token;
            int first = version;
            Switch(1);
            if (!old.IsCancellationRequested || version <= first || port.Text != "" || draftOwner != "" || chosenNic != "" || active)
                throw new Exception("stale profile");
            port.Text = " 8081 ";
            draftOwner = "two";
            chosenNic = "card B";
            SaveDraft();
            Switch(0);
            if (port.Text != "18800" || draftOwner != "one" || chosenNic != "card A")
                throw new Exception("mixed profiles");
            Switch(1);
            if (port.Text != "8081" || draftOwner != "two" || chosenNic != "card B")
                throw new Exception("missing draft");
            active = true;
            port.Text = "123";
            if (active || draftOwner != "" || selected.Port != "8081")
                throw new Exception("editing must pause");
        }

        internal void TestEvents()
        {
            Subscribe();
            try
            {
                if (!timer.Enabled || routeEvent == IntPtr.Zero || registered == null)
                    throw new Exception("event registration unavailable timer=" + timer.Enabled + " route=" + routeEvent + " dial=" + (registered != null));
            }
            finally
            {
                Unsubscribe();
            }
        }
    }

    class Integration
    {
        static void Require(bool ok, string name)
        {
            if (!ok)
                throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
        }

        [STAThread]
        static int Main()
        {
            try
            {
                Store.Folder = Path.Combine(Environment.CurrentDirectory, "state-" + Guid.NewGuid().ToString("N"));
                var s = Settings.New();
                s.Plans[0].Ras = "中文测试";
                s.Plans[1].Owner = "test-owner";
                Store.Save("plans.dat", s);
                s.Selected = 1;
                Store.Save("plans.dat", s);
                var result = Store.Load<Settings>("plans.dat");
                Require(result.Selected == 1 && result.Plans[0].Ras == s.Plans[0].Ras && result.Plans[1].Owner == "test-owner", "DPAPI settings roundtrip + replacement");
                Require(!File.ReadAllText(Path.Combine(Store.Folder, "plans.dat")).Contains("test-owner"), "no plaintext");
                var t = new Ticket
                {
                    Ras = "dial",
                    Entry = "ID",
                    After = new ProxyValue
                    {
                        Flags = 3
                    },
                    Before = new ProxyValue
                    {
                        Flags = 1
                    },
                    Pending = true
                };
                Store.Save("intent.dat", t);
                var m = new Manager();
                Require(m.Dirty && m.Current.Pending && !m.Restore(false), "interrupted transaction blocks automatic writes");
                Store.Save("intent.dat", null);
                Require(new Manager().Current == null, "cleared record");
                Require(!Assistant.Valid("1") && !Assistant.Valid(new string ('Z', 64)) && Assistant.Valid(Rules.Hash(1)), "helper token format");
                Require(Assistant.Run(new[] { "--invalid" }) == 1, "invalid invocation");
                var cts = new CancellationTokenSource();
                cts.Cancel();
                using (var h = new Assistant())
                {
                    bool canceled = false;
                    try
                    {
                        h.Start(Rules.Hash(1), cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        canceled = true;
                    }

                    Require(canceled, "canceled before UAC");
                    Require(!h.Undo(), "lost pipe does not undo");
                }

                using (var view = new Window(true))
                {
                    view.TestSwitch();
                    Require(true, "switch and cancel late result + restore saved drafts");
                    view.TestEvents();
                }

                Require(true, "route, RAS, IP and power event registration");
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine(e.GetType().Name + " " + e.HResult + " " + e.Message);
                return 1;
            }
        }
    }
}
