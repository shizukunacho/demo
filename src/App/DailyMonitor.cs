using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace DpiFinder
{
    /// <summary>
    /// 日常监测：每天随机安排一到三档指针速度，统计每次点击前的移动。
    /// 后面的档等用户休息回来再换，不打断操作。同一天内比较，当天状态的好坏会抵消。
    /// 只保存每段的累计值；轨迹算完就丢弃，不记录位置、窗口或键盘。
    /// </summary>
    sealed class DailyMonitor : IDisposable
    {
        const double SplitMs = 400;       // 停这么久视为新的一次移动
        const double MinDistance = 50, MaxMs = 3000, MaxPathRatio = 2, MaxDwellMs = 800;
#if DEBUG
        internal static double BreakMs = 20 * 60000;      // 自动测试时缩短
#else
        const double BreakMs = 20 * 60000;     // 鼠标停这么久算一次休息
#endif

        readonly Store store; readonly RawMouse mouse;
        readonly Timer timer = new Timer { Interval = 2000 };
        readonly Random rnd = new Random();
        readonly List<Sample> buffer = new List<Sample>();
        Action pendingClick; double downAt; Native.POINT downPos;
        double lastMove; bool on, rested; int unsaved, others;     // others：其他鼠标的点击次数；rested：刚休息完，还没换档
        /// <summary>监测的速度正在生效。只有这时才接收鼠标消息，暂停期间不占用任何资源。</summary>
        bool Applied { get { return on; } set { if (value == on) return; on = value; if (on) mouse.Input += OnRaw; else mouse.Input -= OnRaw; } }
        string manualDay;                 // 用户当天手动改过速度，当天不再干预

        public event Action<string> Notify;
        public event Action Changed;
        public bool Suspended { get; set; }       // 正在做短测试时暂停
        public string Status { get; private set; }

        public DailyMonitor(Store store, RawMouse mouse)
        {
            this.store = store; this.mouse = mouse;
            timer.Tick += delegate { Tick(); };
            // 上次没有正常退出时，先恢复用户原来的设置。如果速度已经不是监测设的那一档，说明重启过或用户改过，就不再动它
            var last = store.Days.LastOrDefault();
            if (store.Original != null && last != null && Native.PointerSpeed == last.Speed) Restore();
            else if (store.Original != null) { store.Original = null; store.Save(); }
        }

        public bool Running { get { return store.Monitor.Running; } }
        // 凌晨 4 点换日，避免熬夜时中途变速
        static string Today { get { return DateTime.Now.AddHours(-4).ToString("yyyy-MM-dd"); } }
        DayRecord Day { get { return store.Days.LastOrDefault(d => d.Date == Today); } }

        public void Start(List<int> arms)
        {
            if (arms != null)
            {
                store.Monitor = new MonitorState { Arms = arms };
                store.Days.Clear();
            }
            store.Monitor.Running = true; manualDay = null;
            store.Save();
            Attach();
        }

        public void Attach()
        {
            if (!Running) return;
            lastMove = RawMouse.Now; rested = false;
            timer.Start();
            Tick();
        }

        public void Stop()
        {
            store.Monitor.Running = false;
            Detach();
        }

        void Detach()
        {
            timer.Stop(); buffer.Clear(); pendingClick = null;
            Restore(); Applied = false; store.Save();
            Status = null; Raise();
        }

        void Apply(int speed)
        {
            if (store.Original == null)
            {
                store.Original = new SavedPointer { Speed = Native.PointerSpeed, Accel = Native.PointerAccel };
                store.Save();            // 先记下原值再改动
            }
            if (Native.AccelOn) Native.PointerAccel = new[] { 0, 0, 0 };
            Native.PointerSpeed = speed;
            Applied = true;
        }

        void Restore()
        {
            if (store.Original == null) return;
            Native.PointerSpeed = store.Original.Speed;
            Native.PointerAccel = store.Original.Accel;
            store.Original = null; Applied = false;
            store.Save();
        }

#if DEBUG
        internal void TickNow() { Tick(); }
#endif
        void Tick()
        {
            if (Suspended || Native.FullscreenAppActive())
            {
                if (Applied) { Restore(); buffer.Clear(); pendingClick = null; }
                SetStatus("已自动暂停（全屏程序或测试运行中）");
                return;
            }
            if (manualDay == Today) { SetStatus("你今天手动改过鼠标设置，明天再继续"); return; }
            var day = Day;
            if (Applied && day != null && (Native.PointerSpeed != day.Speed || Native.AccelOn))
            {
                // 尊重用户的手动改动，另一项恢复原样，今天不再记录
                if (Native.PointerSpeed == day.Speed) Native.PointerSpeed = store.Original.Speed;
                else if (!Native.AccelOn) Native.PointerAccel = store.Original.Accel;
                store.Original = null; Applied = false; manualDay = Today; buffer.Clear(); store.Save();
                Say("检测到你改了鼠标设置，今天不再记录，明天继续。");
                return;
            }
            if (day == null)
            {
                // 只在鼠标空闲时换速度，不打断正在进行的操作
                if (Applied && RawMouse.Now - lastMove < 30000) return;
                if (Conclude()) return;
                var last = store.Days.LastOrDefault();
                bool repeat = last != null && !last.Valid;      // 昨天数据太少，同一档重来
                int speed = repeat ? last.Speed : DailyPlan.Next(store, rnd);
                if (repeat) store.Days.Remove(last);
                day = new DayRecord { Date = Today, Speed = speed, Level = store.Dpi * Units.Multiplier(speed) };
                store.Days.Add(day); store.Save();
                Apply(speed); others = 0;
                Say("今天的指针速度已换好，照常使用就行。为避免先入为主，不告诉你是哪一档。");
            }
            else if ((rested || RawMouse.Now - lastMove > BreakMs) && day.N >= DailyPlan.SwitchMoves && store.Days.Count(d => d.Date == Today) < DailyPlan.Periods)
            {
                int speed = DailyPlan.Next(store, rnd, store.Days.Where(d => d.Date == Today).Select(d => d.Speed).ToArray());
                day = new DayRecord { Date = Today, Speed = speed, Level = store.Dpi * Units.Multiplier(speed) };
                store.Days.Add(day); store.Save();
                Apply(speed);
                Say("趁你休息，换了另一档指针速度，照常使用就行。");
            }
            else if (!Applied) Apply(day.Speed);
            rested = false;
            if (unsaved >= 20) { unsaved = 0; store.Save(); }
            var today = store.Days.Where(d => d.Date == Today).ToList(); bool more = today.Count < DailyPlan.Periods;
            if (store.Error != null) SetStatus("数据暂时没能存到磁盘，会继续重试");
            else if (others >= 20 && today.Sum(d => d.N + d.Skipped) == 0) SetStatus("今天用的不是测试时那只鼠标，没有记录");
            else SetStatus(string.Format("监测中：已有 {0} 天有效数据，今天记录了 {1} 次移动{2}", DailyPlan.Dates(store.Days), today.Sum(d => d.N),
                more && day.N >= DailyPlan.SwitchMoves ? "，休息后换下一档" : !more && day.Valid ? "，已够" : ""));
        }

        bool Conclude()
        {
            var d = DailyPlan.Analyse(store.Days);
            if (!DailyPlan.Finished(store.Days, d)) return false;
            store.Monitor.Announced = true;
            Stop();
            Say(d != null && d.Reliable ? "日常监测已有可靠结论，指针速度已恢复原样。打开程序查看方案。" : "监测已满 " + DailyPlan.MaxDays + " 天，没有哪一档明显更好。打开程序查看方案。");
            return true;
        }

        void OnRaw(MouseEventRaw e)
        {
            if (!Applied || e.Absolute) return;
            if (store.MouseId != "" && mouse.DeviceId(e.Device) != store.MouseId) { if (e.LeftDown) others++; return; }   // 忽略触控板和其他鼠标
            Native.POINT p; Native.GetCursorPos(out p);
            if (e.Dx != 0 || e.Dy != 0)
            {
                if (e.Time - lastMove > SplitMs) buffer.Clear();
                if (e.Time - lastMove > BreakMs) { lastMove = e.Time; rested = true; Tick(); return; }      // 从睡眠中唤醒时，移动会先于定时器到达
                if (buffer.Count == 0) buffer.Add(new Sample(e.Time - 8, p.X - e.Dx, p.Y - e.Dy));
                buffer.Add(new Sample(e.Time, p.X, p.Y));
                lastMove = e.Time;
                if (buffer.Count > 40000) buffer.Clear();
            }
            if (e.LeftDown)
            {
                pendingClick = Evaluate(e.Time, p);
                downAt = e.Time; downPos = p; buffer.Clear();
            }
            else if (e.LeftUp)
            {
                // 按下后拖动或长按的不算点击
                bool click = e.Time - downAt < 500 && Math.Abs(p.X - downPos.X) <= 5 && Math.Abs(p.Y - downPos.Y) <= 5;
                if (click && pendingClick != null) { pendingClick(); unsaved++; }
                pendingClick = null; buffer.Clear();
            }
            else if (e.Other) buffer.Clear();     // 滚轮、右键等打断了这次移动
        }

        /// <summary>把点击位置当作目标。闲晃、绕路和犹豫的移动不计入。</summary>
        Action Evaluate(double t, Native.POINT p)
        {
            var day = Day;
            if (day == null || buffer.Count < 4 || t - lastMove > MaxDwellMs) return null;
            double time = t - buffer[0].T;
            var m = Trajectory.Analyse(buffer, t, p.X, p.Y, 16, Math.Max(1, Units.Multiplier(day.Speed)));
            if (m.Distance < MinDistance || time > MaxMs || m.PathRatio > MaxPathRatio) return null;
            return () => day.Add(m.Distance, time, m);
        }

        void Say(string s) { var h = Notify; if (h != null) h(s); Raise(); }
        void SetStatus(string s) { if (s == Status) return; Status = s; Raise(); }
        void Raise() { var h = Changed; if (h != null) h(); }

        /// <summary>退出程序：恢复设置，但下次启动时继续监测。</summary>
        public void Dispose() { timer.Dispose(); Restore(); Applied = false; store.Save(); }
    }
}
