#if DEBUG
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DpiFinder
{
    /// <summary>
    /// 仅用于调试版的模拟用户：用 SendInput 发出真实的系统鼠标事件，走完整条输入链路。
    /// 用法：DpiFinder.exe --bot desktop|fps|daily
    /// </summary>
    static class DebugBot
    {
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public int Type; public MOUSEINPUT M; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
        static void Send(int dx, int dy, uint flags) { SendInput(1, new[] { new INPUT { M = new MOUSEINPUT { Dx = dx, Dy = dy, Flags = flags } } }, Marshal.SizeOf(typeof(INPUT))); }
        static void Click() { Send(0, 0, 2); Send(0, 0, 4); }

        public static void Attach(MainForm main, string[] args)
        {
            int i = Array.IndexOf(args, "--bot");
            if (i < 0) return;
            string what = args[i + 1];
            main.Shown += delegate
            {
                var t = new Timer { Interval = 800 };   // 等主窗口焦点稳定，和真人点按钮的时机一致
                t.Tick += delegate { t.Stop(); if (what == "script") Script(main, args[i + 2]); else if (what == "details") main.ShowDetails(); else if (what == "daily") Daily(main); else Test(main, what == "fps" ? TestMode.Fps : TestMode.Desktop); };
                t.Start();
            };
        }

        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

        /// <summary>按脚本操作界面，格式如 "888,374 key:{ESC} 800,452"，每步间隔 1.5 秒。坐标相对主窗口客户区，按 96 DPI 计。</summary>
        static void Script(MainForm main, string script)
        {
            var steps = script.Split(' '); int n = 0;
            var t = new Timer { Interval = 1500 };
            t.Tick += delegate
            {
                if (n >= steps.Length) { t.Stop(); return; }
                string s = steps[n++];
                if (s.StartsWith("key:")) { SendKeys.Send(s.Substring(4)); return; }
                if (s == "wait") return;
                if (s != "click")
                {
                    var p = main.PointToScreen(new Point(int.Parse(s.Split(',')[0]) * main.DeviceDpi / 96, int.Parse(s.Split(',')[1]) * main.DeviceDpi / 96));
                    SetCursorPos(p.X, p.Y);
                }
                Click();
            };
            t.Start();
        }

        static void Test(MainForm main, TestMode mode)
        {
            var arena = main.RunTest(mode); var rnd = new Random(5);
            double fx = 0, fy = 0, wait = 0; int phase = 0; double tx = double.NaN;
            var t = new Timer { Interval = 10 };
            t.Tick += delegate
            {
                if (arena.IsDisposed || arena.State == ArenaForm.Phase.Done) { t.Stop(); return; }
                if (arena.State == ArenaForm.Phase.Ready) { if (++wait > 3) { wait = 0; Click(); } return; }
                if (arena.State == ArenaForm.Phase.Rate) { SendKeys.Send(arena.Gain * main.Store.Dpi > 1500 ? "3" : "2"); return; }
                if (arena.State != ArenaForm.Phase.Run) return;
                if (tx != arena.TX) { tx = arena.TX; phase = 0; }
                double g = arena.Gain, ex = (arena.TX - arena.X) / g, ey = (arena.TY - arena.Y) / g * (mode == TestMode.Fps ? -1 : 1), e = Math.Sqrt(ex * ex + ey * ey);
                if (e * g < arena.TSize * .4) { Click(); return; }
                // 手速有上限（慢速档吃亏），落点误差随计数距离减小而变大（快速档吃亏）
                double step = Math.Min(e * .45, 90) , noise = 1 + 6 / Math.Max(1, e);
                phase++;
                fx += ex / e * step + (rnd.NextDouble() - .5) * noise * 2; fy += ey / e * step + (rnd.NextDouble() - .5) * noise * 2;
                int dx = (int)Math.Round(fx), dy = (int)Math.Round(fy); fx -= dx; fy -= dy;
                if (dx != 0 || dy != 0) Send(dx, dy, 1);
            };
            t.Start();
        }

        static void Daily(MainForm main)
        {
            main.Monitor.Start(new[] { 8, 10, 12 }.ToList());
            var rnd = new Random(9); Point goal = Point.Empty; int pause = 0, n = 0;
            var pad = new Form { Text = "pad", FormBorderStyle = FormBorderStyle.None, Bounds = new Rectangle(0, 0, 1000, 700), StartPosition = FormStartPosition.Manual, TopMost = true };
            pad.Show();
            var t = new Timer { Interval = 10 };
            t.Tick += delegate
            {
                if (pause-- > 0) return;
                if (goal.IsEmpty) goal = new Point(rnd.Next(60, 940), rnd.Next(60, 640));
                var c = Cursor.Position; double ex = goal.X - c.X, ey = goal.Y - c.Y;
                if (Math.Abs(ex) < 4 && Math.Abs(ey) < 4) { Click(); goal = Point.Empty; pause = 5; if (++n == 150) { t.Stop(); pad.Close(); main.Store.Save(); } return; }
                Func<double, int> s = v => (int)(Math.Sign(v) * Math.Max(Math.Abs(v) < 1 ? 0 : 1, Math.Min(80, Math.Abs(v) * .4)));
                Send(s(ex), s(ey), 1);
            };
            t.Start();
        }
    }
}
#endif
