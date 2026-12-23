using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace Campus
{
    partial class Window : Form
    {
        readonly bool preview, dark;
        readonly float scale;
        readonly Color paper, ink, soft, accent, canvas, field;
        Panel top, body, foot;
        Label title, status, checkTime, applied, probeResult, routeResult, notice;
        TextBox port, help, nicHelp;
        CheckBox follow, fix, auto;
        ComboBox plans, ras, nics;
        Button test, apply, pause;
        NotifyIcon tray;
        ToolStripMenuItem menuPlans;
        Settings settings;
        Manager manager;
        Plan selected
        {
            get
            {
                return settings.Plans[settings.Selected];
            }
        }

        bool loading, active, exit, hidden, modal, checking, repairing, suspended;
        int version;
        string draftOwner = "", chosenNic = "", chosenRas = "", chosenEntry = "", lastReport = "";
        Snapshot snapshot;
        System.Windows.Forms.Timer timer;
        readonly Gate gate = new Gate();
        CancellationTokenSource scan = new CancellationTokenSource(), run = new CancellationTokenSource();
        Assistant receipt;
        IntPtr routeEvent;
        Native.Changed routeCallback;
        AutoResetEvent dialEvent;
        RegisteredWaitHandle registered;
        DateTime next = DateTime.MinValue;
        int pending;
        static bool Dark()
        {
            return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1)) == 0;
        }

        int D(int x)
        {
            return (int)Math.Round(x * scale);
        }

        public Window(bool simulate = false, float zoom = 0, bool night = false)
        {
            preview = simulate;
            dark = preview ? night : Dark();
            using (var g = CreateGraphics())
                scale = zoom > 0 ? zoom : g.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            Font = new Font("Microsoft YaHei UI", D(14), FontStyle.Regular, GraphicsUnit.Pixel);
            Text = "Campus 2.1  ·  拨号网络助手";
            StartPosition = FormStartPosition.CenterScreen;
            canvas = dark ? Color.FromArgb(21, 28, 38) : Color.FromArgb(241, 245, 249);
            paper = dark ? Color.FromArgb(31, 41, 55) : Color.White;
            ink = dark ? Color.WhiteSmoke : Color.FromArgb(19, 38, 58);
            soft = dark ? Color.FromArgb(193, 206, 221) : Color.FromArgb(71, 93, 114);
            accent = dark ? Color.FromArgb(86, 215, 190) : Color.FromArgb(0, 112, 101);
            field = dark ? Color.FromArgb(43, 55, 71) : Color.FromArgb(247, 249, 252);
            BackColor = canvas;
            ForeColor = ink;
            settings = preview ? Settings.New() : Store.Load<Settings>("plans.dat") ?? Settings.New();
            if (!preview)
                manager = new Manager();
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var area = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(area.Width, D(740)), Math.Min(area.Height, D(510)));
            Size = new Size(Math.Min(area.Width, D(900)), Math.Min(area.Height, D(855)));
            top = new Panel
            {
                Dock = DockStyle.Top,
                BackColor = paper,
                Height = D(105)
            };
            foot = new Panel
            {
                Dock = DockStyle.Bottom,
                BackColor = paper,
                Height = D(81)
            };
            body = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = canvas
            };
            Controls.AddRange(new Control[] { body, foot, top });
            title = TextAt(top, "Campus   /   2.1", 22, 11, 225, 30, accent, 20, true);
            checkTime = TextAt(top, "等待首次检查", 220, 15, 250, 24, soft);
            var refresh = Btn(top, "立即检查", 0, 11, 102, Request);
            var copy = Btn(top, "复制脱敏诊断", 0, 11, 134, Copy);
            status = TextAt(top, "仅诊断  ·  正在检查本机网络", 22, 49, 650, 49, ink, 16, true);
            Action header = delegate
            {
                copy.Left = top.Width - D(154);
                refresh.Left = copy.Left - D(111);
                status.Width = top.Width - D(40);
                checkTime.Width = refresh.Left - checkTime.Left - D(6);
            };
            top.Resize += delegate
            {
                header();
            };
            header();
            int y = 14;
            var box = Card(y, 166);
            y += 178;
            TextAt(box, "连接与客户端", 18, 8, 170, 26, ink, 15, true);
            applied = TextAt(box, "", 189, 8, 480, 26, accent);
            TextAt(box, "拨号连接", 18, 42, 100, 28, soft);
            ras = Combo(box, 128, 42, 277);
            Btn(box, "刷新连接", 417, 39, 105, Request);
            auto = Check(box, "登录时启动", 538, 42, 140);
            auto.Checked = !preview && Store.Auto();
            TextAt(box, "客户端方案", 18, 82, 108, 28, soft);
            plans = Combo(box, 128, 82, 184);
            Btn(box, "新建", 323, 79, 74, () => EditPlan(0));
            Btn(box, "另存为", 404, 79, 81, () => EditPlan(1));
            Btn(box, "重命名", 492, 79, 84, () => EditPlan(2));
            Btn(box, "删除", 583, 79, 78, () => EditPlan(3));
            follow = Check(box, "跟随系统代理", 18, 123, 156);
            fix = Check(box, "修复 TUN 默认路由", 185, 123, 205);
            Btn(box, "仅诊断", 402, 119, 98, () =>
            {
                Pause();
                follow.Checked = fix.Checked = false;
            });
            Btn(box, "保存草稿", 510, 119, 115, SaveDraft);
            var pc = Card(y, 235);
            y += 247;
            TextAt(pc, "本地代理端口", 18, 8, 175, 27, ink, 15, true);
            var verify = Btn(pc, "验证 HTTP（可选）", 492, 5, 173, VerifyHttp);
            verify.Height = D(29);
            TextAt(pc, "127.0.0.1", 18, 43, 100, 29, soft, 15, true);
            port = new TextBox
            {
                AccessibleName = "本地代理端口",
                BackColor = field,
                ForeColor = ink,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", D(18), FontStyle.Regular, GraphicsUnit.Pixel)
            };
            Place(pc, port, 126, 43, 140, 31);
            test = Btn(pc, "检测端口", 277, 40, 103, Detect);
            Btn(pc, "重新读取系统代理", 389, 40, 163, ReadLan);
            Btn(pc, "修改方案", 560, 40, 105, () =>
            {
                port.Focus();
                port.SelectAll();
            });
            help = Hint(pc, 82, 109);
            probeResult = TextAt(pc, "", 18, 193, 650, 38, accent);
            var nc = Card(y, 198);
            y += 210;
            TextAt(nc, "TUN 虚拟网卡", 18, 9, 230, 25, ink, 15, true);
            nics = Combo(nc, 18, 43, 404);
            Btn(nc, "刷新", 433, 40, 84, Request);
            Btn(nc, "帮我识别", 526, 40, 119, Identify);
            nicHelp = Hint(nc, 80, 75);
            nicHelp.Text = "打开客户端的虚拟网卡（TUN）模式，点击“刷新”，选择该客户端创建的网卡。\r\n不确定时点击“帮我识别”，按提示手动关闭再开启 TUN，对比变化。切换时可能短暂断网。\r\n请勿选择校园网拨号、以太网、WLAN、Tailscale 或其他 VPN 网卡。";
            routeResult = TextAt(nc, "", 18, 155, 660, 39, accent);
            var ec = Card(y, 59);
            y += 73;
            Btn(ec, "暂停并恢复拨号直连", 18, 12, 198, Emergency);
            Btn(ec, "恢复原固定代理", 228, 12, 163, RestoreLegacy);
            Btn(ec, "处理未完成的恢复", 403, 12, 197, Recover);
            body.AutoScrollMinSize = new Size(D(682), D(y));
            Action layout = delegate
            {
                foreach (Panel c in body.Controls)
                    c.Width = Math.Max(D(672), body.Width - D(30) - SystemInformation.VerticalScrollBarWidth);
                foreach (Control c in new Control[]
                {
                    help,
                    probeResult,
                    nicHelp,
                    routeResult,
                    applied
                }

                )
                    c.Width = c.Parent.Width - c.Left - D(15);
                FitHints();
            };
            body.Resize += delegate
            {
                layout();
            };
            notice = TextAt(foot, "首次仅检查。编辑会暂停管理，应用前请确认拨号和网卡。", 20, 3, 680, 32, soft);
            apply = Btn(foot, "保存并应用", 20, 39, 144, Apply, true);
            pause = Btn(foot, "暂停管理", 176, 39, 120, () =>
            {
                if (active)
                    Pause();
                else
                    Resume();
            });
            Btn(foot, "撤销本工具变更", 308, 39, 168, Undo);
            Btn(foot, "退出", 488, 39, 97, Quit);
            notice.Width = foot.Width - D(40);
            foot.Resize += delegate
            {
                notice.Width = foot.Width - D(40);
            };
            plans.SelectedIndexChanged += delegate
            {
                if (!loading && plans.SelectedIndex >= 0)
                    Switch(plans.SelectedIndex);
            };
            ras.SelectedIndexChanged += delegate
            {
                if (loading)
                    return;
                var d = ras.SelectedItem as Dial;
                chosenRas = d == null ? "" : d.Name;
                chosenEntry = d == null ? "" : d.Entry;
                Edited();
            };
            nics.SelectedIndexChanged += delegate
            {
                if (loading)
                    return;
                var n = nics.SelectedItem as Nic;
                chosenNic = n == null ? "" : n.Binding;
                Edited();
            };
            port.TextChanged += delegate
            {
                if (loading)
                    return;
                draftOwner = "";
                Edited();
                PortHint();
            };
            follow.CheckedChanged += delegate
            {
                if (!loading)
                {
                    Edited();
                    PortHint();
                }
            };
            fix.CheckedChanged += delegate
            {
                if (!loading)
                    Edited();
            };
            auto.CheckedChanged += delegate
            {
                if (loading || preview)
                    return;
                try
                {
                    Store.Auto(auto.Checked);
                    Say(auto.Checked ? "已启用当前用户登录自启，启动后仅诊断。" : "已关闭登录自启。");
                }
                catch
                {
                    loading = true;
                    auto.Checked = !auto.Checked;
                    loading = false;
                    Say("自启设置冲突或不可写，未更改。");
                }
            };
            LoadPlan();
            layout();
            if (preview)
                return;
            MakeTray();
            Shown += delegate
            {
                if (manager.Dirty)
                    Say("发现上次未恢复的拨号设置。请点击“处理未完成的恢复”。");
                if (Store.Conflict())
                    Say("发现其他 Campus 实例，请先退出旧版。");
                Subscribe();
                Request();
            };
            FormClosing += delegate (object sender, FormClosingEventArgs e)
            {
                if (!exit && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                    if (!hidden)
                    {
                        tray.ShowBalloonTip(4500, "Campus 正在托盘中", "双击托盘图标可重新打开窗口。", ToolTipIcon.Info);
                        hidden = true;
                    }
                }
            };
            FormClosed += delegate
            {
                Unsubscribe();
            };
        }

        void FitHints()
        {
            if (help == null || nicHelp == null || help.Parent == null || body.Controls.Count < 4)
                return;
            int last = D(14);
            foreach (Panel card in body.Controls)
            {
                card.Top = last + body.AutoScrollPosition.Y;
                if (card == help.Parent || card == nicHelp.Parent)
                {
                    var t = card == help.Parent ? help : nicHelp;
                    var l = t == help ? probeResult : routeResult;
                    int h = TextRenderer.MeasureText(t.Text, t.Font, new Size(Math.Max(10, t.Width - D(8)), 10000), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
                    t.Height = Math.Max(h + D(8), D(t == help ? 95 : 70));
                    l.Top = t.Bottom + D(2);
                    card.Height = l.Bottom + D(7);
                }

                last += card.Height + D(12);
            }

            body.AutoScrollMinSize = new Size(D(680), last);
        }

        void Place(Control parent, Control c, int x, int y, int w, int h)
        {
            c.SetBounds(D(x), D(y), D(w), D(h));
            parent.Controls.Add(c);
        }

        Panel Card(int y, int h)
        {
            var c = new Panel
            {
                BackColor = paper
            };
            Place(body, c, 14, y, 713, h);
            return c;
        }

        Label TextAt(Control parent, string text, int x, int y, int w, int h, Color color, int size = 14, bool bold = false)
        {
            var l = new Label
            {
                Text = text,
                UseMnemonic = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = color,
                Font = new Font("Microsoft YaHei UI", D(size), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel)
            };
            Place(parent, l, x, y, w, h);
            return l;
        }

        TextBox Hint(Control p, int y, int h)
        {
            var t = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                WordWrap = true,
                BorderStyle = BorderStyle.None,
                ForeColor = soft,
                BackColor = paper,
                ShortcutsEnabled = true
            };
            Place(p, t, 18, y, 665, h);
            return t;
        }

        ComboBox Combo(Control p, int x, int y, int w)
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = field,
                ForeColor = ink,
                DropDownWidth = D(460),
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = D(23)
            };
            c.DrawItem += delegate (object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= c.Items.Count)
                    return;
                bool focus = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                var bg = focus ? accent : field;
                using (var brush = new SolidBrush(bg))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), c.Font, e.Bounds, focus ? (dark ? canvas : Color.White) : ink, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                e.DrawFocusRectangle();
            };
            Place(p, c, x, y, w, 29);
            return c;
        }

        CheckBox Check(Control p, string label, int x, int y, int w)
        {
            var c = new CheckBox
            {
                Text = label,
                ForeColor = ink
            };
            Place(p, c, x, y, w, 29);
            return c;
        }

        Button Btn(Control p, string label, int x, int y, int w, Action action, bool primary = false)
        {
            var b = new Button
            {
                Text = label,
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? accent : field,
                ForeColor = primary ? (dark ? canvas : Color.White) : ink,
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = dark ? Color.FromArgb(69, 83, 98) : Color.FromArgb(212, 222, 230);
            b.Click += delegate
            {
                Guard(action);
            };
            Place(p, b, x, y, w, 33);
            return b;
        }

        void Guard(Action f)
        {
            try
            {
                f();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        void Fail(Exception e)
        {
            Pause();
            Say("已暂停，请检查权限或网络状态。错误码 " + Code(e));
            Store.Log("ERROR " + Code(e));
        }

        static int Code(Exception e)
        {
            var w = e as System.ComponentModel.Win32Exception;
            return w == null ? e.HResult : w.NativeErrorCode;
        }

        void Say(string s)
        {
            notice.Text = s;
        }

        bool Ask(string s)
        {
            bool old = modal;
            modal = true;
            try
            {
                return MessageBox.Show(this, s, "Campus 2.1", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }
            finally
            {
                modal = old;
            }
        }

        void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        void MakeTray()
        {
            var m = new ContextMenuStrip();
            m.Items.Add("打开主窗口", null, delegate
            {
                ShowWindow();
            });
            menuPlans = new ToolStripMenuItem("切换方案");
            m.Items.Add(menuPlans);
            m.Opening += delegate
            {
                menuPlans.DropDownItems.Clear();
                for (int i = 0; i < settings.Plans.Count; i++)
                {
                    int j = i;
                    var mi = new ToolStripMenuItem(settings.Plans[i].Name)
                    {
                        Checked = i == settings.Selected
                    };
                    mi.Click += delegate
                    {
                        ShowWindow();
                        Guard(() => Switch(j));
                    };
                    menuPlans.DropDownItems.Add(mi);
                }
            };
            m.Items.Add("立即检查", null, delegate
            {
                Request();
            });
            m.Items.Add("暂停管理", null, delegate
            {
                Pause();
            });
            m.Items.Add("恢复管理", null, delegate
            {
                ShowWindow();
                Guard(Resume);
            });
            m.Items.Add("退出", null, delegate
            {
                ShowWindow();
                Guard(Quit);
            });
            tray = new NotifyIcon
            {
                Text = "Campus 2.1  ·  拨号网络助手",
                Icon = Icon,
                ContextMenuStrip = m,
                Visible = true
            };
            tray.DoubleClick += delegate
            {
                ShowWindow();
            };
        }

        void LoadPlan()
        {
            loading = true;
            plans.Items.Clear();
            foreach (var p in settings.Plans)
                plans.Items.Add(p.Name);
            plans.SelectedIndex = settings.Selected;
            var a = selected;
            chosenNic = a.Tun;
            chosenRas = a.Ras;
            chosenEntry = a.Entry;
            draftOwner = a.Owner;
            port.Text = a.Port;
            follow.Checked = a.Proxy;
            fix.Checked = a.Fix;
            string first = a.Kind == "EternalNetwork" ? "① 打开 EternalNetwork → 设置 → 高级选项 → 代理端口，查看当前监听端口。" : a.Kind == "FlClash" ? "① 在 FlClash 设置中查找‘混合端口 / Mixed Port’或‘HTTP 端口’。不同版本菜单位置可能不同。" : "① 打开代理客户端，找到 HTTP 端口或混合端口（Mixed Port）。";
            help.Text = first + "\r\n② 如果显示 127.0.0.1:18800，只填 18800。请勿填写纯 SOCKS 端口、控制端口或订阅链接。\r\n③ 开启客户端，点击“检测端口”。确认监听程序和端口正确后，点击“保存并应用”。\r\n只使用 TUN 修复可以留空。端口用于系统代理同步，TUN 网卡请在下方选择。";
            if (snapshot != null)
                Populate(snapshot);
            loading = false;
            PortHint();
            FitHints();
            Effective();
        }

        void PortHint()
        {
            int n;
            var err = Rules.Port(port.Text, !follow.Checked, out n);
            test.Enabled = err == "" && n != 0;
            probeResult.Text = err != "" ? err : n == 0 ? "仅使用 TUN 可留空，无需检测端口。" : draftOwner == "" ? "未检测  ·  只检查本机监听，不访问网站。" : "已绑定 " + Path.GetFileName(draftOwner) + "  ·  HTTP 协议未确认";
        }

        void Effective()
        {
            applied.Text = active ? "已生效  ·  " + selected.Name + "  /  " + (selected.Proxy ? "端口 " + selected.Port : "仅 TUN") : "未启用  ·  已存端口 " + (selected.Port == "" ? "空" : selected.Port);
            pause.Text = active ? "暂停管理" : "恢复管理";
        }

        void InvalidateWork()
        {
            version++;
            scan.Cancel();
            scan = new CancellationTokenSource();
            run.Cancel();
            run = new CancellationTokenSource();
            gate.Reset();
        }

        void Pause()
        {
            active = false;
            InvalidateWork();
            Effective();
            status.Text = "仅诊断  ·  已暂停管理";
            Say("已暂停后续写入，现有变更保留。需要还原请点击“撤销本工具变更”。");
        }

        void Edited()
        {
            if (active)
                Pause();
            else
                InvalidateWork();
            Say("正在编辑草稿，未应用。保存草稿不会启动管理。");
            Request();
        }

        Plan Draft()
        {
            var a = selected.Copy();
            a.Ras = chosenRas;
            a.Entry = chosenEntry;
            a.Tun = chosenNic;
            a.Port = port.Text.Trim();
            a.Proxy = follow.Checked;
            a.Fix = fix.Checked;
            a.Owner = draftOwner;
            return a;
        }

        void SaveDraft()
        {
            int n;
            var a = Draft();
            string error = Rules.Port(a.Port, !a.Proxy, out n);
            if (error != "")
            {
                Say(error);
                return;
            }

            Pause();
            settings.Plans[settings.Selected] = a;
            Store.Save("plans.dat", settings);
            Effective();
            Say("草稿已保存，管理处于暂停状态。");
        }

        bool Release()
        {
            Pause();
            if (!manager.Restore(false))
            {
                Say("旧方案的拨号变更未能恢复，已暂停。请检查连接或处理未完成的恢复。");
                return false;
            }

            manager.Legacy = false;
            return true;
        }

        void Switch(int index)
        {
            if (index == settings.Selected)
                return;
            try
            {
                if (!Release())
                    return;
                settings.Selected = index;
                Store.Save("plans.dat", settings);
                Say("已切换，请核实新方案后保存并应用。");
            }
            finally
            {
                LoadPlan();
                Request();
            }
        }

        string NameDialog(string initial)
        {
            using (var dlg = new Form
            {
                Text = "方案名称",
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(D(357), D(110)),
                Font = Font,
                BackColor = paper,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false
            }

            )
            {
                var t = new TextBox
                {
                    Text = initial,
                    MaxLength = 32
                };
                Place(dlg, t, 16, 15, 321, 30);
                var b = Btn(dlg, "确定", 231, 60, 105, () =>
                {
                    dlg.DialogResult = DialogResult.OK;
                }, true);
                dlg.AcceptButton = b;
                return dlg.ShowDialog(this) == DialogResult.OK ? t.Text.Trim() : "";
            }
        }

        void EditPlan(int op)
        {
            if (op == 1)
            {
                int n;
                string problem = Rules.Port(port.Text, !follow.Checked, out n);
                if (problem != "")
                {
                    Say(problem);
                    return;
                }
            }

            if (op == 3 && settings.Plans.Count == 1)
            {
                Say("至少保留一套方案。");
                return;
            }

            string name = op == 3 ? "" : NameDialog(op == 2 ? selected.Name : "");
            if (op != 3 && (name == "" || settings.Plans.Any(p => p.Name == name)))
            {
                Say("名称为空或已存在，未修改。");
                return;
            }

            if (op == 3 && !Ask("删除方案“" + selected.Name + "”并恢复该方案的自有拨号变更？"))
                return;
            if (!Release())
                return;
            if (op == 3)
            {
                settings.Plans.RemoveAt(settings.Selected);
                settings.Selected = 0;
            }
            else if (op == 2)
                selected.Name = name;
            else
            {
                var a = op == 0 ? new Plan() : Draft();
                a.Name = name;
                settings.Plans.Add(a);
                settings.Selected = settings.Plans.Count - 1;
            }

            Store.Save("plans.dat", settings);
            LoadPlan();
            Request();
        }
    }
}
