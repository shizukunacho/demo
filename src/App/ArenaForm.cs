using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DpiFinder
{
    enum TestMode { Desktop, Fps }

    /// <summary>
    /// 全屏测试。隐藏系统光标，按原始计数 × 倍率自己移动，因此不用改鼠标设置就能模拟任意速度。
    /// 桌面模式坐标是像素；FPS 模式坐标是视角（度），X 向右、Y 向上。
    /// </summary>
    sealed class ArenaForm : Form
    {
        internal enum Phase { Ready, Run, Rate, Paused, Done }
        sealed class Block { public double Level; public string Round; public bool Practice; }
        struct Combo { public double Distance, Size; public int Index; }
        struct Target { public double X, Y, Size; }
        sealed class Trial { public Combo Combo; public double Time; public int Misses; public MoveStats Move; }

        const int Warmup = 3;               // 每组前几次用来适应新速度，不计分
        const int Margin_ = 40;

        readonly TestMode mode;
        readonly double dpi;
        readonly RawMouse mouse;
        readonly Action<List<BlockRecord>> roundDone;
        readonly List<Block> blocks = new List<Block>();
        readonly List<BlockRecord> pending = new List<BlockRecord>();
        readonly Dictionary<IntPtr, int> devices = new Dictionary<IntPtr, int>();
        readonly Random rnd = new Random();

        internal Phase State = Phase.Ready;
        Phase resume;
        int index;
        internal double X, Y;               // 光标或准星位置
        internal double TX, TY, TSize;      // 当前目标
        Combo[] combos; Target[] targets;
        readonly List<Trial> trials = new List<Trial>();
        List<Sample> samples; double shownAt; int misses;
        bool absoluteSeen, moved; double cursorX, cursorY;      // 上次请求重画的光标位置

        /// <summary>每一档的归一化轨迹（起点 0,0，目标 1,0），给结果页画图。</summary>
        public readonly Dictionary<double, List<PointF[]>> Paths = new Dictionary<double, List<PointF[]>>();
        public string MouseId { get; private set; }

        public ArenaForm(TestMode mode, double dpi, double[] levels, RawMouse mouse, Action<List<BlockRecord>> roundDone)
        {
            this.mode = mode; this.dpi = dpi; this.mouse = mouse; this.roundDone = roundDone;
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual;
            Bounds = Screen.FromPoint(Cursor.Position).Bounds;
            TopMost = true; ShowInTaskbar = false; BackColor = Ui.Field; KeyPreview = true; Text = "DPI 测试";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

            blocks.Add(new Block { Level = levels[levels.Length / 2 - 1], Practice = true });
            var order = Shuffle(levels);
            for (int r = 0; r < ShortTest.Rounds; r++)
            {
                // 第二轮与第一轮顺序相反，抵消顺序影响
                if (r == 1) order = Enumerable.Reverse(order).ToArray(); else if (r > 1) order = Shuffle(levels);
                string id = Guid.NewGuid().ToString("N").Substring(0, 8);
                blocks.AddRange(order.Select(l => new Block { Level = l, Round = id }));
            }
        }

        // ---- 几何 ----
        double[] Distances { get { return mode == TestMode.Desktop ? new[] { 0.10, 0.35, 0.70 }.Select(f => f * ClientSize.Width).ToArray() : new double[] { 6, 18, 45 }; } }
        double[] Sizes
        {
            get
            {
                var s = mode == TestMode.Desktop ? new double[] { 6, 16, 40 }.Select(v => v * DeviceDpi / 96).ToArray() : new[] { 0.8, 1.6, 3.2 };
                s[0] = ShortTest.SmallTarget(s[0], blocks.Max(b => GainOf(b.Level)));    // 所有档位用同样的大小，比较才公平
                return s;
            }
        }
        /// <summary>一个鼠标计数对应的像素或角度。</summary>
        internal double Gain { get { return GainOf(blocks[Math.Min(index, blocks.Count - 1)].Level); } }
        double GainOf(double level) { return mode == TestMode.Desktop ? level / dpi : level * 2.54 / dpi; }
        double Focal { get { return ClientSize.Width / 2.0 / Math.Tan(Fps.Fov / 2 * Math.PI / 180); } }

        double Error()
        {
            if (mode == TestMode.Desktop) return Math.Sqrt((X - TX) * (X - TX) + (Y - TY) * (Y - TY));
            double d = Math.PI / 180;
            double c = Math.Sin(Y * d) * Math.Sin(TY * d) + Math.Cos(Y * d) * Math.Cos(TY * d) * Math.Cos((X - TX) * d);
            return Math.Acos(Math.Max(-1, Math.Min(1, c))) / d;
        }

        T[] Shuffle<T>(IEnumerable<T> s) { return s.OrderBy(_ => rnd.Next()).ToArray(); }

        /// <summary>安排一组目标：每种“距离 × 大小”正好各一次，随机方向，并保证都放得进屏幕。</summary>
        void PlanBlock()
        {
            var sizes = Sizes;
            var all = Distances.SelectMany((d, i) => sizes.Select((s, j) => new Combo { Distance = d, Size = s, Index = i * 3 + j })).ToArray();
            for (int attempt = 0; ; attempt++)
            {
                combos = Shuffle(all).Take(Warmup).Concat(Shuffle(all)).ToArray();
                targets = new Target[combos.Length];
                double x = X, y = Y; int i = 0;
                for (; i < combos.Length; i++)
                {
                    bool ok = false;
                    for (int k = 0; k < 60 && !ok; k++)
                    {
                        double a = rnd.NextDouble() * 2 * Math.PI, nx = x + combos[i].Distance * Math.Cos(a), ny = y + combos[i].Distance * Math.Sin(a);
                        ok = mode == TestMode.Desktop
                            ? nx > Margin_ * Unit && nx < ClientSize.Width - Margin_ * Unit && ny > 2 * Margin_ * Unit && ny < ClientSize.Height - Margin_ * Unit   // 顶部留给进度条
                            : Math.Abs(ny) <= 12;
                        if (ok) { targets[i] = new Target { X = nx, Y = ny, Size = combos[i].Size }; x = nx; y = ny; }
                    }
                    if (!ok) break;
                }
                if (i == combos.Length) return;
                if (attempt % 200 == 199) { X = ClientSize.Width / 2.0; Y = mode == TestMode.Desktop ? ClientSize.Height / 2.0 : 0; }
            }
        }

        // ---- 流程 ----
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.ImmAssociateContext(Handle, IntPtr.Zero); }     // 不让输入法截走评分用的 1 2 3
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 默认上限很小，超过时每帧都会重新申请整张画布（4K 时约 33 MB）。放宽到整个窗口，画布就能重复使用
            BufferedGraphicsManager.Current.MaximumBuffer = Size + new Size(1, 1);
            Activate();
            if (mode == TestMode.Desktop) { X = ClientSize.Width / 2.0; Y = ClientSize.Height / 2.0; }
            Cursor.Hide();
            Hold();
            mouse.Gentle = false; mouse.Input += OnRaw; mouse.Done += OnBatch;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            mouse.Input -= OnRaw; mouse.Done -= OnBatch; mouse.Gentle = true;
            Cursor.Clip = Rectangle.Empty;
            Cursor.Show();
            if (devices.Count > 0) MouseId = mouse.DeviceId(devices.OrderByDescending(d => d.Value).First().Key);
            BufferedGraphicsManager.Current.MaximumBuffer = new Size(225, 96);      // 恢复默认，同时释放画布
            base.OnFormClosed(e);
        }

        // 把系统光标关在屏幕中心，免得滑到别的显示器或触发热区
        void Hold() { var c = new Point(Left + Width / 2, Top + Height / 2); Cursor.Position = c; Cursor.Clip = new Rectangle(c, new Size(1, 1)); }

        void Pause()
        {
            if (State == Phase.Paused || State == Phase.Done) return;
            resume = State; State = Phase.Paused; Cursor.Clip = Rectangle.Empty; Invalidate();
        }

        void Resume()
        {
            State = resume == Phase.Rate ? Phase.Rate : Phase.Ready;
            Activate(); Hold(); Invalidate();
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Pause(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (State == Phase.Paused) Resume(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { if (State == Phase.Paused || State == Phase.Done) Close(); else Pause(); return; }
            if (State == Phase.Paused && e.KeyCode == Keys.Space) { Resume(); return; }
            if (State == Phase.Rate)
            {
                int f = e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D3 ? e.KeyCode - Keys.D0 : e.KeyCode >= Keys.NumPad1 && e.KeyCode <= Keys.NumPad3 ? e.KeyCode - Keys.NumPad0 : 0;
                if (f > 0) Rate(f);
            }
        }

        void OnRaw(MouseEventRaw e)
        {
            if (State == Phase.Paused || State == Phase.Done) return;
            if (e.Absolute) { if (!absoluteSeen) { absoluteSeen = true; Invalidate(); } return; }
            if (e.Dx != 0 || e.Dy != 0)
            {
                int c; devices.TryGetValue(e.Device, out c); devices[e.Device] = c + 1;
                double g = Gain;
                if (mode == TestMode.Desktop)
                {
                    X = Math.Max(0, Math.Min(ClientSize.Width - 1, X + e.Dx * g));
                    Y = Math.Max(0, Math.Min(ClientSize.Height - 1, Y + e.Dy * g));
                }
                else
                {
                    X += e.Dx * g; Y = Math.Max(-89, Math.Min(89, Y - e.Dy * g));
                }
                if (State == Phase.Run) samples.Add(new Sample(e.Time, X, Y));
                moved = true;
            }
            if (e.LeftDown)
            {
                if (State == Phase.Ready) { PlanBlock(); trials.Clear(); State = Phase.Run; NextTarget(); }
                else if (State == Phase.Run) Click_(e.Time);
            }
        }

        void OnBatch()
        {
            if (!moved) return;
            moved = false;
            if (mode == TestMode.Desktop) { InvalidateCursor(cursorX, cursorY); InvalidateCursor(cursorX = X, cursorY = Y); } else Invalidate();
            KeepPainting();
        }

        void NextTarget()
        {
            var t = targets[trials.Count];
            TX = t.X; TY = t.Y; TSize = t.Size; misses = 0; shownAt = RawMouse.Now;
            samples = new List<Sample> { new Sample(shownAt, X, Y) };
            Invalidate();
        }

        void Click_(double time)
        {
            if (Error() > TSize / 2) { misses++; return; }
            var move = Trajectory.Analyse(samples, time, TX, TY, TSize, Gain);
            var block = blocks[index];
            if (!block.Practice && trials.Count >= Warmup && combos[trials.Count].Index >= 3) KeepPath(block.Level);
            trials.Add(new Trial { Combo = combos[trials.Count], Time = time - shownAt, Misses = misses, Move = move });
            if (trials.Count < combos.Length) { NextTarget(); return; }
            if (block.Practice) { index++; State = Phase.Ready; } else State = Phase.Rate;
            Invalidate();
        }

        void KeepPath(double level)
        {
            var s0 = samples[0]; double dx = TX - s0.X, dy = TY - s0.Y, d2 = dx * dx + dy * dy;
            List<PointF[]> list;
            if (!Paths.TryGetValue(level, out list)) Paths[level] = list = new List<PointF[]>();
            list.Add(samples.Select(s => new PointF((float)(((s.X - s0.X) * dx + (s.Y - s0.Y) * dy) / d2), (float)((-(s.X - s0.X) * dy + (s.Y - s0.Y) * dx) / d2))).ToArray());
        }

        void Rate(int feel)
        {
            var b = blocks[index];
            var used = trials.Skip(Warmup).ToList();
            pending.Add(new BlockRecord
            {
                Round = b.Round, Date = DateTime.Now.ToString("yyyy-MM-dd"), Level = b.Level, Feel = feel,
                LogTime = used.Average(t => Math.Log(t.Time)), Time = used.Average(t => t.Time),
                SmallTime = used.Where(t => t.Combo.Index % 3 == 0).Average(t => t.Time),
                Corrections = used.Average(t => t.Move.Corrections), Landing = used.Average(t => t.Move.Landing),
                Overshoot = used.Average(t => t.Move.Overshoot ? 1.0 : 0), Stall = used.Average(t => t.Move.Stall ? 1.0 : 0),
                Misses = used.Average(t => t.Misses),
                Logs = used.OrderBy(t => t.Combo.Index).Select(t => Math.Round(Math.Log(t.Time), 4)).ToArray(),
            });
            index++;
            // 只保存完整的一轮，否则各档的练习程度不对等
            if (index == blocks.Count || blocks[index].Round != b.Round) { roundDone(pending.ToList()); pending.Clear(); }
            State = index == blocks.Count ? Phase.Done : Phase.Ready;
            Invalidate();
            if (State == Phase.Done) BeginInvoke(new Action(Close));
        }

        // ---- 绘制 ----
        float Unit { get { return DeviceDpi / 96f; } }
        void InvalidateCursor(double x, double y) { float u = Unit; Invalidate(new Rectangle((int)(x - 3 * u), (int)(y - 3 * u), (int)(24 * u), (int)(32 * u))); }

        double paintedAt, paintCost;      // 上一帧开始的时刻和耗时（含拷贝到屏幕），毫秒
        protected override void WndProc(ref Message m)
        {
            bool paint = m.Msg == 0x0F;
            if (paint) paintedAt = RawMouse.Now;
            base.WndProc(ref m);
            if (paint) paintCost = RawMouse.Now - paintedAt;
#if DEBUG
            if (paint && State == Phase.Run) PaintMs.Add(paintCost);
#endif
        }

        /// <summary>
        /// 系统只在没有其他消息时才重绘。平时这样最顺畅；但电脑较忙、鼠标回报率又很高（如 8000 Hz）时，
        /// 消息处理不完，画面会一直停住。所以停了 30 毫秒以上就强制画一帧，占用的时间不超过八分之一。
        /// </summary>
        void KeepPainting()
        {
#if DEBUG
            if (LeavePainting) return;
#endif
            if (RawMouse.Now - paintedAt >= Math.Max(30, 8 * paintCost)) Update();
        }

#if DEBUG
        internal static bool LeavePainting;       // 对照用：完全交给系统决定何时重绘
        internal readonly List<double> PaintMs = new List<double>();
        Size? pretend;      // 计时用：假装窗口有这么大
        internal new Size ClientSize { get { return pretend ?? base.ClientSize; } }

        /// <summary>在内存里画指定大小的画面，返回每帧的中位耗时：申请画布、绘制、拷贝。</summary>
        internal double[] Bench(Size size, bool keep)
        {
            var old = BufferedGraphicsManager.Current.MaximumBuffer; pretend = size;
            BufferedGraphicsManager.Current.MaximumBuffer = keep ? size + new Size(1, 1) : new Size(225, 96);
            var ms = new[] { new List<double>(), new List<double>(), new List<double>() };
            using (var screen = CreateGraphics())
            {
                IntPtr sdc = screen.GetHdc(), dc = Native.CreateCompatibleDC(sdc), bmp = Native.CreateCompatibleBitmap(sdc, size.Width, size.Height), was = Native.SelectObject(dc, bmp);
                for (int i = 0; i < 60; i++)
                {
                    double a = RawMouse.Now;
                    using (var b = BufferedGraphicsManager.Current.Allocate(dc, new Rectangle(Point.Empty, size)))
                    {
                        double c = RawMouse.Now; Paint_(b.Graphics); b.Graphics.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
                        double d = RawMouse.Now; b.Render(); double e = RawMouse.Now;
                        ms[0].Add(c - a); ms[1].Add(d - c); ms[2].Add(e - d);
                    }
                    X += mode == TestMode.Fps ? 1 : 0;
                }
                Native.SelectObject(dc, was); Native.DeleteObject(bmp); Native.DeleteDC(dc); screen.ReleaseHdc(sdc);
            }
            pretend = null; BufferedGraphicsManager.Current.MaximumBuffer = old;
            return ms.Select(l => l.OrderBy(v => v).ElementAt(l.Count / 2)).ToArray();
        }
#endif
        protected override void OnPaint(PaintEventArgs e)
        {
#if DEBUG
            Paint_(e.Graphics);
        }
        void Paint_(Graphics g)
        {
#else
            var g = e.Graphics;
#endif
            bool world = mode == TestMode.Fps && State != Phase.Paused;
            if (world) DrawGround(g); else g.Clear(Ui.Field);
            Ui.Prepare(g);
            if (world) DrawWorld(g);
            else if (mode == TestMode.Desktop && State == Phase.Run) DrawTarget(g, TX, TY, TSize / 2);

            DrawProgress(g);
            if (absoluteSeen && devices.Count == 0) Card(g, "这不是普通鼠标的信号", "远程桌面、虚拟机和数位板无法测试，按两次 Esc 退出");
            else if (State == Phase.Ready && index == 0) Card(g, mode == TestMode.Fps ? "把准星移到圆点上，点击" : "点击出现的圆点", "又快又准。先练习一组，点击鼠标开始", "按鼠标 " + dpi + " DPI 测试。如果不对，请按 Esc 回去修改");
            else if (State == Phase.Ready) Card(g, "速度变了", "先晃几下适应，准备好后点击开始");
            else if (State == Phase.Rate) Card(g, "刚才的速度感觉如何？", null);
            else if (State == Phase.Paused) Card(g, "已暂停", "点击继续，当前这组会重新开始；按 Esc 退出");

            if (mode == TestMode.Desktop) DrawCursor(g); else if (State != Phase.Paused) DrawCrosshair(g);
        }

        void DrawProgress(Graphics g)
        {
            float u = Unit, x = 24 * u, y = 24 * u; int n = blocks.Count - 1;
            for (int i = 1; i <= n; i++, x += 22 * u)
            {
                Ui.Fill(g, new RectangleF(x, y, 18 * u, 6 * u), 3 * u, i < index ? Ui.Accent : i == index ? Ui.Sun : Color.FromArgb(0xCF, 0xD9, 0xD4));
                if (i % 6 == 0) x += 8 * u;
            }
            Ui.Draw(g, index == 0 ? "练习" : "Esc 暂停", Ui.Text(13 * u), Ui.Dim, x + 8 * u, y - 6 * u);
        }

        /// <summary>说明卡片。detail 为空时显示三个评分按键。</summary>
        void Card(Graphics g, string title, string detail, string note = null)
        {
            float u = Unit, w = 520 * u, h = (detail == null ? 190 : note != null ? 160 : 132) * u, x = (ClientSize.Width - w) / 2, y = ClientSize.Height * 0.30f - h / 2, cx = x + w / 2;
            Ui.Fill(g, new RectangleF(x, y, w, h), 14 * u, Ui.Deep);
            Ui.Draw(g, title, Ui.Text(24 * u, true), Color.White, cx, y + 28 * u, 0, 0);
            if (detail != null) { Ui.Draw(g, detail, Ui.Text(15 * u), note != null ? Color.White : Ui.OnDeepDim, cx, y + 76 * u, 0, 0); if (note != null) Ui.Draw(g, note, Ui.Text(14 * u), Ui.OnDeepDim, cx, y + 112 * u, 0, 0); return; }
            string[] names = { "太慢", "刚好", "太快" };
            for (int i = 0; i < 3; i++)
            {
                float kx = cx + (i - 1) * 140 * u;
                Ui.Fill(g, new RectangleF(kx - 24 * u, y + 82 * u, 48 * u, 48 * u), 9 * u, i == 1 ? Ui.Sun : Color.White);
                Ui.Centre(g, (i + 1).ToString(), Ui.Num(24 * u), Ui.Deep, kx, y + 106 * u);
                Ui.Draw(g, names[i], Ui.Text(14 * u), Ui.OnDeepDim, kx, y + 140 * u, 0, 0);
            }
        }

        void DrawTarget(Graphics g, double x, double y, double r)
        {
            // 小目标外加一圈淡环，方便发现；只有实心部分算命中
            double ring = Math.Max(r + 5 * Unit, 14 * Unit);
            using (var p = new Pen(Color.FromArgb(110, Ui.Accent), 1.5f * Unit)) g.DrawEllipse(p, (float)(x - ring), (float)(y - ring), (float)(2 * ring), (float)(2 * ring));
            using (var b = new SolidBrush(Ui.Accent)) g.FillEllipse(b, (float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r));
        }

        void DrawCursor(Graphics g)
        {
            float u = Unit;
            var pts = new[] { 0f, 0, 0, 17, 4, 13.4f, 6.8f, 19.6f, 9.4f, 18.4f, 6.7f, 12.4f, 12, 12.2f };
            var poly = Enumerable.Range(0, 7).Select(i => new PointF((float)X + pts[2 * i] * u, (float)Y + pts[2 * i + 1] * u)).ToArray();
            using (var p = new Pen(Color.Black, 1.2f * u)) { g.FillPolygon(Brushes.White, poly); g.DrawPolygon(p, poly); }
        }

        void DrawCrosshair(Graphics g)
        {
            float cx = ClientSize.Width / 2f, cy = ClientSize.Height / 2f, u = Unit;
            using (var o = new Pen(Color.White, 4 * u)) using (var i = new Pen(Color.Black, 2 * u))
                foreach (var p in new[] { o, i })
                {
                    g.DrawLine(p, cx - 11 * u, cy, cx - 3 * u, cy); g.DrawLine(p, cx + 3 * u, cy, cx + 11 * u, cy);
                    g.DrawLine(p, cx, cy - 11 * u, cx, cy - 3 * u); g.DrawLine(p, cx, cy + 3 * u, cx, cy + 11 * u);
                }
        }

        /// <summary>世界方向（度）投影到屏幕；在身后时返回 false。</summary>
        bool Project(double yaw, double pitch, out PointF p, out double z)
        {
            double d = Math.PI / 180, a = (yaw - X) * d, b = pitch * d, c = Y * d;
            double vx = Math.Cos(b) * Math.Sin(a), vy = Math.Sin(b), vz = Math.Cos(b) * Math.Cos(a);
            double uy = vy * Math.Cos(c) - vz * Math.Sin(c);
            z = vy * Math.Sin(c) + vz * Math.Cos(c);
            p = z > 0.15 ? new PointF((float)(ClientSize.Width / 2.0 + Focal * vx / z), (float)(ClientSize.Height / 2.0 - Focal * uy / z)) : PointF.Empty;
            return z > 0.15;
        }

        /// <summary>天空和地面。镜头没有侧倾，地平线总是水平的，所以用两个矩形拼成，每个像素只写一次。</summary>
        void DrawGround(Graphics g)
        {
            int w = ClientSize.Width, h = ClientSize.Height; var ground = Color.FromArgb(0xE1, 0xE9, 0xE5);
            double y = Math.Max(0, Math.Min(h, h / 2.0 + Focal * Math.Tan(Y * Math.PI / 180))); int row = (int)y;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            using (var b = new SolidBrush(Ui.Field)) g.FillRectangle(b, 0, 0, w, row);
            using (var b = new SolidBrush(ground)) g.FillRectangle(b, 0, row, w, h - row);
            // 交界那一行按比例混色，慢速转动时不会一格一格地跳
            double f = y - row; Func<int, int, int> mix = (sky, land) => (int)Math.Round(sky * f + land * (1 - f));
            using (var b = new SolidBrush(Color.FromArgb(mix(Ui.Field.R, ground.R), mix(Ui.Field.G, ground.G), mix(Ui.Field.B, ground.B)))) g.FillRectangle(b, 0, row, w, 1);
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Default; g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
        }

        /// <summary>经纬网格提供转动参照。</summary>
        void DrawWorld(Graphics g)
        {
            using (var pen = new Pen(Color.FromArgb(0xCB, 0xD7, 0xD1), 1))
            {
                double start = Math.Floor((X - 75) / 15) * 15;
                for (double yaw = start; yaw <= X + 75; yaw += 15) Curve(g, pen, t => yaw, t => -60 + 120 * t);
                for (double pitch = -60; pitch <= 60; pitch += 15) Curve(g, pen, t => X - 75 + 150 * t, t => pitch);
            }
            PointF p; double z;
            if (State == Phase.Run && Project(TX, TY, out p, out z)) DrawTarget(g, p.X, p.Y, Focal * Math.Tan(TSize / 2 * Math.PI / 180) / z);
        }

        void Curve(Graphics g, Pen pen, Func<double, double> yaw, Func<double, double> pitch)
        {
            var pts = new List<PointF>(); PointF p; double z;
            for (int i = 0; i <= 16; i++) if (Project(yaw(i / 16.0), pitch(i / 16.0), out p, out z)) pts.Add(p);
            if (pts.Count > 1) g.DrawLines(pen, pts.ToArray());
        }
    }
}
