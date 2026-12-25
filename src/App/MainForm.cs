using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DpiFinder
{
    sealed class MainForm : Form
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        internal readonly Store Store; internal readonly RawMouse Mouse; internal readonly DailyMonitor Monitor;
        readonly NotifyIcon tray; readonly bool startHidden; bool exiting, toldTray; ArenaForm arena;
        readonly Dictionary<TestMode, Dictionary<double, List<PointF[]>>> paths = new Dictionary<TestMode, Dictionary<double, List<PointF[]>>>();
        bool loading = true;

        // 顶部面板
        sealed class Figure { public string Label, Value; public bool Big; }
        readonly List<Figure> figures = new List<Figure>();
        string kicker = "", advice = "", derived = ""; bool derivedWarn; Recommendation rec;
        readonly UiButton details, share, adopt, firstTest;
        // 测试与设置
        readonly UiButton desktopButton, fpsButton, monitorButton, measure, turn, clear;
        readonly string[] status = { "", "", "" };
        readonly UiInput dpi = new UiInput("鼠标 DPI"), sens = new UiInput("游戏内灵敏度"), cm = new UiInput("转一圈的距离，厘米");
        readonly UiPicker game; readonly UiToggle autostart = new UiToggle("开机自动启动");

        const int W = 980, HeroH = 300, H = 672, Pad = 44, Side = 664;
        static readonly string[,] Steps =
        {
            { "桌面点击", "约 2 分钟，找出适合的鼠标 DPI" },
            { "FPS 瞄准", "约 2 分钟，找出适合的 eDPI 和游戏灵敏度" },
            { "日常监测", "1 到 3 周，随机换几档速度，用真实操作验证" },
        };

        public MainForm(Store store, bool startHidden)
        {
            Store = store; this.startHidden = startHidden;
            Mouse = new RawMouse(); Monitor = new DailyMonitor(store, Mouse);
            Text = "DPI Finder"; BackColor = Ui.Paper; Icon = Ui.MakeIcon();
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

            details = new UiButton("查看详情", Look.OnDeep, ShowDetails);
            share = new UiButton("复制图片", Look.OnDeep, CopyCard);
            adopt = new UiButton("采用方案", Look.Sun, Adopt);
            firstTest = new UiButton("开始第一次测试", Look.Sun, () => BeginTest(TestMode.Desktop));
            desktopButton = new UiButton("开始", Look.Primary, () => BeginTest(TestMode.Desktop));
            fpsButton = new UiButton("开始", Look.Primary, () => BeginTest(TestMode.Fps));
            monitorButton = new UiButton("开始", Look.Primary, ToggleMonitor);
            measure = new UiButton("用尺子测", Look.Quiet, MeasureDpi);
            turn = new UiButton("在游戏里测", Look.Quiet, MeasureTurn);
            clear = new UiButton("清除数据", Look.Quiet, ClearData);
            game = new UiPicker("游戏", Game.All, Game.Find(Store.Game));
            var hero = new HeroPanel(this);
            hero.Controls.Add(details); hero.Controls.Add(share); hero.Controls.Add(adopt); hero.Controls.Add(firstTest);
            Controls.AddRange(new Control[] { hero, desktopButton, fpsButton, monitorButton, dpi, measure, game, sens, cm, turn, autostart, clear });

            dpi.Box.Text = Store.Dpi.ToString("0");
            sens.Box.Text = Store.Sens > 0 ? Store.Sens.ToString("0.######") : ""; cm.Box.Text = Store.CustomCm > 0 ? Store.CustomCm.ToString(Store.CustomCm < 10 ? "0.##" : "0.#") : "";
            autostart.On = AutoStart;
            if (autostart.On && !File.Exists(StartPath)) AutoStart = true;      // 程序换了文件夹，更新启动路径
            loading = false;
            sens.Box.TextChanged += delegate { SaveInputs(); };
            sens.Box.Leave += delegate { if (Game.Find(Store.Game).Custom) { Store.TurnFollows(); Store.Save(); } };
            cm.Box.TextChanged += delegate { if (!loading) { Store.TurnMeasured(Num(cm.Box.Text)); SaveInputs(); } };
            // DPI 等停止输入再生效，否则输入 36000 的途中会先当成 3600
            dpi.Box.TextChanged += delegate { if (!loading) { settle.Stop(); settle.Start(); } };
            dpi.Box.Leave += delegate { TakeDpi(true); };
            dpi.Box.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ActiveControl = null; } };
            MouseDown += delegate { ActiveControl = null; };
            game.Changed += PickGame;
            if (Store.TestedDpi <= 0) Store.TestedDpi = Store.Dpi;
            Store.TurnFollows();      // 旧版本的数据没有系数
            settle.Tick += delegate { settle.Stop(); TakeDpi(false); if (Visible && CanFocus && arena == null && Num(dpi.Box.Text) == Store.Dpi) SettleDpi(); };      // 有别的对话框时，等下次测试前再问
            autostart.Toggled += v => AutoStart = v;

            tray = new NotifyIcon { Icon = Icon, Text = "DPI Finder", Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开", null, delegate { ShowMain(); });
            menu.Items.Add("退出（恢复指针速度）", null, delegate { Quit(); });
            tray.ContextMenuStrip = menu; tray.DoubleClick += delegate { ShowMain(); };
            Monitor.Notify += t => tray.ShowBalloonTip(6000, "DPI Finder", t, ToolTipIcon.Info);
            Monitor.Changed += RefreshView;
            Arrange(); RefreshView();
            Shown += delegate { ActiveControl = null; };
        }

        // ---- 布局与绘制 ----
        float S { get { return Ui.Scale(this); } }
        void Put(Control c, float x, float y, float w, float h) { float s = S; c.SetBounds((int)(x * s), (int)(y * s), (int)(w * s), (int)(h * s)); }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Arrange(); Ui.DeepCaption(this); }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Arrange(); Invalidate(true); }

        float StepY(int i) { return HeroH + 30 + i * 110; }

        void Arrange()
        {
            // 小屏幕配大缩放（例如 1080p 用 150%）时整体缩小一点，否则底部会被任务栏挡住
            var area = (IsHandleCreated ? Screen.FromHandle(Handle) : Screen.FromPoint(Cursor.Position)).WorkingArea; var frame = Size - ClientSize;
            Ui.Fit = Math.Min(1, Math.Min((area.Width - frame.Width) / (W * DeviceDpi / 96f), (area.Height - frame.Height) / (H * DeviceDpi / 96f)));
            ClientSize = new Size((int)(W * S), (int)(H * S));
            Put(Controls[0], 0, 0, W, HeroH);
            Put(details, W - Pad - 104, 28, 104, 36); Put(share, W - Pad - 216, 28, 104, 36); Put(adopt, W - Pad - 328, 28, 104, 36); Put(firstTest, Pad, 150, 176, 44);
            var buttons = new[] { desktopButton, fpsButton, monitorButton };
            for (int i = 0; i < 3; i++) Put(buttons[i], Side - 48 - 92, StepY(i) + 8, 92, 40);
            float x = Side, w = W - Pad - Side, y = HeroH + 30;
            Put(dpi, x, y + 22, w - 104, 42); Put(measure, x + w - 96, y + 22, 96, 42);
            Put(game, x, y + 100, w, 42);
            bool custom = Game.Find(Store.Game).Custom;
            Put(sens, x, y + 178, custom ? 78 : w, 42); Put(cm, x + 86, y + 178, 82, 42); Put(turn, x + 176, y + 178, w - 176, 42);
            Put(autostart, x, H - 60, 160, 36); Put(clear, x + w - 96, H - 60, 96, 36);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; float s = S; g.Clear(Ui.Paper); Ui.Prepare(g);
            using (var line = new Pen(Ui.Line, s))
            {
                for (int i = 0; i < 3; i++)
                {
                    float y = StepY(i);
                    if (i > 0) g.DrawLine(line, Pad * s, (y - 16) * s, (Side - 48) * s, (y - 16) * s);
                    Ui.Draw(g, Steps[i, 0], Ui.Text(18 * s, true), Ui.Ink, Pad * s, y * s);
                    Ui.Draw(g, Steps[i, 1], Ui.Text(13.5f * s), Ui.Dim, Pad * s, (y + 30) * s);
                    Progress(g, i, (y + 58) * s, s);
                }
                g.DrawLine(line, (Side - 24) * s, (HeroH + 30) * s, (Side - 24) * s, (H - 24) * s);
            }
            var lf = Ui.Text(13 * s); float x = Side * s, top = HeroH + 30; var gm = Game.Find(Store.Game);
            Ui.Draw(g, "鼠标 DPI", lf, Ui.Dim, x, (top - 1) * s);
            Ui.Draw(g, "游戏", lf, Ui.Dim, x, (top + 77) * s);
            if (gm.Plays) Ui.Draw(g, gm.Custom ? "灵敏度" : "游戏内灵敏度", lf, Ui.Dim, x, (top + 155) * s);
            if (gm.Custom) Ui.Draw(g, "转一圈（cm）", lf, Ui.Dim, cm.Left, (top + 155) * s);
            Ui.Draw(g, derived, lf, derivedWarn ? Ui.Warn : Ui.Dim, x, (top + (gm.Plays ? 230 : 155)) * s, (W - Pad - Side) * s);
        }

        /// <summary>进度条：短测试以能算出把握的组数为满，日常监测以 6 天为满。</summary>
        void Progress(Graphics g, int i, float y, float s)
        {
            int done = i == 0 ? Store.Desktop.Count * 6 / ShortTest.MinBlocks : i == 1 ? Store.Fps.Count * 6 / ShortTest.MinBlocks : DailyPlan.Dates(Store.Days);
            float x = Pad * s;
            for (int k = 0; k < 6; k++, x += 22 * s) Ui.Fill(g, new RectangleF(x, y + 6 * s, 18 * s, 6 * s), 3 * s, k < done ? Ui.Accent : Ui.Line);
            Ui.Draw(g, status[i], Ui.Text(13 * s), Ui.Dim, x + 8 * s, y);
        }

        sealed class HeroPanel : Panel
        {
            readonly MainForm f;
            public HeroPanel(MainForm f) { this.f = f; DoubleBuffered = true; BackColor = Ui.Deep; }
            protected override void OnPaint(PaintEventArgs e) { Ui.Prepare(e.Graphics); f.PaintHero(e.Graphics, f.S); }
        }

        /// <summary>把当前方案画成一张图放进剪贴板，方便发给朋友。只有画面上这些内容，没有其他个人数据。</summary>
        void CopyCard()
        {
            const float s = 1.5f, foot = 56;
            using (var bmp = new Bitmap((int)(W * s), (int)((HeroH + foot) * s)))
            {
                using (var g = Graphics.FromImage(bmp)) using (var line = new Pen(Ui.DeepLine, s))
                {
                    g.Clear(Ui.Deep); Ui.Prepare(g); PaintHero(g, s);
                    float y = (HeroH + 6) * s;
                    g.DrawLine(line, Pad * s, y, (W - Pad) * s, y);
                    Ui.Draw(g, "DPI Finder", Ui.Text(15 * s, true), Ui.Sun, Pad * s, y + 14 * s);
                    Ui.Draw(g, "约 2 分钟，测出适合你的鼠标 DPI", Ui.Text(14 * s), Ui.OnDeepDim, (W - Pad) * s, y + 15 * s, 0, 1);
                }
                try { Clipboard.SetImage(bmp); share.Text = "已复制"; }
                catch (System.Runtime.InteropServices.ExternalException) { share.Text = "请再点一次"; }      // 剪贴板正被别的程序占用
            }
            var t = new Timer { Interval = 2000 };
            t.Tick += delegate { t.Dispose(); share.Text = "复制图片"; };
            t.Start();
        }

        /// <summary>照方案做还要改什么：manual 要用户自己动手，auto 由程序改 Windows 设置。方案还没定（最佳速度在范围外）时返回 false。</summary>
        static string Times(double slower) { return (slower > 1 ? "慢" : "快") + " " + Math.Max(slower, 1 / slower).ToString("0.#") + " 倍"; }

        bool Changes(out double newDpi, out int speed, out bool newSens, out List<string> manual, out List<string> auto)
        {
            var g = Game.Find(Store.Game); var r = rec; bool fps = g.Plays && r.HasFps;
            newDpi = r.Dpi > 0 ? r.Dpi : Store.Dpi; speed = r.Speed > 0 ? r.Speed : Native.PointerSpeed;
            newSens = g.Plays && r.Edpi > 0 && !Units.SameSens(r.Sens, Store.Sens);
            manual = new List<string>(); auto = new List<string>();
            if (Math.Abs(newDpi - Store.Dpi) >= 1) manual.Add("在鼠标上把 DPI 从 " + Store.Dpi + " 调到 " + newDpi);
            if (newSens) manual.Add(Store.Sens > 0 ? "在游戏里把灵敏度从 " + Units.SensText(Store.Sens) + " 改为 " + Units.SensText(r.Sens) : "在游戏里把灵敏度设为 " + Units.SensText(r.Sens));
            if (Math.Abs(newDpi - Store.Dpi) >= 1)
                foreach (var x in Store.Games.Where(x => x.Sens > 0 && !Units.SameSens(r.SensFor(x, Store.Dpi), x.Sens)).Take(4))
                    manual.Add("也玩" + (x.Name[0] < 128 ? " " : "") + x.Name + (x.Name[x.Name.Length - 1] < 128 ? " " : "") + "的话，把那边的灵敏度从 " + Units.SensText(x.Sens) + " 改为 " + Units.SensText(r.SensFor(x, Store.Dpi)));
            if (Native.PointerSpeed != speed) auto.Add("把 Windows 指针速度从 " + Native.PointerSpeed + " 设为 " + speed);
            if (Native.AccelOn) auto.Add("关闭“提高指针精确度”，让光标移动的距离只由鼠标决定");
            return (r.HasDesktop || fps) && !(r.HasDesktop && r.DesktopAtEdge) && !(fps && r.FpsAtEdge && !r.FpsAtLimit) && manual.Count + auto.Count > 0;
        }

        /// <summary>列出步骤，确认后由程序设好 Windows 的部分，并更新右侧的数值。</summary>
        void Adopt()
        {
            double newDpi; int speed; bool newSens; List<string> manual, auto; var r = rec; var g = Game.Find(Store.Game);
            if (Monitor.Running || !Changes(out newDpi, out speed, out newSens, out manual, out auto)) return;
            string yes = manual.Count > 0 ? "已调好" : "设置";
            string swap = Swap(r, g); if (swap != "") swap += "这时请点“取消”，再在右侧填上实际的 DPI。";
            string body = (manual.Count > 0 ? "请先自己完成：\n· " + string.Join("\n· ", manual) + "\n" + (swap == "" ? "" : swap + "\n") + "\n" : "")
                + (auto.Count > 0 ? "点“" + yes + "”后，程序会：\n· " + string.Join("\n· ", auto) + "\n以后想改回来，可以到 Windows 的鼠标设置里调整。\n\n" : "Windows 的设置不用改。\n\n")
                + (r.NeedTurn && Math.Abs(newDpi - Store.Dpi) >= 1 ? "然后点右侧“在游戏里测”，按算出的数改游戏灵敏度，否则游戏里会" + Times(Store.Dpi / newDpi) + "。\n\n" : "")
                + (g.Custom && newSens && r.Cm360 > 0 && !r.NeedTurn ? string.Format("改好后转一圈应为 {0:0.0} cm，可再点“在游戏里测”核对。\n\n", r.Cm360) : "")
                + "刚换速度会不习惯，请先用几天再判断。";
            if (!UiDialog.Ask(this, "采用这个方案", body, yes, "取消")) return;
            if (auto.Count > 0 && !Native.SavePointer(speed))
                UiDialog.Tell(this, "Windows 设置没有改成功", "请到 Windows 的鼠标设置里，把指针速度设为 " + speed + "，并关闭“提高指针精确度”。");
            if (Math.Abs(newDpi - Store.Dpi) >= 1) foreach (var x in Store.Games.Where(x => x.Sens > 0)) x.Sens = r.SensFor(x, Store.Dpi);
            Store.Dpi = newDpi; ShowDpi();
            if (newSens) sens.Box.Text = Units.SensText(r.Sens);
            if (g.Custom) { if (Store.CustomYaw <= 0 && r.Cm360 > 0) Store.TurnMeasured(r.Cm360); ShowTurn(); }
            Store.DpiKnown = true; Store.TestedDpi = newDpi; Store.Save();      // 用户刚确认在鼠标上调好了，不用再问
            RefreshView();
        }

        void PaintHero(Graphics g, float s)
        {
            float x = Pad * s;
            Ui.Draw(g, kicker, Ui.Text(14 * s), Ui.OnDeepDim, x, 32 * s);
            if (figures.Count == 0)
            {
                Ui.Draw(g, "你适合多少 DPI？", Ui.Text(38 * s, true), Color.White, x, 60 * s);
                Ui.Draw(g, advice, Ui.Text(14 * s), Ui.OnDeepDim, x + 196 * s, 162 * s);
            }
            else
            {
                foreach (var f in figures)
                {
                    var font = Ui.Num((f.Big ? 60 : 32) * s);
                    float w = Math.Max(Ui.Measure(g, f.Value, font).Width, Ui.Measure(g, f.Label, Ui.Text(13 * s)).Width);
                    float baseline = 142 * s, asc = font.Size * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetEmHeight(font.Style);
                    Ui.Draw(g, f.Value, font, Color.White, x, baseline - asc);
                    Ui.Draw(g, f.Label, Ui.Text(13 * s), Ui.OnDeepDim, x, 70 * s);
                    x += w + (f.Big ? 52 : 40) * s;
                }
                Ui.Draw(g, advice, Ui.Text(14 * s), Color.White, Pad * s, 156 * s, (W - 2 * Pad) * s);
            }
            bool has = rec != null && rec.HasDesktop;
            SpeedRuler.Draw(g, new RectangleF(Pad * s, 238 * s, (W - 2 * Pad) * s, 60 * s), s, CurrentLevel, has ? rec.DpiLow : 0, has ? rec.DpiHigh : 0, has ? rec.Level : 0, has && rec.DesktopAtEdge ? "目前最好" : "建议");
        }

        // ---- 设置 ----
        static double Num(string s) { double v; return double.TryParse(s.Normalize(System.Text.NormalizationForm.FormKC).Trim().Replace(',', '.').Replace('。', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0 ? v : 0; }

        /// <summary>采用输入框里的 DPI。done 表示已经离开输入框：数字不能用时恢复原值并说明。</summary>
        void TakeDpi(bool done)
        {
            double v = Num(dpi.Box.Text); bool usable = v >= Units.MinInput && v <= Units.MaxInput;
            if (v == Store.Dpi || !usable && !done) return;
            // 监测中的档位是按旧 DPI 算的，DPI 变了就不能混在一起
            string no = !usable ? v > 0 ? "DPI 应该在 " + Units.MinInput + " 到 " + Units.MaxInput + " 之间" : "" : Store.Monitor.Running ? "监测中不能修改 DPI" : null;
            if (no != null)
            {
                ShowDpi();
                if (no != "" && IsHandleCreated) BeginInvoke((Action)(() => UiDialog.Tell(this, no, usable ? "各档速度是按现在的 DPI 算的。要换 DPI，请先停止日常监测。" : "已恢复成原来的 " + Store.Dpi + "。")));
                return;
            }
            Store.Dpi = v; Store.DpiKnown = true; if (Game.Find(Store.Game).Custom) ShowTurn();
            Store.Save(); RefreshView();
        }
        void ShowDpi() { settle.Stop(); loading = true; dpi.Box.Text = Store.Dpi.ToString("0"); loading = false; }
        void ShowTurn()
        {
            if (Store.CustomYaw > 0 || !sens.Box.Focused) Store.TurnFollows();      // 灵敏度还没输完时（1.5 的途中是 1），不能拿它算系数
            if (cm.Box.Focused) return;      // 正在输入，不要改动
            loading = true; cm.Box.Text = Store.CustomCm > 0 ? Store.CustomCm.ToString(Store.CustomCm < 10 ? "0.##" : "0.#") : ""; loading = false;
        }
        static int ScreenWidth { get { return Screen.PrimaryScreen.Bounds.Width; } }

        void PickGame()
        {
            var g = (Game)game.Selected;
            Store.SwitchGame(g.Name);
            loading = true; sens.Box.Text = Store.Sens > 0 ? Store.Sens.ToString("0.######") : ""; cm.Box.Text = ""; loading = false;
            if (g.Custom) ShowTurn();
            Store.Save(); Arrange(); RefreshView();
        }

        void SaveInputs()
        {
            if (loading) return;
            Store.Sens = Num(sens.Box.Text);
            if (Game.Find(Store.Game).Custom) ShowTurn();
            Store.Save(); Arrange(); RefreshView();
        }

        void MeasureDpi()
        {
            if (Measured()) SettleDpi();
        }

        bool Measured()
        {
            using (var f = new RulerForm(Mouse))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                if (Store.Monitor.Running && f.Dpi != Store.Dpi) { UiDialog.Tell(this, "测得 " + f.Dpi + " DPI", "和现在填的 " + Store.Dpi + " 不一样。监测中不能修改，请先停止日常监测，再改右侧的数字。"); return false; }
                Store.Dpi = f.Dpi; ShowDpi(); if (Game.Find(Store.Game).Custom) ShowTurn();
            }
            Store.DpiKnown = true; Store.Save(); RefreshView();
            return true;
        }

        readonly Timer settle = new Timer { Interval = 1500 };
        /// <summary>改了 DPI 时，问清楚已有成绩还算不算数。返回 false 表示用户没有回答。</summary>
        bool SettleDpi()
        {
            double was = Store.TestedDpi, now = Store.Dpi;
            if (was > 0 && was != now && Store.Desktop.Count + Store.Fps.Count + Store.Days.Count > 0)
            {
                int k = UiDialog.Pick(this, "DPI 从 " + was + " 改成了 " + now, "是刚在鼠标上调的，还是之前填错了？\n\n刚调的：已有成绩照常使用。\n之前填错了：已有成绩会按 " + now + " 重新换算。", "刚调的", "之前填错了");
                if (k == 0) return false;
                if (k == 2) { Store.Rescale(now / was); paths.Clear(); }
            }
            Store.TestedDpi = now; Store.Save(); RefreshView();
            return true;
        }

        /// <summary>测试的一切都以鼠标 DPI 为准，填错了，算出的 DPI 会错同样的倍数。所以开始前先确认。</summary>
        bool DpiReady()
        {
            settle.Stop();
            if (!Store.DpiKnown)
            {
                int k = UiDialog.Pick(this, "先确认鼠标的 DPI", "现在填的是 " + Store.Dpi + "。填错了，算出的结果也会错同样的倍数。\n\n可以在鼠标驱动里查到。不确定就量一下，半分钟就好，没有尺子也可以用银行卡。", "就是 " + Store.Dpi, "量一下");
                if (k == 0) return false;
                if (k == 2) { if (!Measured()) return false; }
                else { Store.DpiKnown = true; Store.Save(); }
            }
            return SettleDpi();
        }

        internal void MeasureTurn()
        {
            if (!Game.Find(Store.Game).Custom) return;
            DialogResult r;
            using (var f = new TurnForm(Mouse, Store.Dpi)) { r = f.ShowDialog(this); if (r == DialogResult.OK) cm.Box.Text = f.CmText; }
            if (r == DialogResult.Retry) Program.Elevate();
        }

        static string StartPath { get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return ((k == null ? null : k.GetValue("DpiFinder") as string) ?? "").Replace(" --tray", "").Trim('"'); } }
        static bool AutoStart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("DpiFinder") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("DpiFinder", "\"" + Application.ExecutablePath + "\" --tray"); else k.DeleteValue("DpiFinder", false);
            }
        }

        /// <summary>用户原来的指针设置（监测期间系统里是临时值）。</summary>
        double CurrentLevel { get { return Store.Dpi * Units.Multiplier(Store.Original != null ? Store.Original.Speed : Native.PointerSpeed); } }
        bool UserAccel { get { return Store.Original != null ? Store.Original.Accel[2] != 0 : Native.AccelOn; } }

        // ---- 测试 ----
        /// <summary>接下来测哪几档。还没有成绩时测固定的 6 档（first），之后看哪几档最有希望。</summary>
        double[] LevelsFor(TestMode mode, out bool first)
        {
            var data = mode == TestMode.Desktop ? Store.Desktop : Store.Fps; first = ShortTest.Analyse(data) == null;
            return mode == TestMode.Fps ? first ? Fps.Levels(null) : ShortTest.Next(data, Fps.Ladder, ShortTest.Again)
                : first ? ShortTest.FirstLevels(CurrentLevel) : ShortTest.Next(data, ShortTest.Ladder, ShortTest.Again, 3 * Store.Dpi);
        }

        void BeginTest(TestMode mode)
        {
            if (!DpiReady()) return;
            bool first; double better = mode == TestMode.Desktop ? ShortTest.BetterDpi(Store.Dpi, LevelsFor(mode, out first)) : 0;
            if (better > 0 && UiDialog.Ask(this, "先把鼠标调到 " + better + " DPI", "这次要测更快的速度。按现在的 " + Store.Dpi + " DPI，光标会一跳一跳，快的几档会吃亏。\n\n请先在鼠标上调高 DPI，再更新右侧的“鼠标 DPI”。已有的成绩不受影响。", "我去调", "直接测")) return;
            RunTest(mode);
        }

        internal ArenaForm RunTest(TestMode mode)
        {
            var data = mode == TestMode.Desktop ? Store.Desktop : Store.Fps;
            bool first; var levels = LevelsFor(mode, out first);
            Monitor.Suspended = true; Enabled = false;      // 双屏时主窗口仍看得见，避免同时开两个测试
            arena = new ArenaForm(mode, Store.Dpi, levels, first, Mouse, round => { data.AddRange(round); Store.Save(); });
            arena.FormClosed += delegate
            {
                Monitor.Suspended = false; Enabled = true;
                if (!string.IsNullOrEmpty(arena.MouseId)) Store.MouseId = arena.MouseId;
                if (arena.Paths.Count > 0) paths[mode] = arena.Paths;
                arena.Dispose(); arena = null; if (exiting) return;
                bool saved = Store.Save(); RefreshView(); ShowMain();
                if (!saved) UiDialog.Tell(this, "成绩还没有存到磁盘", "请先不要关闭程序。检查磁盘空间，或让杀毒软件放行本程序，再随便改一下右侧的设置，程序会重新保存。\n\n" + Store.Error);
            };
            arena.Show();
            return arena;
        }

        void ToggleMonitor()
        {
            if (Monitor.Running) { Monitor.Stop(); return; }
            if (!DpiReady()) return;
            // 有没做完的数据就接着做
            if (Store.Monitor.Arms.Count > 0 && Store.Days.Count > 0 && !Store.Monitor.Announced
                && Store.Days.All(d => Math.Abs(d.Level - Store.Dpi * Units.Multiplier(d.Speed)) < 1))
            {
                int k = UiDialog.Pick(this, "接着上次继续吗？", "上次的监测数据还在，可以接着积累。选“重新开始”会清空这些数据。", "接着监测", "重新开始");
                if (k == 1) Monitor.Start(null);
                if (k != 2) return;
            }

            var s = ShortTest.Analyse(Store.Desktop);
            if (s == null) { UiDialog.Tell(this, "先做一次桌面点击测试", "日常监测会在桌面测试给出的范围内比较，所以要先测一次。"); return; }
            if (s.Beyond) { UiDialog.Tell(this, "先再做一次桌面点击测试", "上次的结果显示，最适合你的速度可能在测试范围以外。现在就监测几周，可能根本没比较到它。"); return; }
            var arms = DailyPlan.Arms(Store.Dpi, s.Best, s.RangeLow, s.RangeHigh);
            double fit = DailyPlan.BetterDpi(Store.Dpi, s.Best, arms.Count);
            if (fit > 0)
            {
                UiDialog.Tell(this, "请先把鼠标调到 " + fit + " DPI", "按现在的 " + Store.Dpi + " DPI，Windows 调不出合适的几档速度来比较。在鼠标上调好后，更新右侧的数字，再开始监测。");
                return;
            }
            int had = DailyPlan.Dates(Store.Days); double smooth = DailyPlan.SmoothDpi(Store.Dpi, arms);
            string msg = (had > 0 ? "注意：之前 " + had + " 天的监测数据" + (rec.FromDaily ? "和结论" : "") + "会清空。\n\n" : "") + "每天随机用一到三档指针速度，都在你的合适区间附近。当天再换档时，会等你离开电脑 20 分钟以上，不打断操作。\n\n"
                + "只统计点击前的鼠标移动，每档只存一组汇总数字。不记录键盘、窗口和屏幕内容，不联网。\n\n"
                + "遇到全屏游戏会自动暂停。停止或退出后，恢复你原来的设置。"
                + (AutoStart ? "" : "\n\n电脑重启后，要再打开本程序才会继续。也可以勾选“开机自动启动”。")
                + (UserAccel ? "\n\n期间会临时关闭“提高指针精确度”，否则各档无法比较。" : "")
                + (smooth > 0 ? "\n\n部分档位会让指针跳像素。先把鼠标调到 " + smooth + " DPI 再开始，结果更准。" : "");
            if (UiDialog.Ask(this, "开始日常监测？", msg, "开始监测", "取消")) Monitor.Start(arms);
        }

        // ---- 展示 ----
        // 用户在 Windows 里改了指针速度或加速，回到窗口时（或收到系统通知时）马上更新，不让旧提示留在画面上
        double shownLevel; bool shownAccel;
        void CheckPointer() { if (!loading && arena == null && !exiting && (CurrentLevel != shownLevel || UserAccel != shownAccel)) RefreshView(); }
        protected override void OnActivated(EventArgs e) { base.OnActivated(e); CheckPointer(); }

        internal void RefreshView()
        {
            shownLevel = CurrentLevel; shownAccel = UserAccel;
            var g = Game.Find(Store.Game);
            sens.Visible = g.Plays; cm.Visible = turn.Visible = g.Custom;
            double edpi = Store.Dpi * Store.Sens;
            derivedWarn = UserAccel;
            derived = UserAccel ? "请在 Windows 里关闭“提高指针精确度”"
                : g.Custom && Store.Sens <= 0 && Store.CustomYaw > 0 ? "这个游戏测过了，填上现在的灵敏度就行"
                : g.Custom && (Store.Sens <= 0 || Store.CustomCm <= 0) ? "填好这两项，才能算出游戏灵敏度"
                : g.Custom ? string.Format("eDPI {0:0.#}", edpi)
                : g.Yaw > 0 && Store.Sens > 0 ? string.Format("eDPI {0:0.#}，转一圈 {1:0.0} cm", edpi, Units.Cm360(edpi, g.Yaw))
                : Units.TooFast(CurrentLevel, ScreenWidth) ? string.Format("按这个速度，鼠标移动 {0:0.0} 毫米就横穿屏幕", Units.Crossing(CurrentLevel, ScreenWidth))
                : string.Format("Windows 指针速度 {0} / 20，相当于 {1:0} DPI", Store.Original != null ? Store.Original.Speed : Native.PointerSpeed, CurrentLevel);

            int days = DailyPlan.Dates(Store.Days);
            fpsButton.Enabled = g.Plays;
            monitorButton.Text = Monitor.Running ? "停止" : "开始"; monitorButton.Look = Monitor.Running ? Look.Quiet : Look.Primary;
            tray.Text = Monitor.Running ? "DPI Finder：监测中" : "DPI Finder";
            rec = Recommendation.Build(Store, CurrentLevel, Screen.PrimaryScreen.Bounds.Width);
            status[2] = Monitor.Running ? Monitor.Status ?? "监测中" : rec.FromDaily ? "已完成，共 " + days + " 天，" + (rec.DailyReliable ? "结论可靠" : "没分出高下") : days > 0 ? "已停止，有 " + days + " 天数据" : "还没开始";
            status[0] = Describe(Store.Desktop, rec.Desktop, false, rec.FromDaily); status[1] = g.Plays ? Describe(Store.Fps, rec.Fps, rec.FpsAtLimit, false) : "先在右边选择游戏";
            ShowAdvice(rec, g);
            turn.Look = rec.NeedTurn && figures.Count > 0 ? Look.Primary : Look.Quiet;
            details.Visible = Store.Desktop.Count + Store.Fps.Count > 0; firstTest.Visible = figures.Count == 0; share.Visible = figures.Count > 0;
            double newDpi; int speed; bool newSens; List<string> manual, auto;
            adopt.Visible = !Monitor.Running && Changes(out newDpi, out speed, out newSens, out manual, out auto);
            Invalidate(true);
        }

        /// <summary>这一项还要不要再测。</summary>
        static string Describe(List<BlockRecord> b, Decision d, bool limit, bool daily)
        {
            if (d == null) return b.Count > 0 ? "上次没测完，请重测" : "还没测";
            string n = "已测 " + b.Count + " 组，";
            return daily ? n + "以日常监测为准" : d.Preliminary ? "再测 " + d.More + " 次，结果才可靠" : d.Beyond && !limit ? n + "再测一次会移动范围"
                : d.Reliable ? n + "结果可靠" : d.Settled || limit ? n + "不用再测" : n + "再测一次会更准";
        }

        static string More(Decision d) { return "再测 " + d.More + " 次（每次约 1 分半）才能算出把握。"; }
        static string Beyond(string what, bool faster) { return what + "时，你可能适合更" + (faster ? "快" : "慢") + "的速度。再测一次，程序会自动移动范围。"; }

        void ShowAdvice(Recommendation r, Game g)
        {
            figures.Clear();
            if (!r.HasDesktop && !r.HasFps) { kicker = "DPI Finder"; advice = "约 2 分钟。不用改鼠标设置，程序会自己模拟不同的速度。"; return; }
            bool fpsMoves = g.Plays && r.HasFps && r.FpsAtEdge && !r.FpsAtLimit, both = fpsMoves && r.DesktopAtEdge && r.FpsFaster == r.DesktopFaster;
            bool sure = (!r.HasDesktop || r.DesktopSettled) && (!g.Plays || !r.HasFps || r.FpsSettled);
            var a = new List<string>();
            bool moved = r.Raised || r.Lowered;
            if (r.Dpi > 0) figures.Add(new Figure { Label = "鼠标 DPI", Value = r.Dpi.ToString("0"), Big = true });
            if (r.HasDesktop)
            {
                // 把握只对测过的档位成立，最佳速度可能在范围外、或只测了一次时不能报这个数字
                a.Add(r.DesktopAtEdge ? Beyond(both ? "桌面点击和瞄准" : "桌面点击", r.DesktopFaster)
                    : r.DesktopPreliminary ? (r.KeepDesktop ? "现在的桌面速度可以先不改。" : "可以先用这个 DPI，Windows 指针速度设为 " + r.Speed + "。") + More(r.Desktop)
                    : string.Format("{0}{1}有 {2:0}% 的把握：{3}点击用时与你的最好水平相差不到 5%。{4}",
                    !r.KeepDesktop ? "" : moved || Math.Abs(r.Level - r.Dpi) < 1 ? "桌面速度不用改。" : "桌面速度不用改，Windows 指针速度也保持现在这样。", r.FromDaily ? "日常监测" : "桌面测试", Math.Min(99, r.DpiConfidence * 100),
                    r.KeepDesktop ? "" : "用这个 DPI，", r.KeepDesktop ? "" : "Windows 指针速度请设为 " + r.Speed + "。")
                    + (!r.KeepDesktop && !moved && r.StayConfidence >= 0.5 ? string.Format("\n现在的速度也有 {0:0}% 的把握够好，不想换可以不换。", r.StayConfidence * 100) : ""));
            }
            if (g.Plays && (r.Cm360 > 0 || r.Edpi > 0))
            {
                if (r.Edpi > 0)
                {
                    figures.Add(new Figure { Label = "游戏灵敏度", Value = Units.SensText(r.Sens), Big = true });
                    figures.Add(new Figure { Label = "eDPI", Value = r.Edpi.ToString("0.#") });
                }
                if (r.Cm360 > 0) figures.Add(new Figure { Label = "转一圈", Value = r.Cm360.ToString("0.0") + " cm", Big = r.Edpi <= 0 });
                double useDpi = r.Dpi > 0 ? r.Dpi : Store.Dpi;
                if (!both) a.Add(r.TurnTooFast ? string.Format("现在转一圈只要 {0:0.0#} cm，快得很难瞄准。{1}做一次 FPS 瞄准，找出合适的灵敏度。", 360 / FpsLevel(), useDpi < Store.Dpi && Units.SameSens(r.Sens, Store.Sens) ? "先只降 DPI、不改灵敏度，再" : "请") : !r.HasFps ? useDpi == Store.Dpi ? "还没测 FPS 瞄准，先保持现在的游戏灵敏度。" : "游戏灵敏度已按新 DPI 换算，瞄准手感不变。"
                    : r.FpsAtEdge ? r.FpsAtLimit ? "瞄准时，程序能测的最" + (r.FpsFaster ? "快" : "慢") + "一档成绩最好。请以此为起点按手感微调。" : Beyond("瞄准", r.FpsFaster)
                    : r.FpsPreliminary ? string.Format("瞄准时转一圈 {0:0} 到 {1:0} cm 可能都合适{2}。{3}", r.CmLow, r.CmHigh, r.KeepFps ? "，现在的手感可以先不改" : "", r.NeedTurn ? "" : More(r.Fps))
                    : string.Format("{3}转一圈 {0:0} 到 {1:0} cm 都合适{2}。", r.CmLow, r.CmHigh, r.FpsAlsoFine ? Math.Abs(useDpi - Store.Dpi) < 1 || Store.Sens <= 0 ? "，现在的手感也在其中，不想改可以不改"
                        : "。想保持现在的手感，灵敏度设为 " + Units.SensText(g.Settable(Store.Dpi * Store.Sens / useDpi, Store.Sens)) + " 也可以" : !r.KeepFps ? "" : Units.SameSens(r.Sens, Store.Sens) || r.Edpi <= 0 ? "，现在的手感不用改"
                        : "。现在的手感不用改，但换 DPI 后要把灵敏度改为 " + Units.SensText(r.Sens),
                        r.NeedTurn ? "瞄准时" : string.Format("瞄准测试有 {0:0}% 的把握，这个手感够好；", Math.Min(99, r.FpsConfidence * 100))));
            }
            if (moved)
                a.Add((r.Raised ? string.Format("鼠标升到 {0} DPI，是因为低于 {1} 时准星会跳像素。", r.Dpi, Units.RoundDpi(r.MinDpi)) : string.Format("鼠标降到 {0} DPI，是因为不降的话，灵敏度要设成 {1}，{2}。", r.Dpi, Units.SensText(r.PlainSens), g.MaxDigits <= 2 ? "而游戏里只能填两位小数" : "游戏里不好微调"))
                    + (r.PointerSlower ? "瞄准手感不变，桌面指针会变慢。" : r.HasDesktop && !r.KeepDesktop ? "" : "同时把 Windows 指针速度设为 " + r.Speed + (Math.Abs(r.PointerChange) < 0.03 ? "，桌面手感不变。" : Math.Abs(r.PointerChange) < 0.12 ? "，桌面手感几乎不变。" : "，桌面指针只会稍" + (r.PointerChange > 0 ? "快" : "慢") + "一点。")));
            if (r.NeedTurn && !fpsMoves)
            {
                string how = "点右侧“在游戏里测”转两圈，就能算出" + (g.Name == "其他游戏" ? "游戏" : g.Name + "的") + "灵敏度。";
                if (r.HasFps) a[a.Count - 1] += "还差一步：" + how;
                else if (r.Dpi > 0 && Math.Abs(r.Dpi - Store.Dpi) >= 1) a.Add("换 DPI 后游戏里会" + Times(Store.Dpi / r.Dpi) + "。" + how);
            }
            string swap = Swap(r, g);
            if (swap != "" && string.Join("\n", a).Count(c => c == '\n') < 2) a.Add(swap);      // 最多三行，再多会碰到下面的标尺；“采用方案”里总会说明
            kicker = figures.Count == 0 ? "DPI Finder" : sure ? r.NeedTurn && (r.HasFps || a.Count > 1) ? "还差一步" : "你的方案" : r.DesktopAtEdge || fpsMoves ? "还没测到最佳速度，再测一次" : "初步方案，再测一次会更准";
            advice = figures.Count == 0 ? "先做桌面点击测试，约 2 分钟。" : string.Join("\n", a);
        }

        /// <summary>鼠标调不到建议的 DPI 时怎么办。</summary>
        string Swap(Recommendation r, Game g)
        {
            if (!r.HasDesktop || r.DesktopAtEdge || r.Others.Length == 0) return "";
            return string.Format("鼠标没有 {0} 这一档时，用 {1} 也合适{2}。", r.Dpi, string.Join(" 或 ", r.Others),
                g.Plays && r.Edpi > 0 ? "，游戏灵敏度相应设为 " + string.Join(" 或 ", r.Others.Select(q => Units.SensText(g.Settable(r.Edpi / q, Store.Sens)))) : "");
        }

        internal void ShowDetails() { ShowDetails(rec != null && rec.FromDaily ? "日常监测" : null); }

        void ShowDetails(string tab)
        {
            Dictionary<double, List<PointF[]>> p;
            var views = new List<ResultView>
            {
                ResultView.FromShort("桌面点击", "等效 DPI（越靠右越快）", Store.Desktop, CurrentLevel, l => l.ToString("0") + " DPI", true, paths.TryGetValue(TestMode.Desktop, out p) ? p : null),
                ResultView.FromShort("FPS 瞄准", "转一圈的距离（越靠右越快）", Store.Fps, FpsLevel(), l => (360 / l).ToString("0") + " cm", false, paths.TryGetValue(TestMode.Fps, out p) ? p : null),
                ResultView.FromDaily(Store.Days, CurrentLevel),
            }.Where(v => v != null).ToList();
            // 瞄准的手感可以跨游戏通用，顺便给出其他游戏里等效的灵敏度
            var aim = views.FirstOrDefault(v => v.Title == "FPS 瞄准");
            if (aim != null && rec.HasFps && !(rec.FpsAtEdge && !rec.FpsAtLimit))
            {
                double useDpi = rec.Dpi > 0 ? rec.Dpi : Store.Dpi;
                var same = Game.All.Where(g => g.Plays && g.Name != Game.Find(Store.Game).Name).Select(g => Store.Games.FirstOrDefault(x => x.Name == g.Name) ?? new GameSetting { Name = g.Name }).Where(x => x.RealYaw > 0)
                    .Select(x => x.Name + "：" + Units.SensText(Game.Find(x.Name).Settable(Units.Edpi(rec.Cm360, x.RealYaw) / useDpi, x.Sens))).ToArray();
                aim.Notes.Add(string.Format("在其他游戏里要同样的手感（{0} DPI，转一圈 {1:0.0} cm），灵敏度设为：", useDpi, rec.Cm360));
                aim.Notes.Add(string.Join("；", same));
            }
            if (views.Count > 0) new ResultForm(views, tab) { Icon = Icon }.Show(this);
        }

        double FpsLevel()
        {
            var g = Game.Find(Store.Game);
            double c = g.Custom ? Store.CustomCm : g.Yaw > 0 && Store.Sens > 0 ? Units.Cm360(Store.Dpi * Store.Sens, g.Yaw) : 0;
            return c > 0 ? 360 / c : 0;
        }

        void ClearData()
        {
            if (!UiDialog.Ask(this, "清除全部数据？", "所有测试成绩和监测数据都会删除，无法恢复。", "清除", "取消")) return;
            if (Monitor.Running) Monitor.Stop();
            Store.Desktop.Clear(); Store.Fps.Clear(); Store.Days.Clear(); Store.Monitor = new MonitorState(); Store.MouseId = ""; paths.Clear();
            Store.Save(); RefreshView();
        }

        // ---- 窗口与托盘 ----
        protected override void SetVisibleCore(bool value)
        {
            if (startHidden && !IsHandleCreated) { CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }

        internal void Quit() { exiting = true; Close(); }
        internal void ShowMain() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Program.ShowMessage) ShowMain();
            base.WndProc(ref m);
            if (m.Msg == 0x1A && Visible) CheckPointer();      // WM_SETTINGCHANGE
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 监测中点关闭按钮只收进托盘；关机、注销时正常退出并恢复设置
            if (e.CloseReason == CloseReason.UserClosing && !exiting && Monitor.Running)
            {
                e.Cancel = true; Hide();
                if (!toldTray) { toldTray = true; tray.ShowBalloonTip(5000, Text, "监测继续在后台进行。要退出请右键托盘图标。", ToolTipIcon.Info); }
                return;
            }
            if (arena != null) { exiting = true; arena.Close(); }      // 测试中从托盘退出
            Monitor.Dispose(); tray.Visible = false; tray.Dispose(); Mouse.Dispose();
            base.OnFormClosing(e);
        }
    }
}
