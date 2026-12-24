using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace DpiFinder
{
    static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        internal static readonly int ShowMessage = RegisterWindowMessage("DpiFinder.Show");
        static MainForm main; static bool crashed;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first; Mutex mutex;
            try { mutex = new Mutex(true, "DpiFinder.SingleInstance", out first); }
            catch (UnauthorizedAccessException)
            {
                MessageBox.Show("程序已经以管理员身份在运行。请在任务栏或右下角的托盘图标里找到它。", "DPI Finder"); return;
            }
            using (mutex)
            {
                // 以管理员身份重开时，等原来的实例退出
                if (!first && args.Contains("--again")) try { first = mutex.WaitOne(10000); } catch (AbandonedMutexException) { first = true; }
                if (!first) { PostMessage(new IntPtr(0xFFFF), ShowMessage, IntPtr.Zero, IntPtr.Zero); return; }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Crash(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception);
                main = new MainForm(Store.Load(Store.DefaultPath), args.Contains("--tray"));
                if (args.Contains("--again")) main.Shown += delegate { main.BeginInvoke(new Action(main.MeasureTurn)); };
                main.Monitor.Attach();      // 放在最后：之后再出错也能恢复指针速度
#if DEBUG
                DebugBot.Attach(main, args);
#endif
                Application.Run(main);
            }
        }

        /// <summary>出错时先恢复用户的指针设置，再说明情况并退出。</summary>
        static void Crash(Exception e)
        {
            if (crashed) return;
            crashed = true;
            try { if (main != null) main.Monitor.Dispose(); } catch (Exception) { }
            string file = Path.Combine(Path.GetDirectoryName(Store.DefaultPath), "error.txt");
            try { File.WriteAllText(file, DateTime.Now + "\r\n" + e); } catch (Exception) { file = null; }
            MessageBox.Show("程序出错，需要关闭。已做完的成绩都还在，指针速度也已恢复。" + (file != null ? "\n\n错误信息保存在：\n" + file : "") + "\n\n" + (e != null ? e.Message : ""), "DPI Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Environment.Exit(1);
        }

        internal static bool IsAdmin { get {
#if DEBUG
            if (Native.OnWine) return false;      // Wine 总是管理员，测试时当作普通用户
#endif
            using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } }

        /// <summary>以管理员身份重开，并回到“在游戏里测一圈”。用户在系统提示里选“否”时什么也不做。</summary>
        internal static void Elevate()
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--again") { Verb = "runas", UseShellExecute = true }); }
            catch (Win32Exception) { return; }
            main.Quit();
        }
    }
}
