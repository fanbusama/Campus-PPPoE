using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using System.Diagnostics;

namespace Campus
{
    partial class Window
    {
        void Populate(Snapshot s)
        {
            bool old = loading;
            loading = true;
            try
            {
                ras.Items.Clear();
                nics.Items.Clear();
                nics.Items.Add("不选择虚拟网卡");
                nics.SelectedIndex = 0;
                var live = s.Dials.Where(x => x.Ppp && x.Live).ToArray();
                if (chosenRas == "" && live.Length == 1)
                {
                    chosenRas = live[0].Name;
                    chosenEntry = live[0].Entry;
                }

                foreach (var d in s.Dials)
                {
                    ras.Items.Add(d);
                    if (d.Name == chosenRas)
                    {
                        if (!active && d.Live && chosenEntry != d.Entry && selected.Entry == "")
                            chosenEntry = d.Entry;
                        if (d.Entry == chosenEntry || !d.Live)
                            ras.SelectedItem = d;
                    }
                }

                foreach (var n in s.Cards.Where(x => x.Eligible))
                {
                    nics.Items.Add(n);
                    if (n.Binding == chosenNic)
                        nics.SelectedItem = n;
                }
            }
            finally
            {
                loading = old;
            }
        }

        async void Detect()
        {
            int n;
            if (Rules.Port(port.Text, false, out n) != "")
            {
                PortHint();
                return;
            }

            if (active)
                Pause();
            InvalidateWork();
            int v = version;
            var ct = scan.Token;
            probeResult.Text = "正在核对监听进程…";
            int pid = 0;
            try
            {
                var path = await Task.Run(() => Native.Detect(n, out pid), ct);
                if (ct.IsCancellationRequested || version != v || IsDisposed)
                    return;
                if (path == "")
                {
                    probeResult.Text = pid == 0 ? "未监听或有多个进程占用该端口。" : "已监听  ·  PID " + pid + "，无法核实程序路径，暂停同步。";
                    return;
                }

                var lan = Internet.Read(null);
                string identity = Path.GetFileName(path) + "  ·  PID " + pid;
                bool changed = draftOwner != "" && draftOwner != path;
                string label = changed ? "监听程序已变化" : "已监听，协议未确认";
                probeResult.Text = identity + "  ·  " + label;
                if (draftOwner != path)
                {
                    if (!Ask(label + "\n127.0.0.1:" + n + "\n" + path + "\nPID " + pid + "\n\n确认这是所选客户端的 HTTP / 混合端口监听程序？\n只记录程序路径，未发出协议或网页请求。"))
                        return;
                    if (v != version || ct.IsCancellationRequested)
                        return;
                    draftOwner = path;
                }

                string msg = Rules.Sync(new Plan { Proxy = true, Owner = path }, lan, n, path);
                probeResult.Text = identity + "  ·  已确认归属，协议未确认  ·  " + (msg == "on" ? "系统代理一致" : msg == "off" ? "系统代理已关闭" : msg);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                if (version == v)
                    probeResult.Text = "无法检测，错误码 " + Code(e);
            }
        }

        void ReadLan()
        {
            int p = Internet.Read(null).LocalPort();
            if (p == 0)
            {
                Say("未读到明确启用的本机 HTTP 和 HTTPS 代理，草稿未改。");
                return;
            }

            port.Text = p.ToString();
            Say("已填入草稿，请检测端口并核对监听程序。");
        }

        void Identify()
        {
            if (!Ask("向导仅比较本机快照。请手动关闭目标客户端的 TUN，等待稳定后点“是”记录关闭状态。\n切换可能短暂断网。"))
                return;
            Pause();
            var a = Native.Read();
            if (!Ask("请手动开启同一个客户端的 TUN，等待网卡就绪后点“是”比较。"))
                return;
            var b = Native.Read();
            snapshot = b;
            Populate(b);
            var candidates = b.Cards.Where(x => x.Eligible && x.Up && x.V4 != "" && !a.Cards.Any(y => y.Id == x.Id && y.Up && y.Binding == x.Binding && y.Defaults == x.Defaults)).ToArray();
            if (candidates.Length != 1)
            {
                Say("无法唯一识别变化的虚拟网卡，请核实后在下拉框中选择。");
                return;
            }

            if (Ask("检测到变化\n" + candidates[0] + "\n\n确认属于 " + selected.Name + " 的 TUN？"))
                nics.SelectedItem = candidates[0];
        }

        void Apply()
        {
            InvalidateWork();
            var a = Draft();
            int portNumber;
            var err = Rules.Port(a.Port, !a.Proxy, out portNumber);
            if (err != "")
            {
                Say(err);
                return;
            }

            if (!a.Fix && !a.Proxy)
            {
                SaveDraft();
                return;
            }

            if (Store.Conflict() || manager.Dirty)
            {
                Say("有并发实例或待恢复记录，请先处理。");
                return;
            }

            var s = Native.Read();
            var n = s.Adapter(a);
            if (s.Active(a) == null || s.Wan(a) == null)
            {
                Say("请先连接 PPPoE，并在下拉框中核实拨号条目。");
                return;
            }

            if (a.Fix && (n == null || !n.Up || n.V4 == ""))
            {
                Say("请重新选择已就绪的目标虚拟网卡。");
                return;
            }

            if (a.Proxy)
            {
                int pid;
                if (a.Owner == "" || Native.Detect(portNumber, out pid) != a.Owner)
                {
                    Say("请先检测端口，确认当前监听程序归属。");
                    return;
                }

                if (Native.Policy())
                {
                    Say("代理受策略管理，未接管。");
                    return;
                }
            }

            if (!Ask("启用方案  " + a.Name + "\n拨号  " + a.Ras + (a.Proxy ? "\n同步本地端口  " + a.Port + "  ·  " + Path.GetFileName(a.Owner) : "") + (a.Fix ? "\n目标虚拟网卡  " + n.Alias + "  ·  " + n.Description + "\n确认它属于此客户端。检测到异常时将请求管理员确认。" : "") + "\n\n切换前会还原本工具写入的拨号代理。暂停不会撤销已生效的变更。"))
                return;
            if (!Release())
                return;
            if (a.Proxy)
            {
                var orig = Internet.Read(a.Ras);
                if (!orig.Simple)
                {
                    Say("拨号含 PAC、自动检测或未知设置，未接管。");
                    return;
                }

                if (orig.On)
                {
                    if (orig.LocalPort() == 0)
                    {
                        Say("现有固定代理无法确认为本地配置，已保留。");
                        return;
                    }

                    if (!Ask("拨号已有本机固定代理，端口 " + orig.LocalPort() + "。\n\n是  ·  这是旧测试配置，关闭代理时恢复直连，保留原值供手动恢复。\n否  ·  保留旧配置，不接管。"))
                    {
                        Say("已保留原有固定代理，未启用。");
                        return;
                    }

                    manager.Legacy = true;
                    legacyValue = orig;
                }
            }

            settings.Plans[settings.Selected] = a;
            Store.Save("plans.dat", settings);
            gate.Blocked = false;
            active = true;
            Effective();
            Say("已启用。网页未测试，当前仅依据系统设置与本地选路。");
            Request();
        }

        ProxyValue legacyValue;
        void Resume()
        {
            if (!active)
            {
                LoadPlan();
                Apply();
            }
        }

        void Undo()
        {
            if (!Ask("暂停管理并恢复本工具写入的拨号变更？" + (receipt == null ? "" : "\n同时恢复 " + receiptPlan.Name + " / " + receiptPlan.Ras + " 的 TUN 标志。TUN 开启时可能导致网络中断。")))
                return;
            Pause();
            bool proxy = manager.Restore(true);
            string r = "无可撤销的 TUN 记录";
            if (receipt != null)
            {
                var old = receipt;
                receipt = null;
                r = old.Undo() ? "TUN 标志已恢复" : "TUN 上下文已变化或助手失联，跳过撤销";
            }

            Say((proxy ? "拨号无待恢复项" : "拨号设置冲突，未覆盖") + "  ·  " + r);
            Request();
        }

        void Recover()
        {
            if (manager.Current == null)
            {
                Say("没有待恢复的拨号记录。");
                return;
            }

            if (!Ask("暂停并核对拨号 “" + manager.Current.Ras + "” 的恢复记录？仅在值和身份匹配时还原。"))
                return;
            Pause();
            if (manager.Restore(true))
                Say("已核对并完成拨号恢复。");
            else if (Ask("当前值或会话不匹配，未写入。可先重连原拨号再重试。\n确实要放弃此恢复记录并保留系统现值吗？"))
            {
                Store.Save("intent.dat", null);
                manager.Current = null;
                manager.Dirty = false;
                Say("已放弃恢复记录，未更改网络。");
            }
        }

        void RestoreLegacy()
        {
            if (manager.Backup == null)
            {
                Say("没有原固定代理备份。");
                return;
            }

            if (!Ask("将暂停管理并恢复 " + manager.Backup.Ras + " 原有固定代理。代理程序未运行时可能断网。继续？"))
                return;
            Pause();
            Say(manager.LegacyRestore() ? "原固定代理已恢复。" : "状态不符，无法恢复，未覆盖外部设置。");
        }

        void Emergency()
        {
            var a = Draft();
            if (!Manager.Match(a))
            {
                Say("请先选择活动的 PPPoE 拨号。");
                return;
            }

            if (!Ask("暂停并将拨号 “" + a.Ras + "” 恢复为直连？仅处理已确认的本地代理，保留原值。不会关闭外部 TUN 或常规代理。"))
                return;
            Pause();
            if (!manager.Restore(true))
            {
                Say("现值或连接不符，未覆盖。");
                return;
            }

            var v = Internet.Read(a.Ras);
            if (!v.Simple || v.On && v.LocalPort() == 0)
            {
                Say("存在自动配置或非本地代理，停止操作。");
                return;
            }

            if (v.On)
            {
                if (!Ask("确认端口 " + v.LocalPort() + " 是旧测试配置？将保存副本并关闭此拨号的代理。"))
                    return;
                manager.Legacy = true;
                manager.Set(a, v, v.Direct(), true);
                manager.Legacy = false;
            }

            Say("所选拨号已直连。常规代理和 TUN 未改。");
        }

        void Quit()
        {
            if (modal)
                return;
            modal = true;
            try
            {
                var ans = MessageBox.Show(this, "退出前是否恢复本工具写入的拨号代理？\n是  ·  恢复后退出\n否  ·  保留并在下次启动提示恢复\n取消  ·  返回主窗口\n\n退出将保留当前 TUN 标志并丢弃本次撤销资格。要撤销 TUN 请先返回主窗口。", "退出 Campus", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ans == DialogResult.Cancel)
                    return;
                Pause();
                if (ans == DialogResult.Yes && !manager.Restore(true))
                {
                    Say("无法安全恢复，请检查拨号状态或处理恢复记录。");
                    return;
                }

                exit = true;
                Close();
            }
            finally
            {
                modal = false;
            }
        }

        void Copy()
        {
            if (lastReport == "")
            {
                Say("尚无有效快照，请立即检查。");
                return;
            }

            Clipboard.SetText(lastReport);
            Say("已复制。未包含拨号名、机器名、进程路径、网卡名称或实际 IP。");
        }

        void Subscribe()
        {
            routeCallback = delegate
            {
                Signal();
            };
            Native.NotifyRouteChange2(2, routeCallback, IntPtr.Zero, 0, out routeEvent);
            NetworkChange.NetworkAddressChanged += Address;
            SystemEvents.PowerModeChanged += Power;
            dialEvent = new AutoResetEvent(false);
            if (Native.RasConnectionNotificationW(new IntPtr(-1), dialEvent.SafeWaitHandle.DangerousGetHandle(), 3) == 0)
                registered = ThreadPool.RegisterWaitForSingleObject(dialEvent, delegate
                {
                    Signal();
                }, null, Timeout.Infinite, false);
            timer = new System.Windows.Forms.Timer
            {
                Interval = 300
            };
            timer.Tick += delegate
            {
                if (Interlocked.Exchange(ref pending, 0) != 0)
                {
                    next = DateTime.UtcNow.AddMilliseconds(600);
                }

                if (DateTime.UtcNow >= next)
                    Request();
            };
            timer.Start();
        }

        void Signal()
        {
            Interlocked.Exchange(ref pending, 1);
        }

        void Address(object sender, EventArgs e)
        {
            Signal();
        }

        void Power(object sender, PowerModeChangedEventArgs e)
        {
            if (IsDisposed)
                return;
            BeginInvoke((Action)delegate
            {
                if (e.Mode == PowerModes.Suspend || e.Mode == PowerModes.Resume)
                {
                    suspended = e.Mode == PowerModes.Suspend;
                    InvalidateWork();
                    Forget();
                    next = DateTime.UtcNow.AddSeconds(3);
                }
            });
        }

        void Forget()
        {
            if (receipt != null)
            {
                receipt.Dispose();
                receipt = null;
            }
        }

        void Unsubscribe()
        {
            exit = true;
            InvalidateWork();
            Forget();
            if (timer != null)
                timer.Dispose();
            if (routeEvent != IntPtr.Zero)
                Native.CancelMibChangeNotify2(routeEvent);
            NetworkChange.NetworkAddressChanged -= Address;
            SystemEvents.PowerModeChanged -= Power;
            if (registered != null)
                registered.Unregister(null);
            if (dialEvent != null)
                dialEvent.Dispose();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
            }
        }

        async void Request()
        {
            if (preview || exit || modal || suspended || repairing)
                return;
            if (checking)
            {
                Signal();
                return;
            }

            checking = true;
            int v = version;
            next = DateTime.UtcNow.AddSeconds(4);
            try
            {
                var s = await Task.Run(() => Native.Read());
                if (v != version || modal || exit || suspended || IsDisposed)
                    return;
                snapshot = s;
                if (!ras.DroppedDown && !nics.DroppedDown)
                    Populate(s);
                var a = active ? selected : Draft();
                var n = s.Adapter(a);
                var r = Rules.Route(s, a);
                checkTime.Text = "上次检查  " + DateTime.Now.ToString("HH:mm:ss");
                if (receipt != null && (receipt.Key != ReceiptKey(s) || receiptPlan == null || s.Adapter(receiptPlan) == null || s.Adapter(receiptPlan).Ignore))
                    Forget();
                string info = Rules.Explain(r);
                if (n == null && chosenNic == "" && s.Cards.Any(x => x.Eligible && x.Up && x.Defaults == 1))
                    info = "检测到虚拟网卡，请在下方确认目标 TUN";
                if (n == null && s.DirectOnly(a))
                    info = "拨号默认路由生效，未选中 TUN";
                routeResult.Text = info + "  ·  /0 样本 " + s.Best.Count + "，跳过 " + s.Skipped + "  ·  网页未测试" + (n == null ? "" : "\r\n" + n.Alias + "  ·  当前 IPv4 下一跳 " + (n.Gateway == "" ? "无" : n.Gateway.Split('/')[0]) + "  ·  IgnoreDefaultRoutes = " + (n.Ignore ? "Enabled" : "Disabled"));
                string action = active ? "管理中" : "仅诊断";
                if (active)
                    action = Manage(s, a, r);
                if (!active && manager.Dirty)
                    action = "暂停  ·  有待恢复记录";
                status.Text = action + "  ·  " + (s.Active(a) != null ? "正在使用 " + a.Ras + " 拨号，" : "") + info;
                lastReport = "Campus 2.1\r\nPPPoE 活动=" + (s.Active(a) != null) + "，IPv4 默认路由数=" + s.Total + "，有效样本=" + s.Best.Count + "，跳过=" + s.Skipped + "\r\nTUN 匹配=" + (n != null) + "，IPv4 Ignore=" + (n == null ? "未知" : n.Ignore.ToString()) + "，决策=" + r + "，管理=" + active + "，代理同步=" + a.Proxy + "，待恢复=" + (manager.Current != null) + "\r\n仅本地选路，网页未测试";
                Store.Log(r.ToString() + " " + (active ? "ACTIVE" : "PAUSE"));
            }
            catch (Exception e)
            {
                if (v == version && !exit)
                {
                    gate.Reset();
                    lastReport = "";
                    status.Text = "检查失败，已停止本轮写入  ·  错误码 " + Code(e);
                    Store.Log("CHECK " + Code(e));
                    if (manager.Dirty)
                        Pause();
                }
            }
            finally
            {
                checking = false;
            }
        }

        Plan receiptPlan;
        string ReceiptKey(Snapshot s)
        {
            return receiptPlan == null ? "" : s.Key(receiptPlan);
        }

        string Manage(Snapshot s, Plan a, RouteState r)
        {
            if (Store.Conflict() || manager.Dirty)
            {
                Pause();
                return "并发管理或待恢复记录，已暂停";
            }

            if (r != RouteState.Repair || !a.Fix)
                gate.Reset();
            if (s.Active(a) == null)
            {
                gate.Reset();
                return "等待原拨号恢复";
            }

            bool tunnel = r == RouteState.Normal || r == RouteState.Already;
            if (tunnel || a.Fix && r == RouteState.Repair)
            {
                if (tunnel && manager.Current != null && !manager.Restore(false))
                {
                    Pause();
                    return "拨号代理冲突，已暂停";
                }

                if (tunnel && a.Proxy && manager.Legacy)
                {
                    var old = Internet.Read(a.Ras);
                    if (!legacyValue.Same(old))
                    {
                        Pause();
                        return "拨号现值改变，已暂停";
                    }

                    var verify = Rules.Route(Native.Read(), a);
                    if (verify != RouteState.Normal && verify != RouteState.Already)
                        return "出口正在变化";
                    manager.Set(a, old, old.Direct(), true);
                    manager.Legacy = false;
                }

                if (a.Fix && r == RouteState.Repair)
                {
                    if (gate.Ready(s.Key(a), s.Adapter(a).Id, DateTime.UtcNow))
                    {
                        Repair(s.Key(a), a.Copy());
                        return "等待修复确认";
                    }

                    if (gate.Blocked)
                        return "已停止重试，请检查客户端并重新应用";
                    return "等待客户端自行恢复";
                }

                return "TUN 优先";
            }

            if (!a.Proxy)
                return "TUN 监测中";
            var lan = Internet.Read(null);
            var current = Internet.Read(a.Ras);
            if (!manager.Safe(a, current) || Native.Policy() || manager.Legacy && (legacyValue == null || !legacyValue.Same(current)) && manager.Current == null)
            {
                Pause();
                return "拨号配置已变，已暂停";
            }

            int num = int.Parse(a.Port), pid;
            var owner = Native.Detect(num, out pid);
            if (lan.On && owner == a.Owner && pid != 0)
                probeResult.Text = Path.GetFileName(owner) + "  ·  PID " + pid + "  ·  已监听。若客户端已退出但监听和开关仍在，请用下方直连按钮。";
            string dec = Rules.Sync(a, lan, num, owner);
            if (dec == "off")
            {
                if (manager.Current != null && !manager.Restore(false))
                {
                    Pause();
                    return "代理恢复冲突";
                }

                if (manager.Legacy && current.On && manager.Current == null && legacyValue.Same(current))
                {
                    var fresh = Internet.Read(null);
                    if (!fresh.Simple || fresh.On)
                        return "常规代理已变化";
                    manager.Set(a, current, current.Direct(), true);
                }

                manager.Legacy = false;
                return "常规代理关闭，拨号直连";
            }

            if (dec != "on")
            {
                probeResult.Text = dec;
                // A positive conflict invalidates the old listener. An unreadable setting is not a switch-off.
                if (manager.Current != null && lan.Simple && lan.On && ((lan.LocalPort() != 0 && lan.LocalPort() != num) || (owner != "" && owner != a.Owner)))
                {
                    if (!manager.Restore(false))
                    {
                        Pause();
                        return "代理恢复冲突，已暂停";
                    }
                }

                return dec;
            }

            if (!s.DirectOnly(a))
                return "出口不唯一，暂停代理同步";
            if (manager.Current != null)
                return "拨号代理同步中，协议未测试";
            var check = Native.Read();
            if (!check.DirectOnly(a) || s.Active(a).Session != check.Active(a).Session || !lan.Same(Internet.Read(null)) || Native.Detect(num, out pid) != a.Owner)
                return "环境变化，暂不写入";
            manager.Set(a, current, current.Local(num), manager.Legacy);
            manager.Legacy = false;
            return "已同步拨号代理，协议未测试";
        }

        async void Repair(string key, Plan a)
        {
            repairing = true;
            int v = version;
            var token = run.Token;
            var h = new Assistant();
            try
            {
                var fresh = Native.Read();
                if (!active || fresh.Key(a) != key || Rules.Route(fresh, a) != RouteState.Repair)
                    return;
                if (!Visible)
                    ShowWindow();
                if (!Ask("确认两次选路异常。是否为 " + fresh.Adapter(a).Alias + " 启动本次 UAC 修复？\n只修改 IPv4 运行时标志，可能短暂断网。选择否将停止重试。"))
                {
                    gate.Blocked = true;
                    return;
                }

                if (token.IsCancellationRequested)
                    return;
                int result = await Task.Run(() => h.Start(key, token), token);
                if (v != version || exit)
                    return;
                if (result == 1 || result == 3)
                {
                    Forget();
                    receipt = h;
                    receiptPlan = a;
                    h = null;
                }

                gate.Blocked = result != 1;
                Say(result == 1 ? "标志已恢复，默认路由已选中目标 TUN，网页未测试。" : result == 3 ? "标志已恢复，路径尚未选中 TUN，停止重试。" : "授权取消、环境变化或核验失败，停止重试。");
            }
            catch (Exception e)
            {
                if (v == version && !exit)
                {
                    gate.Blocked = true;
                    Say("授权取消或修复失败，已停止重试。错误码 " + Code(e));
                }
            }
            finally
            {
                if (h != null)
                    h.Dispose();
                repairing = false;
                Signal();
            }
        }
    }
}
