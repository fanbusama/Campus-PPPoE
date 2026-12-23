using System;
using System.Threading;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("Campus 拨号网络助手")]
[assembly: AssemblyVersion("2.1.0.0")]
namespace Campus
{
    class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if (args.Length != 0)
                    return Assistant.Run(args);
                if (Assistant.IsAdmin())
                {
                    MessageBox.Show("请用普通权限打开 Campus。只有 TUN 修复助手需要 UAC。");
                    return 1;
                }

                bool first;
                using (var mutex = new Mutex(true, @"Local\Campus21." + System.Security.Principal.WindowsIdentity.GetCurrent().User.Value, out first))
                {
                    if (!first)
                    {
                        MessageBox.Show("Campus 已运行，请双击托盘图标打开。");
                        return 1;
                    }

                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                    Application.Run(new Window());
                }

                return 0;
            }
            catch (Exception e)
            {
                if (args.Length == 0)
                    MessageBox.Show("无法继续。请检查本地配置与权限，错误码 " + e.HResult, "Campus 2.1");
                return 1;
            }
        }
    }
}
