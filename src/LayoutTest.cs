using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Campus
{
    partial class Window
    {
        public void Render(string path)
        {
            status.Text = "仅诊断  ·  请选择已连接的 PPPoE 拨号";
            var s = new Snapshot();
            var d = new Dial
            {
                Name = "校园宽带",
                Ppp = true,
                Session = "test"
            };
            s.Dials.Add(d);
            Populate(s);
            routeResult.Text = "目标 TUN 未就绪或身份已变，请重新选择  ·  网页未测试";
            var scene = new Panel
            {
                Size = ClientSize,
                BackColor = BackColor,
                Font = Font,
                ForeColor = ForeColor
            };
            scene.Controls.AddRange(new Control[] { body, foot, top });
            scene.CreateControl();
            using (var bmp = new Bitmap(scene.Width, scene.Height))
            {
                scene.DrawToBitmap(bmp, scene.ClientRectangle);
                bmp.Save(path + ".png");
            }

            if (ras.SelectedIndex != 0 || plans.SelectedIndex != 0 || nics.SelectedIndex != 0)
                throw new Exception("combo selection");
            if (top.Controls.OfType<Button>().Any(b => b.Left < title.Right))
                throw new Exception("header overlap");
            if (body.HorizontalScroll.Visible)
                throw new Exception("horizontal overflow");
            foreach (var z in new[]
            {
                help,
                nicHelp
            }

            )
            {
                Console.WriteLine("Hint: " + z.Width + " x " + z.Height + "  last line bottom " + (z.GetPositionFromCharIndex(z.Text.Length - 1).Y + z.Font.Height));
                if (z.GetPositionFromCharIndex(z.Text.Length - 1).Y + z.Font.Height > z.Height)
                    throw new Exception("clipped");
            }

            if (help.Top <= port.Bottom || probeResult.Top < help.Bottom || routeResult.Top < nicHelp.Bottom)
                throw new Exception("overlap");
            if (port.Right >= test.Left || apply.Right >= pause.Left)
                throw new Exception("overlap");
            for (int i = 0; i < 3; i++)
            {
                settings.Selected = i;
                LoadPlan();
                if (!help.Text.Contains(i == 0 ? "EternalNetwork" : i == 1 ? "FlClash" : "代理客户端"))
                    throw new Exception("client");
                if (plans.Text != selected.Name || plans.SelectedIndex != i)
                    throw new Exception("wrong label");
                if (i == 1 && (port.Text != "" || test.Enabled))
                    throw new Exception("blank");
            }
        }
    }

    class LayoutTest
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            foreach (int z in new[]
            {
                100,
                125,
                150,
                175,
                200
            }

            )
            {
                using (var w = new Window(true, z / 100f, z == 150 || z == 200))
                {
                    w.Render("layout-" + z);
                    Console.WriteLine("PASS " + z + "%");
                }
            }
        }
    }
}
