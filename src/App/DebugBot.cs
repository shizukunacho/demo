#if DEBUG
using System;
using System.Collections.Generic;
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
            if (what == "counts") { main.Shown += delegate { Counts(main); }; return; }
            if (Native.OnWine) Native.PointerAccel = new[] { 0, 0, 0 };   // Wine 会对 SendInput 的移动也做加速
            if (what == "human") { main.Shown += delegate { Human(main, args[i + 2] == "fps" ? TestMode.Fps : TestMode.Desktop); }; return; }
            main.Shown += delegate
            {
                var t = new Timer { Interval = 800 };   // 等主窗口焦点稳定，和真人点按钮的时机一致
                t.Tick += delegate { t.Stop(); if (what == "script") Script(main, args[i + 2]); else if (what == "details") main.ShowDetails(); else if (what == "daily") Daily(main); else if (what == "turn") Turn(main); else if (what == "bench") Bench(main); else if (what == "game") Listen(main); else if (what == "flood") Flood(main, args[i + 2] == "fps" ? TestMode.Fps : TestMode.Desktop); else if (what == "crash") { main.Monitor.Start(new[] { 8, 12, 14 }.ToList()); After(4000, () => { throw new InvalidOperationException("测试用的错误"); }); } else if (what == "soak") Soak(main); else if (what == "quit") { main.RunTest(TestMode.Fps); After(2500, main.Quit); } else Test(main, what == "fps" ? TestMode.Fps : TestMode.Desktop); };
                t.Start();
            };
        }

        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

        /// <summary>常驻检查：快进 10 万次定时检查（约 2.3 天），比较前后的句柄、画图对象和内存。之后保持监测，由外部脚本量 CPU 占用。</summary>
        static void Soak(MainForm main)
        {
            main.Monitor.Start(new[] { 8, 10, 12 }.ToList());
            Func<string> use = () =>
            {
                using (var p = System.Diagnostics.Process.GetCurrentProcess())
                    return string.Format("{0} {1} {2} {3}", p.HandleCount, GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 1), GC.GetTotalMemory(true) / 1024);
            };
            for (int k = 0; k < 2000; k++) main.Monitor.TickNow();       // 先预热
            string before = use(); double t0 = RawMouse.Now; int peak = 0;
            for (int k = 0; k < 100000; k++)
            {
                main.Monitor.TickNow();
                if (k % 5000 == 0) using (var p = System.Diagnostics.Process.GetCurrentProcess()) peak = Math.Max(peak, p.HandleCount);
            }
            double each = (RawMouse.Now - t0) / 100000;
            System.IO.File.WriteAllText("soak.txt", string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} {2} {3:0.000}", before, use(), peak, each));
        }
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);

        static void After(int ms, Action a) { var t = new Timer { Interval = ms }; t.Tick += delegate { t.Stop(); a(); }; t.Start(); }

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
                    var p = main.PointToScreen(new Point((int)(int.Parse(s.Split(',')[0]) * Ui.Scale(main)), (int)(int.Parse(s.Split(',')[1]) * Ui.Scale(main))));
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
                if (arena.IsDisposed || arena.State == ArenaForm.Phase.Done)
                {
                    t.Stop(); var p = arena.PaintMs.OrderBy(v => v).ToArray();
                    System.IO.File.WriteAllText("paint.txt", string.Format("{0} frames, median {1:0.0} ms, 95% {2:0.0} ms", p.Length, p[p.Length / 2], p[p.Length * 95 / 100]));
                    return;
                }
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

        /// <summary>动作接近真人的模拟用户：反应、平滑的大幅移动、修正；太慢会抬鼠标，太快会冲过头。</summary>
        static void Human(MainForm main, TestMode mode)
        {
            var rnd = new Random(11); ArenaForm arena = null;
            double tx = double.NaN, wait = RawMouse.Now + 2500, fx = 0, fy = 0, t0 = 0, dur = 0, gx = 0, gy = 0, px = 0, py = 0; int stage = 0;
            var t = new Timer { Interval = 5 };
            t.Tick += delegate
            {
                double now = RawMouse.Now;
                if (now < wait) return;
                if (arena == null) { arena = main.RunTest(mode); wait = now + 1500; return; }
                if (arena.IsDisposed || arena.State == ArenaForm.Phase.Done) { t.Stop(); return; }
                double speed = Math.Log(arena.Gain * (mode == TestMode.Fps ? 1 / .1 : main.Store.Dpi / 1130), 2);   // 相对舒适速度的倍数（log2）
                if (arena.State == ArenaForm.Phase.Ready) { Click(); wait = now + 60; return; }
                if (arena.State == ArenaForm.Phase.Rate) { SendKeys.Send(speed < -.8 ? "1" : speed > .8 ? "3" : "2"); wait = now + 700; return; }
                if (arena.State != ArenaForm.Phase.Run) return;
                double g = arena.Gain, ex = arena.TX - arena.X, ey = arena.TY - arena.Y, e = Math.Sqrt(ex * ex + ey * ey);
                if (tx != arena.TX) { tx = arena.TX; stage = 0; dur = 0; wait = now + 150 + rnd.Next(60); return; }
                if (dur == 0)
                {
                    if (e < arena.TSize * .38) { Click(); wait = now + 40; return; }
                    // 本段移动瞄准的比例：大幅移动略欠，快速档容易冲过头；慢速档的长距离要分两次
                    double full = mode == TestMode.Fps ? 45 : arena.ClientSize.Width * .7, hand = e / full * Math.Pow(2, -speed);
                    double aim = stage > 0 ? 1 + (rnd.NextDouble() - .5) * .3 : hand > .95 ? .55 : .96 + .07 * speed + .05 * Gauss(rnd);
                    double side = stage > 0 ? 0 : .03 * Gauss(rnd);
                    gx = ex * aim - ey * side; gy = ey * aim + ex * side; px = py = 0; t0 = now;
                    dur = stage > 0 ? 130 + 40 * rnd.NextDouble() : 230 + 260 * Math.Min(1.4, hand); stage++;
                }
                double u = Math.Min(1, (now - t0) / dur), m = u * u * u * (10 - 15 * u + 6 * u * u);
                fx += (gx * m - px) / g; fy += (gy * m - py) / g * (mode == TestMode.Fps ? -1 : 1); px = gx * m; py = gy * m;
                int dx = (int)Math.Round(fx), dy = (int)Math.Round(fy); fx -= dx; fy -= dy;
                if (dx != 0 || dy != 0) Send(dx, dy, 1);
                if (u >= 1) { bool clutch = Math.Sqrt((arena.TX - arena.X) * (arena.TX - arena.X) + (arena.TY - arena.Y) * (arena.TY - arena.Y)) > e * .3; dur = 0; wait = now + (clutch ? 190 : 45); }
            };
            t.Start();
        }
        /// <summary>核对发出的计数与 Raw Input 收到的是否一致，分别在加速开和关时测。</summary>
        static void Counts(MainForm main)
        {
            int got = 0, n = 0; string log = "";
            main.Mouse.Input += e => got += e.Dx;
            var t = new Timer { Interval = 60 };
            t.Tick += delegate
            {
                if (n == 0) Native.PointerAccel = new[] { 6, 10, 1 };
                if (n == 45) { log += "加速开：发出 800，收到 " + got + "\n"; got = 0; Native.PointerAccel = new[] { 0, 0, 0 }; }
                if (n == 95) { t.Stop(); System.IO.File.WriteAllText("counts.txt", log + "加速关：发出 800，收到 " + got + "\n"); }
                if (n % 50 < 40) Send(20, 0, 1);
                n++;
            };
            t.Start();
        }
        static double Gauss(Random r) { return Stats.Gauss(r); }

        /// <summary>只打开测量窗口，由外部脚本在另一个程序的窗口里转圈，和真实使用一样。</summary>
        static void Listen(MainForm main)
        {
            var f = new TurnForm(main.Mouse, main.Store.Dpi) { StartPosition = FormStartPosition.CenterScreen }; int all = 0;
            main.Mouse.Input += e => all += Math.Abs(e.Dx);
            var t = new Timer { Interval = 300 };
            t.Tick += delegate { System.IO.File.WriteAllText("game.txt", string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.00} cm, {1} counts received", f.Cm, all)); };
            f.Shown += delegate { t.Start(); }; f.Show(main);
        }

        /// <summary>不同画面大小下每帧的绘制耗时，对比每帧重新申请画布和重复使用画布。</summary>
        static void Bench(MainForm main)
        {
            var log = new System.Text.StringBuilder(); var modes = new[] { TestMode.Desktop, TestMode.Fps }; int k = 0; ArenaForm a = null;
            var t = new Timer { Interval = 2500 };
            t.Tick += delegate
            {
                if (a == null) { a = main.RunTest(modes[k]); return; }
                if (a.State == ArenaForm.Phase.Ready) { Click(); return; }
                foreach (int w in new[] { 1920, 2560, 3840 })
                    foreach (bool keep in new[] { false, true })
                    {
                        var r = a.Bench(new Size(w, w * 9 / 16), keep);
                        log.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0} {1}x{2} {3}: alloc {4:0.0} + draw {5:0.0} + copy {6:0.0} = {7:0.0} ms\n", modes[k], w, w * 9 / 16, keep ? "kept" : "new", r[0], r[1], r[2], r.Sum());
                    }
                a.Dispose(); a = null;
                if (++k == 2) { t.Stop(); System.IO.File.WriteAllText("bench.txt", log.ToString()); }
            };
            t.Start();
        }

        /// <summary>模拟 8000 Hz 回报率的鼠标：测试进行中连发 4 秒，核对计数有没有丢、处理有没有积压、画面有没有卡住。</summary>
        static void Flood(MainForm main, TestMode mode)
        {
            var args = Environment.GetCommandLineArgs(); ArenaForm.LeavePainting = args.Contains("control"); bool slow = args.Contains("slow"); RawMouse.Single = args.Contains("single");
            var a = main.RunTest(mode); int sent = 0, got = 0, frames = 0, painted = 0, step = 0; double end = 0, first = 0, last = 0; var at = new double[40000]; var lag = new List<double>();
            var t = new Timer { Interval = 1200 };
            t.Tick += delegate
            {
                if (step == 0) { Click(); step = 1; return; }
                if (step == 1)
                {
                    step = 2; frames = a.PaintMs.Count; main.Mouse.Input += e =>
                    {
                        last = RawMouse.Now; if (got == 0) first = last; if (got < at.Length) lag.Add(last - at[got]); got++; painted = a.PaintMs.Count - frames;
                        while (slow && RawMouse.Now - last < .13) { }      // 每个事件多花 0.13 毫秒，8000 Hz 时处理不过来
                    };
                    new System.Threading.Thread(() =>
                    {
                        double start = RawMouse.Now, now;
                        while ((now = RawMouse.Now) - start < 4000)
                        {
                            int due = Math.Min(8, (int)((now - start) * 8) - sent); if (due < 1) { System.Threading.Thread.SpinWait(200); continue; }
                            for (int k = sent; k < sent + due; k++) at[k] = now;
                            var many = Enumerable.Range(sent, due).Select(k => new INPUT { M = new MOUSEINPUT { Dx = k / 400 % 2 == 0 ? 1 : -1, Flags = 1 } }).ToArray();
                            sent += (int)SendInput((uint)due, many, Marshal.SizeOf(typeof(INPUT)));
                        }
                        end = RawMouse.Now;
                    }) { IsBackground = true }.Start();
                    return;
                }
                if (end == 0 || RawMouse.Now - end < 1500) return;
                t.Stop(); lag.Sort();
                System.IO.File.WriteAllText("flood.txt", string.Format(System.Globalization.CultureInfo.InvariantCulture, "sent {0} received {1} delay_median {2:0} delay_max {3:0} fps {4:0}", sent, got, lag[lag.Count / 2], lag[lag.Count - 1], painted / (last - first) * 1000));
            };
            t.Start();
        }

        /// <summary>模拟在游戏里转两圈，每圈 12000 个计数（800 DPI 时为 38.1 厘米）。</summary>
        static void Turn(MainForm main)
        {
            var f = new TurnForm(main.Mouse, main.Store.Dpi) { AnyWindow = true, StartPosition = FormStartPosition.CenterScreen };
            int n = 0; var t = new Timer { Interval = 15 };
            t.Tick += delegate
            {
                if (n > 260) { t.Stop(); System.IO.File.WriteAllText("turn.txt", f.Cm.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); return; }
                if (n % 120 == 0 && n <= 240) Click();
                if (n++ < 240) Send(100, 0, 1);
            };
            f.Shown += delegate { t.Start(); }; f.Show(main);
        }

        static void Daily(MainForm main)
        {
            DailyMonitor.BreakMs = 3000;      // 停 3 秒就当作休息过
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
                if (Math.Abs(ex) < 4 && Math.Abs(ey) < 4) { Click(); goal = Point.Empty; pause = ++n % 200 == 0 ? 600 : 5; if (n == 390) { t.Stop(); pad.Close(); main.Store.Save(); } return; }
                Func<double, int> s = v => (int)(Math.Sign(v) * Math.Max(Math.Abs(v) < 1 ? 0 : 1, Math.Min(80, Math.Abs(v) * .4)));
                Send(s(ex), s(ey), 1);
            };
            t.Start();
        }
    }
}
#endif
