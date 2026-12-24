using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DpiFinder
{
    static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        internal static readonly int ShowMessage = RegisterWindowMessage("DpiFinder.Show");

        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (new Mutex(true, "DpiFinder.SingleInstance", out first))
            {
                if (!first) { PostMessage(new IntPtr(0xFFFF), ShowMessage, IntPtr.Zero, IntPtr.Zero); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var main = new MainForm(Store.Load(Store.DefaultPath), args.Contains("--tray"));
#if DEBUG
                DebugBot.Attach(main, args);
#endif
                Application.Run(main);
            }
        }
    }
}
