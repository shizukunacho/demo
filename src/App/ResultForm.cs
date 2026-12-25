using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DpiFinder
{
    /// <summary>一项测试的展示内容。</summary>
    sealed class ResultView
    {
        public string Unsure;      // 还不能报把握时的说明，null 表示可以报
        public string Title, XTitle; public Decision D; public double Current; public bool IsDpi, Beyond;
        public Func<double, string> Name;                       // 档位显示名
        public string[] Head; public List<string[]> Rows; public List<string> Notes = new List<string>();
        public Dictionary<double, List<PointF[]>> Paths;

        public static ResultView FromShort(string title, string xTitle, IList<BlockRecord> blocks, double current, Func<double, string> name, bool isDpi, Dictionary<double, List<PointF[]>> paths)
        {
            var d = ShortTest.Analyse(blocks);
            if (d == null) return null;
            var v = new ResultView { Title = title, XTitle = xTitle, D = d, Current = current, Name = name, Paths = paths, IsDpi = isDpi };
            v.Head = new[] { "速度", "一般用时", "小目标", "冲过头", "中途停顿", "修正次数", "点偏", "刚好" };
            var times = ShortTest.Times(blocks);
            v.Rows = d.Levels.Select(l =>
            {
                var b = blocks.Where(x => x.Level == l).ToList();
                return new[] { name(l), Ms(Math.Exp(times.Where((t, i) => blocks[i].Level == l).Average())), Ms(b.Average(x => x.SmallTime)), Pct(b.Average(x => x.Overshoot)), Pct(b.Average(x => x.Stall)),
                    b.Average(x => x.Corrections).ToString("0.0"), b.Average(x => x.Misses).ToString("0.0"), b.Count(x => x.Feel == 2) + "/" + b.Count };
            }).ToList();

            double mid = d.Levels.OrderBy(l => Math.Abs(Math.Log(l / d.Best))).First();
            Func<double, Func<BlockRecord, double>, double> avg = (l, f) => blocks.Where(x => x.Level == l).Average(f);
            foreach (int i in new[] { 0, d.Levels.Length - 1 })
            {
                double l = d.Levels[i];
                if (l == mid) continue;
                var why = new List<string>();
                if (avg(l, x => x.Stall) > avg(mid, x => x.Stall) + .05) why.Add(string.Format("中途停顿 {0}，建议档只有 {1}", Pct(avg(l, x => x.Stall)), Pct(avg(mid, x => x.Stall))));
                if (avg(l, x => x.Overshoot) > avg(mid, x => x.Overshoot) + .05) why.Add(string.Format("冲过头 {0}，建议档 {1}", Pct(avg(l, x => x.Overshoot)), Pct(avg(mid, x => x.Overshoot))));
                if (avg(l, x => x.Corrections) > avg(mid, x => x.Corrections) + .2) why.Add(string.Format("每次修正 {0:0.0} 次，建议档 {1:0.0} 次", avg(l, x => x.Corrections), avg(mid, x => x.Corrections)));
                v.Notes.Add(string.Format("{0}：用时{1}。{2}", name(l), d.Slower[i] < .01 ? "和最好的一档几乎一样" : "比最好的一档多约 " + Pct(d.Slower[i]),
                    why.Count > 0 ? "轨迹显示" + string.Join("；", why) + "。" : "轨迹没有明显差别。"));
            }
            bool limit = !isDpi && d.AtEdge && Fps.AtLimit(d); v.Beyond = d.Beyond || limit;
            if (v.Beyond) v.Notes.Insert(0, !limit
                ? "再测一次，程序会自动移动范围。"
                : "这已经是程序能测的极限。请以它为起点，再按手感微调。");
            else if (d.Preliminary) v.Unsure = "只测了一次，再测一次才能算出把握。";
            if (!v.Beyond && d.Preliminary) v.Notes.Insert(0, "最好改天再测一次，多次成绩会自动合并。");
            else if (!v.Beyond && !d.Reliable) v.Notes.Insert(0, d.Prob.Min() > .5 ? "各档差别很小，速度对你影响不大，不用再测。" : d.Enough ? "已经测得够多，再测多半也差不了多少，可以直接用。" : "把握还不够，再测一次会更准。");
            return v;
        }

        public static ResultView FromDaily(IList<DayRecord> days, double current)
        {
            var d = DailyPlan.Analyse(days);
            if (d == null) return null;
            Func<double, string> name = l => l.ToString("0") + " DPI";
            var v = new ResultView { Title = "日常监测", XTitle = "等效 DPI（越靠右越快）", D = d, Current = current, Name = name, IsDpi = true };
            v.Head = new[] { "速度", "天数", "移动次数", "冲过头", "中途停顿", "修正次数" };
            v.Rows = d.Levels.Select(l =>
            {
                var b = days.Where(x => x.Valid && x.Level == l).ToList(); double n = b.Sum(x => x.N);
                return new[] { name(l), DailyPlan.Dates(b).ToString(), n.ToString("0"), Pct(b.Sum(x => x.Overshoot) / n), Pct(b.Sum(x => x.Stall) / n), (b.Sum(x => x.Corrections) / n).ToString("0.0") };
            }).ToList();
            if (!DailyPlan.Finished(days, d)) v.Unsure = "监测还没有结论，这些数字每天都会变，先不用改设置。";
            v.Notes.Add("日常使用时程序不知道按钮大小，只能把点击位置当作目标，所以冲过头等数据只适合各档互相比较。");
            return v;
        }

        static string Ms(double ms) { return (ms / 1000).ToString("0.00") + " 秒"; }
        static string Pct(double p) { return (p * 100).ToString("0") + "%"; }
    }

    /// <summary>详情窗口：顶部切换测试项目，下面是一整张自绘的报告。</summary>
    sealed class ResultForm : Form
    {
        readonly List<ResultView> views; readonly List<UiButton> tabs = new List<UiButton>();
        readonly Panel head = new Panel { BackColor = Ui.Deep }, scroll = new Panel { AutoScroll = true, BackColor = Ui.Paper };
        Report report;

        public ResultForm(List<ResultView> views, string tab)
        {
            this.views = views;
            Text = "测试详情"; BackColor = Ui.Paper; StartPosition = FormStartPosition.Manual;
            foreach (var v in views)
            {
                var w = v; var b = new UiButton(v.Title, Look.OnDeep, () => Select(w));
                tabs.Add(b); head.Controls.Add(b);
            }
            Controls.Add(scroll); Controls.Add(head);
            Select(views.FirstOrDefault(v => v.Title == tab) ?? views[0]);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e); Ui.DeepCaption(this);
            float s = Ui.Scale(this); var area = Screen.FromControl(this).WorkingArea;
            ClientSize = new Size((int)(940 * s), (int)Math.Min(860 * s, area.Height - 60 * s)); MinimumSize = new Size((int)(760 * s), (int)(480 * s));
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        }

        void Select(ResultView v)
        {
            for (int i = 0; i < views.Count; i++) tabs[i].Look = views[i] == v ? Look.Sun : Look.OnDeep;
            head.Invalidate(true);
            if (report != null) { scroll.Controls.Remove(report); report.Dispose(); }
            report = new Report(v); scroll.Controls.Add(report); PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            float s = Ui.Scale(this); int h = (int)(68 * s);
            head.SetBounds(0, 0, ClientSize.Width, h); scroll.SetBounds(0, h, ClientSize.Width, ClientSize.Height - h);
            for (int i = 0; i < tabs.Count; i++) tabs[i].SetBounds((int)((40 + i * 122) * s), (int)(16 * s), (int)(112 * s), (int)(36 * s));
            if (report != null) { int w = scroll.Width - SystemInformation.VerticalScrollBarWidth; report.Size = new Size(w, report.HeightFor(w)); }
        }
    }

    sealed class Report : Control
    {
        readonly ResultView v; readonly ToolTip tip = new ToolTip { InitialDelay = 0, ReshowDelay = 0 };
        RectangleF plot; int hover = -1;

        public Report(ResultView v)
        {
            this.v = v; BackColor = Ui.Paper;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public int HeightFor(int width) { using (var g = CreateGraphics()) { Ui.Prepare(g); return (int)Paint_(g, width, false); } }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(BackColor); Ui.Prepare(e.Graphics); Paint_(e.Graphics, Width, true); }

        string Rough(double level) { return v.IsDpi ? Units.RoundDpi(level) + " DPI" : v.Name(level); }

        /// <summary>测量和绘制走同一段代码，保证高度一致。</summary>
        float Paint_(Graphics g, int width, bool paint)
        {
            float s = Ui.Scale(this), x = 40 * s, w = width - 80 * s, y = 32 * s; var d = v.D; string maybe = v.Unsure != null ? " 可能" : " ";
            y += Ui.Draw(g, v.Beyond ? "你可能适合更" + (d.Faster ? "快" : "慢") + "的速度" : d.Lo == d.Hi && d.RangeHigh / d.RangeLow < 1.05 ? Rough(d.Best) + maybe + "最适合你" : (v.IsDpi ? Rough(d.RangeLow) + " 到 " + Rough(d.RangeHigh) : Rough(d.RangeHigh) + " 到 " + Rough(d.RangeLow)) + (maybe == " " ? " 都" : maybe) + "适合你", Ui.Text(28 * s, true), Ui.Ink, x, y) + 6 * s;
            y += Ui.Draw(g, v.Beyond ? "测过的速度里，" + Rough(d.Best) + " 附近用时最短。"
                : v.Unsure != null ? "目前 " + Rough(d.Best) + " 附近用时最短。" + v.Unsure
                : v.Current > 0 && Recommendation.Keep(d, v.Current) ? string.Format("现在的速度不用改，有 {0:0}% 的把握，用时与你的最好水平相差不到 5%。", Math.Min(99, d.ProbAt(v.Current) * 100))
                : string.Format("建议从 {0} 开始，有 {1:0}% 的把握，用时与你的最好水平相差不到 5%。", v.IsDpi ? Recommendation.Settle(d) + " DPI" : Rough(d.Best), Math.Min(99, d.ProbAt(v.IsDpi ? Recommendation.Settle(d) : d.Best) * 100)), Ui.Text(15 * s), Ui.Dim, x, y, w) + 16 * s;
            foreach (var n in v.Notes) y += Ui.Draw(g, n, Ui.Text(14 * s), Ui.Ink, x, y, w) + 8 * s;

            y += 22 * s;
            y += Ui.Draw(g, "每档的用时比最好的一档多多少", Ui.Text(17 * s, true), Ui.Ink, x, y);
            y += Ui.Draw(g, "点是估计值，竖线是 80% 可能的范围", Ui.Text(13 * s), Ui.Dim, x, y) + 12 * s;
            plot = new RectangleF(x + 44 * s, y + 24 * s, w - 56 * s, 210 * s);
            if (paint) Curve(g, s);
            y = plot.Bottom + 62 * s;

            if (v.Paths != null && v.Paths.Count > 0)
            {
                y += Ui.Draw(g, "你的鼠标轨迹", Ui.Text(17 * s, true), Ui.Ink, x, y);
                y += Ui.Draw(g, "每条线是一次移动，统一成从左到右，圆点处是目标", Ui.Text(13 * s), Ui.Dim, x, y) + 14 * s;
                y = Paths(g, x, y, w, s, paint) + 26 * s;
            }

            y += Ui.Draw(g, "数据", Ui.Text(17 * s, true), Ui.Ink, x, y) + 10 * s;
            float cw = w / v.Head.Length;
            for (int c = 0; c < v.Head.Length; c++) Ui.Draw(g, v.Head[c], Ui.Text(13 * s), Ui.Dim, c == 0 ? x : x + (c + 1) * cw, y, 0, c == 0 ? -1 : 1);
            y += 26 * s;
            using (var line = new Pen(Ui.Line, s))
                for (int i = 0; i < v.Rows.Count; i++, y += 34 * s)
                {
                    if (paint && i >= d.Lo && i <= d.Hi) Ui.Fill(g, new RectangleF(x - 10 * s, y + s, w + 20 * s, 32 * s), 6 * s, Ui.Soft);
                    for (int c = 0; c < v.Head.Length; c++) Ui.Draw(g, v.Rows[i][c], Ui.Text(14 * s), Ui.Ink, c == 0 ? x : x + (c + 1) * cw, y + 7 * s, 0, c == 0 ? -1 : 1);
                }
            y += 12 * s + Ui.Draw(g, "浅绿色为合适的档位", Ui.Text(13 * s), Ui.Dim, x, y + 8 * s);
            return y + 36 * s;
        }

        float PX(double level)
        {
            double a = Math.Log(v.D.Levels[0], 2) - .25, b = Math.Log(v.D.Levels[v.D.Levels.Length - 1], 2) + .25;
            return (float)(plot.Left + plot.Width * (Math.Log(level, 2) - a) / (b - a));
        }

        void Curve(Graphics g, float s)
        {
            var d = v.D; var r = plot;
            double lo = Math.Min(0, d.SlowerLow.Min()), hi = Math.Max(0.1, d.SlowerHigh.Max());
            double step = new[] { .05, .1, .2, .5, 1 }.First(q => (hi - lo) / q <= 5 || q == 1);
            hi = Math.Ceiling(hi / step) * step; lo -= step * .15;
            Func<double, float> py = q => (float)(r.Bottom - r.Height * (q - lo) / (hi - lo));
            float x0 = PX(d.RangeLow) - 8 * s, x1 = PX(d.RangeHigh) + 8 * s; var f = Ui.Text(13 * s);
            Ui.Fill(g, new RectangleF(x0, r.Top, x1 - x0, r.Height), 6 * s, Ui.Soft);
            Ui.Draw(g, "合适区间", Ui.Text(13 * s, true), Ui.AccentDark, (x0 + x1) / 2, r.Top - 22 * s, 0, 0);
            using (var grid = new Pen(Ui.Line, s)) using (var pen = new Pen(Ui.Accent, 2 * s)) using (var ci = new Pen(Color.FromArgb(150, Ui.Accent), 2 * s)) using (var dot = new SolidBrush(Ui.Accent))
            {
                for (double q = 0; q <= hi + 1e-9; q += step)
                {
                    g.DrawLine(grid, r.Left, py(q), r.Right, py(q));
                    Ui.Draw(g, q < 1e-9 ? "最好" : "+" + (q * 100).ToString("0") + "%", f, Ui.Dim, r.Left - 8 * s, py(q) - 9 * s, 0, 1);
                }
                var pts = d.Levels.Select((l, i) => new PointF(PX(l), py(d.Slower[i]))).ToArray();
                g.DrawLines(pen, pts);
                for (int i = 0; i < pts.Length; i++)
                {
                    g.DrawLine(ci, pts[i].X, py(d.SlowerLow[i]), pts[i].X, py(d.SlowerHigh[i]));
                    float q = (i == hover ? 7 : 5) * s;
                    g.FillEllipse(Brushes.White, pts[i].X - q - 2 * s, pts[i].Y - q - 2 * s, 2 * q + 4 * s, 2 * q + 4 * s);
                    g.FillEllipse(dot, pts[i].X - q, pts[i].Y - q, 2 * q, 2 * q);
                    Ui.Draw(g, v.Name(d.Levels[i]), f, Ui.Ink, pts[i].X, r.Bottom + 8 * s, 0, 0);
                }
                if (v.Current >= d.Levels[0] && v.Current <= d.Levels[d.Levels.Length - 1])
                {
                    float x = PX(v.Current);
                    using (var p = new Pen(Ui.Ink, 1.5f * s) { DashStyle = DashStyle.Dash }) g.DrawLine(p, x, r.Top, x, r.Bottom);
                    Ui.Draw(g, "当前", f, Ui.Ink, x + 6 * s, r.Top + 4 * s);
                }
            }
            Ui.Draw(g, v.XTitle, f, Ui.Dim, r.Left + r.Width / 2, r.Bottom + 30 * s, 0, 0);
        }

        float Paths(Graphics g, float x, float y, float w, float s, bool paint)
        {
            var levels = v.Paths.Keys.OrderBy(k => k).ToArray();
            const int cols = 3; float gap = 14 * s, cw = (w - (cols - 1) * gap) / cols, ch = 116 * s;
            for (int i = 0; paint && i < levels.Length; i++)
            {
                var box = new RectangleF(x + i % cols * (cw + gap), y + i / cols * (ch + gap), cw, ch);
                Ui.Fill(g, box, 8 * s, Ui.Field);
                Ui.Draw(g, v.Name(levels[i]), Ui.Text(13 * s, true), Ui.Ink, box.Left + 12 * s, box.Top + 8 * s);
                float sx = (box.Width - 24 * s) / 1.25f, left = box.Left + 12 * s, cy = box.Top + 70 * s;
                using (var clip = Ui.Round(box, 8 * s)) g.SetClip(clip);
                using (var pen = new Pen(Color.FromArgb(120, Ui.Accent), 1.4f * s) { LineJoin = LineJoin.Round })
                    foreach (var p in v.Paths[levels[i]])
                        if (p.Length > 1) g.DrawLines(pen, p.Select(q => new PointF(left + q.X * sx, cy + q.Y * sx)).ToArray());
                g.ResetClip();
                using (var o = new Pen(Ui.Ink, 2 * s)) g.DrawEllipse(o, left + sx - 5 * s, cy - 5 * s, 10 * s, 10 * s);
            }
            int rows = (levels.Length + cols - 1) / cols;
            return y + rows * ch + (rows - 1) * gap;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var d = v.D; float s = Ui.Scale(this);
            int near = e.Y < plot.Top || e.Y > plot.Bottom ? -1 : Enumerable.Range(0, d.Levels.Length).OrderBy(i => Math.Abs(PX(d.Levels[i]) - e.X)).First();
            if (near == hover) return;
            hover = near; Invalidate();
            if (near < 0) { tip.Hide(this); return; }
            tip.Show(string.Format("{0}\n用时约多 {1:0.0}%（{2:0}% 到 {3:0}%）\n与最好水平相差不到 5% 的可能性：{4:0}%", v.Name(d.Levels[near]), d.Slower[near] * 100, d.SlowerLow[near] * 100, d.SlowerHigh[near] * 100, d.Prob[near] * 100),
                this, (int)(PX(d.Levels[near]) + 14 * s), (int)(plot.Top + 10 * s));
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; tip.Hide(this); Invalidate(); }
    }
}
