using System;
using System.Collections.Generic;
using System.Linq;

namespace DpiFinder
{
    public sealed class Game
    {
        public string Name; public double Yaw;   // 灵敏度为 1 时每个鼠标计数转动的角度
        public int Digits, MaxDigits;            // 灵敏度一般填几位小数、最多能填几位
        public Game(string n, double y, int digits, int max) { Name = n; Yaw = y; Digits = digits; MaxDigits = max; }

        /// <summary>换成游戏里能填的灵敏度，位数尽量少。误差不到 1%（只能一位时 3%）感觉不出来；和现在的几乎一样时，就用现在的。</summary>
        public double Settable(double v, double now)
        {
            if (v <= 0 || Units.SameSens(v, now)) return v <= 0 ? v : now;
            for (int n = Digits; n < MaxDigits; n++) { double x = Math.Round(v, n); if (x > 0 && Math.Abs(x / v - 1) <= (n == 1 ? 0.03 : 0.01)) return x; }
            return Math.Max(Math.Round(v, MaxDigits), Math.Pow(10, -MaxDigits));
        }
        public override string ToString() { return Name; }

        public static readonly Game[] All =
        {
            new Game("不玩 FPS 游戏", 0, 2, 5),
            new Game("CS2 / CS:GO", 0.022, 2, 5), new Game("Valorant", 0.07, 2, 3),
            new Game("Apex Legends", 0.022, 1, 2), new Game("守望先锋 2", 0.0066, 2, 2),
            new Game("三角洲行动", 0, 2, 2),      // 网上的换算系数互相矛盾（0.0056 到 0.03），显示器距离系数等设置也会影响它，所以让用户在游戏里实测
            new Game("其他游戏", 0, 2, 5),
        };
        public static Game Find(string name) { return All.FirstOrDefault(g => g.Name == name) ?? (name.StartsWith("其他") ? All[All.Length - 1] : All[0]); }   // 旧版本里叫“其他（填写 cm/360）”
        public bool Plays { get { return this != All[0]; } }
        public bool Custom { get { return Plays && Yaw == 0; } }      // 没有可靠的系数，要实测转一圈的距离
    }

    /// <summary>速度单位换算。cm360 = 360° × 2.54 / (DPI × 灵敏度 × yaw)。</summary>
    public static class Units
    {
        public const double Turn = 360 * 2.54;
        public static double Cm360(double edpi, double yaw) { return Turn / (edpi * yaw); }
        public static double Edpi(double cm360, double yaw) { return Turn / (cm360 * yaw); }

        /// <summary>每个计数转动的角度不超过屏幕中心一个像素所需的最低 DPI。</summary>
        public static double MinDpi(double cm360, int screenWidth)
        {
            double pixel = Math.Atan(Math.Tan(Fps.Fov / 2 * Math.PI / 180) / (screenWidth / 2.0)) * 180 / Math.PI;
            return Turn / (cm360 * pixel);
        }

        // Windows 指针速度 1-20 对应的倍率（关闭“提高指针精确度”时）
        static readonly double[] Mult = { 0, 1 / 32.0, 1 / 16.0, .125, .25, .375, .5, .625, .75, .875, 1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 2.75, 3, 3.25, 3.5 };
        public static double Multiplier(int speed) { return Mult[Math.Max(1, Math.Min(20, speed))]; }
        public static int NearestSpeed(double multiplier)
        {
            return Enumerable.Range(1, 20).OrderBy(i => Math.Abs(Math.Log(Mult[i] / multiplier))).First();
        }
        /// <summary>游戏灵敏度。DPI 很高时灵敏度很小，固定三位小数会差出好几个百分点，所以保留三位有效数字。</summary>
        public static string SensText(double v) { return v >= 0.1 || v <= 0 ? v.ToString("0.###") : v.ToString("0." + new string('#', 2 + (int)Math.Ceiling(-Math.Log10(v)))); }
        public static bool SameSens(double a, double b) { return a > 0 && b > 0 && Math.Abs(Math.Log(a / b)) < 0.005; }

        public const double MinInput = 100, MaxInput = 100000;      // 可以填的鼠标 DPI

        /// <summary>按这个速度，指针横穿屏幕时鼠标移动多少毫米。</summary>
        public static double Crossing(double level, int screenWidth) { return screenWidth / level * 25.4; }
        /// <summary>移动不到 8 毫米就横穿屏幕，几乎没法用。多半是把鼠标支持的最高 DPI 当成了正在用的 DPI。</summary>
        public static bool TooFast(double level, int screenWidth) { return Crossing(level, screenWidth) < 8; }

        public static double RoundDpi(double v) { return Math.Max(50, Math.Round(v / 50) * 50); }
    }

    /// <summary>在游戏里实测转一圈：相邻两次点击之间的水平计数。</summary>
    public static class Turns
    {
        /// <summary>转一圈至少要 3 厘米，更短的是平时的小动作。DPI 很高（或填得偏高）时，按 2400 DPI 算，否则真的转了一圈也会被忽略。</summary>
        public static double LeastCounts(double dpi) { return 3 / 2.54 * Math.Min(dpi, 2400); }

        /// <summary>最近两圈方向相同、计数相差不到 3% 时返回平均值，否则返回 0。</summary>
        public static double Counts(IList<long> turns, double least)
        {
            if (turns.Count < 2) return 0;
            double a = turns[turns.Count - 2], b = turns[turns.Count - 1], big = Math.Max(Math.Abs(a), Math.Abs(b));
            return a * b > 0 && Math.Min(Math.Abs(a), Math.Abs(b)) >= least && Math.Abs(a - b) <= 0.03 * big ? Math.Abs(a + b) / 2 : 0;
        }
    }

    public static class Fps
    {
        public const double Fov = 103;                 // 水平视野
        // 固定刻度，每档约 √2 倍（转一圈的厘米数）。首次测中间的 80 到 14 cm，覆盖常见设置
        public const double SlowestCm = 160, FastestCm = 7;
        public static readonly double[] Ladder = new double[] { SlowestCm, 113, 80, 57, 40, 28, 20, 14, 10, FastestCm }.Select(cm => Math.Round(360 / cm, 4)).ToArray();

        /// <summary>要测的 6 档。以上次的建议为中心，最佳速度在范围外时会自动移过去。</summary>
        public static double[] Levels(Decision last)
        {
            int k = last == null ? 4 : Enumerable.Range(0, Ladder.Length).OrderBy(i => Math.Abs(Math.Log(Ladder[i] / last.Best))).First();
            return Ladder.Skip(Math.Max(0, Math.Min(Ladder.Length - 6, k - 2))).Take(6).ToArray();
        }

        /// <summary>换算后的速度离哪个刻度很近，就算作那一档，才能和以后的成绩合并。</summary>
        public static double Snap(double level) { double l = Ladder.OrderBy(v => Math.Abs(Math.Log(v / level))).First(); return Math.Abs(Math.Log(l / level)) < 0.03 ? l : Math.Round(level, 4); }

        /// <summary>已经测到刻度的尽头，再测也不会移动范围。</summary>
        public static bool AtLimit(Decision d) { return d.Faster ? d.Levels[d.Levels.Length - 1] >= Ladder[Ladder.Length - 1] : d.Levels[0] <= Ladder[0]; }
    }

    /// <summary>短测试的档位与分析。</summary>
    public static class ShortTest
    {
        // 第一次测试先把 6 档各测一组，再把最有希望的 4 档各测一组，共 10 组；以后每次 8 组，一轮测完
        public const int Focus = 4, Again = 8;
        static double Step(int i) { return Math.Round(100 * Math.Pow(2, i / 2.0)); }
        public static readonly double[] Ladder = Enumerable.Range(1, 15).Select(Step).ToArray();      // 141 到 18102，每档 √2 倍

        /// <summary>
        /// 接下来测哪几档：从目前最快的一档向两侧展开，最远 3 档，还不够就从中间重复。最佳速度靠近边缘时，会自然移到没测过的档。
        /// top 是不想超过的速度（再快光标就一跳一跳），但比目前最好的快 beyond 档以内总是可以。
        /// </summary>
        public static double[] Next(IList<BlockRecord> data, double[] ladder, int count, double top = double.MaxValue, int beyond = 2)
        {
            double low = data.Min(b => b.Level) * 0.97, high = data.Max(b => b.Level) * 1.03;
            var mean = Stats.Expect(data.Select(b => b.Level).ToArray(), Times(data), data.Select(b => b.Round).ToArray(), ladder);
            int best = Enumerable.Range(0, ladder.Length).Where(i => ladder[i] >= low && ladder[i] <= high).OrderBy(i => mean[i]).First();
            var order = Enumerable.Range(0, ladder.Length).Where(i => Math.Abs(i - best) <= 3 && (ladder[i] <= top || beyond > 0 && i <= best + beyond)).OrderBy(i => Math.Abs(i - best)).ThenBy(i => mean[i]).ToArray();
            return Enumerable.Range(0, count).Select(k => ladder[order[k % order.Length]]).ToArray();
        }

        /// <summary>换算后的速度离哪个刻度很近，就算作那一档，才能和以后的成绩合并。</summary>
        public static double Snap(double level) { double l = Step((int)Math.Round(2 * Math.Log(level / 100, 2))); return Math.Abs(Math.Log(l / level)) < 0.01 ? l : Math.Round(level, 1); }
        public const int EnoughBlocks = 58;     // 测满 7 次仍不可靠的人，再测几乎没有改善，见 tests
        public const int MinBlocks = 26;        // 组数太少时误报“可靠”的风险偏高，见 tests

        /// <summary>最小目标的直径。一个计数跳 gain 远，直径不到 1.42 倍时有些位置怎么移都点不中。</summary>
        public static double SmallTarget(double wanted, double maxGain) { return Math.Max(wanted, 1.5 * maxGain); }

        /// <summary>模拟最快档时光标每次跳动超过 3 像素，就建议先把鼠标调到这个 DPI；不需要时返回 0。</summary>
        public static double BetterDpi(double dpi, double[] levels) { double top = levels.Max(); return top / dpi <= 3 ? 0 : Math.Ceiling(top / 3 / 400) * 400; }

        /// <summary>第一次测试以现在的速度为中心。现在的速度快得离谱时没有参考价值，改从常见范围（566 到 3200）开始。</summary>
        public static double[] FirstLevels(double current) { return DesktopLevels(current > 6400 ? 1131 : current); }

        /// <summary>档位取自固定的等比刻度（每档 √2 倍），所以换了中心值的多次测试也能合并。</summary>
        public static double[] DesktopLevels(double centre)
        {
            int k = (int)Math.Round(Math.Log(centre / 100) / Math.Log(Math.Sqrt(2)));
            k = Math.Max(k, 3);
            return Enumerable.Range(k - 2, 6).Select(Step).ToArray();
        }

        /// <summary>
        /// 每组的平均 ln(用时)，压住走神造成的异常慢点击：先扣除组合难度和整组快慢，
        /// 超出正常波动 2 倍的部分截掉。门槛对所有档位相同，不会偏向某一档。
        /// </summary>
        public static double[] Times(IList<BlockRecord> blocks)
        {
            var y = blocks.Select(b => b.LogTime).ToArray();
            // 旧版本每组 9 次点击，现在 6 次，目标不同，分开处理
            foreach (var same in Enumerable.Range(0, blocks.Count).Where(i => blocks[i].Logs != null && blocks[i].Logs.Length > 0).GroupBy(i => blocks[i].Logs.Length))
            {
                var use = same.ToArray(); int combos = same.Key;
                if (use.Length < 6) continue;
                var hard = new double[combos]; var whole = new double[blocks.Count];
                for (int pass = 0; pass < 4; pass++)
                {
                    for (int c = 0; c < combos; c++) hard[c] = Median(use.Select(i => blocks[i].Logs[c] - whole[i]));
                    foreach (int i in use) whole[i] = Median(blocks[i].Logs.Select((t, c) => t - hard[c]));
                }
                double limit = 2 * 1.4826 * Median(use.SelectMany(i => blocks[i].Logs.Select((t, c) => Math.Abs(t - hard[c] - whole[i]))));
                foreach (int i in use) y[i] = blocks[i].Logs.Select((t, c) => Math.Min(t, hard[c] + whole[i] + limit)).Average();
            }
            return y;
        }

        static double Median(IEnumerable<double> v)
        {
            var a = v.OrderBy(x => x).ToArray(); int n = a.Length;
            return n % 2 == 1 ? a[n / 2] : (a[n / 2 - 1] + a[n / 2]) / 2;
        }

        public static Decision Analyse(IList<BlockRecord> blocks)
        {
            var y = Times(blocks);
            // 每轮一个干扰项，排除每次测试时状态不同。第一次测试的后半段（编号带 +）和前半段是连着测的，
            // 差别只来自练习和疲劳，不会很大（约 5%），所以给它一个先验，省下数据用来比较各档
            var rounds = blocks.Select(b => b.Round.TrimEnd('+')).Distinct().Skip(1).ToList(); int whole = rounds.Count;
            rounds.AddRange(blocks.Select(b => b.Round).Where(r => r.EndsWith("+")).Distinct());
            var d = Stats.Decide(blocks.Select((b, i) => new Unit
            {
                Level = b.Level,
                Y = y[i],
                Preference = 1 / (1 + b.Corrections),
                Nuisance = rounds.Select((r, k) => (k < whole ? b.Round.TrimEnd('+') : b.Round) == r ? 1.0 : 0).ToArray(),
            }).ToList(), rounds.Select((r, k) => k < whole ? 0.0 : 5).ToArray());
            if (d != null) { d.Outside = d.EdgeRisk > 0.2; d.AtEdge = d.EdgeRisk > 0.6; d.Preliminary = blocks.Count < MinBlocks; d.More = (Math.Max(0, MinBlocks - blocks.Count) + Again - 1) / Again; if (d.Preliminary) d.Worth = 0.3; d.Enough = blocks.Count >= EnoughBlocks || d.Prob.Min() > 0.5; }      // 只测过一次时不确定太大，要明显更好才建议换
            return d;
        }
    }

    /// <summary>日常监测：随机区组设计，一天一档。</summary>
    public static class DailyPlan
    {
        public const int Washout = 60;      // 每天换速度后先丢弃的移动次数
        public const int MinMoves = 60;     // 一天至少要有这么多有效移动
        public const int MaxDays = 21;
        // 只比较三档，最佳点可能落在两档之间，把握会略偏高，所以门槛比短测试高一点
        public const double Reliable = 0.96;
        public const int Periods = 3;       // 一天最多测三段：同一天内比较，当天状态的好坏会抵消
        public const int SwitchMoves = 100; // 一段至少有这么多有效移动，才会在休息后换到下一档

        /// <summary>在建议值两侧各取一档，最多三档。</summary>
        public static List<int> Arms(double dpi, double best, double low, double high)
        {
            double r = Math.Max(1.2, Math.Min(1.5, Math.Sqrt(high / low)));
            return new[] { best / r, best, best * r }.Select(e => Units.NearestSpeed(e / dpi)).Distinct().OrderBy(v => v).ToList();
        }

        /// <summary>
        /// 鼠标 DPI 合不合适做监测。Windows 最慢的几档之间相差一倍，DPI 太高时只能用到这几档，比较不出细微差别；
        /// DPI 太低时，调到最快也不够快。不合适时返回应该调到的 DPI，合适时返回 0。
        /// </summary>
        public static double BetterDpi(double dpi, double best, int arms) { return arms >= 2 && dpi <= 4 * best ? 0 : CommonFrom(best * 1.35, best * 1.5); }

        /// <summary>最快一档要放大计数、指针会跳像素时，建议先调到的 DPI；不需要时返回 0。</summary>
        public static double SmoothDpi(double dpi, IList<int> arms) { double top = dpi * Units.Multiplier(arms.Max()); return top <= dpi ? 0 : CommonFrom(top, top); }

        // 优先用鼠标上常见的档位
        static double CommonFrom(double least, double otherwise) { return Recommendation.Common.Where(q => q >= least).DefaultIfEmpty(Units.RoundDpi(otherwise)).First(); }

        public static Decision Analyse(IList<DayRecord> days)
        {
            var valid = days.Where(d => d.Valid).ToList();
            if (valid.Count == 0) return null;
            // 用天内斜率扣除距离的影响：不同日子点击的远近不一样
            double sxy = valid.Sum(d => d.SumDT - d.SumD * d.SumT / d.N), sxx = valid.Sum(d => d.SumDD - d.SumD * d.SumD / d.N);
            double slope = sxx > 0 ? sxy / sxx : 0, meanD = valid.Sum(d => d.SumD) / valid.Sum(d => d.N);
            int arms = valid.Select(d => d.Level).Distinct().Count();
            // 干扰项：逐日的熟练趋势；当天第二段是否整体偏慢（疲劳）
            var dates = valid.Select(d => d.Date).Distinct().ToList();
            var second = valid.Select((d, i) => i > 0 && valid[i - 1].Date == d.Date).ToList();
            bool trend = dates.Count >= arms + 3, later = second.Count(v => v) >= 3 && dates.Count >= 3;
            double mid = (dates.Count - 1) / 2.0;
            var decision = Stats.Decide(valid.Select((d, i) => new Unit
            {
                Level = d.Level,
                Y = d.SumT / d.N - slope * (d.SumD / d.N - meanD),
                Preference = 1 / (1 + d.Corrections / d.N),
                Nuisance = (trend ? new[] { dates.IndexOf(d.Date) - mid } : new double[0]).Concat(later ? new[] { second[i] ? .5 : -.5 } : new double[0]).ToArray(),
                Group = d.Date,
            }).ToList());
            if (decision != null) { decision.Need = Reliable; if (decision.Reliable) decision.Worth = 0.02; }      // 监测期间各档都用过，换过去不用重新适应。没分出高下时，差两三个点不值得改设置
            return decision;
        }

        /// <summary>每档至少两段，并且连续三天算出来都可靠，或到了天数上限。每天都查一次，只看一天容易碰巧过线。</summary>
        public static bool Finished(IList<DayRecord> days, Decision d)
        {
            var valid = days.Where(x => x.Valid).ToList(); int n = Dates(days);
            if (n >= MaxDays) return true;
            if (d == null || !d.Reliable || valid.Count < 6 || valid.GroupBy(x => x.Level).Any(g => g.Count() < 2)) return false;
            var dates = valid.Select(x => x.Date).Distinct().ToList();
            return new[] { 1, 2 }.All(back => { var p = Analyse(valid.Where(x => dates.IndexOf(x.Date) < n - back).ToList()); return p != null && p.Reliable; });
        }

        /// <summary>有有效数据的天数。</summary>
        public static int Dates(IEnumerable<DayRecord> days) { return days.Where(d => d.Valid).Select(d => d.Date).Distinct().Count(); }

        /// <summary>取下一段的档位。每个区组包含所有档各一次、顺序随机；明显较差的档不再安排。used 是当天已经用过的档，尽量不重复。</summary>
        public static int Next(Store s, Random rnd, params int[] used)
        {
            var m = s.Monitor;
            if (m.Queue.All(used.Contains)) { var rest = m.Queue; Fill(s, rnd); m.Queue.AddRange(rest); }
            int at = m.Queue.FindIndex(a => !used.Contains(a));
            if (at < 0) at = m.Queue.FindIndex(a => a != used.Last());      // 只剩两档时，至少不和上一段相同
            int next = m.Queue[at];
            m.Queue.RemoveAt(at);
            return next;
        }

        static void Fill(Store s, Random rnd)
        {
            var m = s.Monitor;
            var d = Analyse(s.Days);
            bool enough = s.Days.Count(x => x.Valid) >= 2 * m.Arms.Count;
            var keep = m.Arms.Where(a => !enough || d == null || d.ProbAt(s.Dpi * Units.Multiplier(a)) >= 0.05).ToList();
            if (keep.Count < 2) keep = m.Arms;
            m.Queue = keep.OrderBy(_ => rnd.Next()).ToList();
        }
    }

    /// <summary>综合各项结果得出的最终设置。</summary>
    public sealed class Recommendation
    {
        public bool HasDesktop, HasFps, FromDaily, KeepDesktop, KeepFps, FpsAlsoFine, DesktopSettled, DesktopPreliminary, FpsSettled, FpsPreliminary, FpsAtEdge, FpsAtLimit, FpsFaster, DesktopAtEdge, DesktopFaster;
        public Decision Desktop, Fps;       // 两种短测试各自的分析
        public double Dpi, Level, DpiLow, DpiHigh, DpiConfidence, StayConfidence;      // Dpi：鼠标要设的值；Level：桌面上的等效速度
        public double[] Others = new double[0];                        // 鼠标调不到 Dpi 时，同样合适的常见档位
        // 很多鼠标没有驱动软件，只能在这些档位里切换。其中 Everywhere 几乎每只鼠标都有
        internal static readonly double[] Common = { 400, 800, 1200, 1600, 2400, 3200, 6400 }, Everywhere = { 400, 800, 1600, 3200 };
        public double Cm360, CmLow, CmHigh, FpsConfidence, Edpi, Sens, MinDpi;
        public int Speed;               // 要设的 Windows 指针速度，0 表示保持现在这样
        // 为了瞄准换了 DPI。Raised：原来的 DPI 太低，准星会跳像素；Lowered：DPI 太高，灵敏度要设成很小的 PlainSens，不好微调
        public bool Raised, Lowered, PointerSlower; public double PlainSens, PointerChange;      // PointerChange：桌面速度变了多少（对数），Windows 只有 20 档，不一定能配得正好
        public bool NeedTurn;      // 还没有这个游戏的系数，要先在游戏里测转一圈，才能给出灵敏度
        public bool DailyReliable; // 日常监测做完了，而且结论可靠
        public bool TurnTooFast;   // 还没测 FPS，但现在转一圈的距离短得没法瞄准

        /// <param name="current">当前等效 DPI（DPI × Windows 倍率）</param>
        public static Recommendation Build(Store s, double current, int screenWidth)
        {
            var r = new Recommendation();
            var shortTest = ShortTest.Analyse(s.Desktop);
            var daily = DailyPlan.Analyse(s.Days);
            r.Desktop = shortTest;
            r.FromDaily = daily != null && DailyPlan.Finished(s.Days, daily);
            r.DailyReliable = r.FromDaily && daily != null && daily.Reliable;
            var d = r.FromDaily ? daily : shortTest;
            double gameDpi = s.Dpi;
            if (d != null)
            {
                r.HasDesktop = true; r.DesktopSettled = r.FromDaily || d.Settled; r.DesktopPreliminary = d.Preliminary; r.DesktopAtEdge = d.Beyond; r.DesktopFaster = d.Faster;
                r.KeepDesktop = Keep(d, current);
                r.Level = Advice(d, current, true);
                r.Dpi = r.KeepDesktop ? s.Dpi : r.Level; r.Speed = r.KeepDesktop ? 0 : 10;      // 不用改时，DPI 和指针速度都保持原样
                r.DpiLow = Units.RoundDpi(d.RangeLow); r.DpiHigh = Units.RoundDpi(d.RangeHigh);
                r.DpiConfidence = d.ProbAt(r.Level); r.StayConfidence = d.ProbAt(current);
                if (!r.KeepDesktop && !Everywhere.Contains(r.Dpi))
                {
                    var fine = Common.Where(q => q != r.Dpi && d.ProbAt(q) >= 0.5).ToList();
                    r.Others = fine.Where(q => q < r.Dpi).OrderByDescending(q => q).Take(1).Concat(fine.Where(q => q > r.Dpi).Take(1)).ToArray();
                }
                gameDpi = r.Dpi;
            }
            var game = Game.Find(s.Game);
            double yaw = game.Yaw, cm = 0;
            if (game.Custom) { yaw = s.CustomYaw; cm = yaw > 0 ? 0 : s.CustomCm; if (yaw <= 0 && cm > 0 && s.Sens > 0) yaw = Units.Turn / (cm * s.Dpi * s.Sens); }
            if (yaw > 0 && s.Sens > 0) cm = Units.Cm360(s.Dpi * s.Sens, yaw);
            var f = r.Fps = ShortTest.Analyse(s.Fps);
            if (f != null)
            {
                r.HasFps = true; r.FpsPreliminary = f.Preliminary; r.FpsFaster = f.Faster; r.FpsAtLimit = f.AtEdge && DpiFinder.Fps.AtLimit(f); r.FpsAtEdge = f.Beyond || r.FpsAtLimit; r.FpsSettled = f.Settled || r.FpsAtLimit;
                r.KeepFps = cm > 0 && Keep(f, 360 / cm);
                r.Cm360 = r.KeepFps ? cm : 360 / f.Best; r.FpsAlsoFine = cm > 0 && !r.KeepFps && f.ProbAt(360 / cm) >= 0.5;
                r.FpsConfidence = f.ProbAt(360 / r.Cm360);
                r.CmLow = 360 / f.RangeHigh; r.CmHigh = 360 / f.RangeLow;
                r.MinDpi = Units.MinDpi(r.Cm360, screenWidth);
                r.Others = r.Others.Where(q => q >= r.MinDpi).ToArray();
            }
            else r.Cm360 = cm;   // 没测过 FPS 时，换 DPI 后保持原来的手感
            if (r.Cm360 > 0 && yaw > 0)
            {
                // 现在快得没法瞄准时，不必保持手感。DPI 调低后，原来的灵敏度往往就在合适范围里，先不改
                double same = s.Sens > 0 ? Units.Cm360(gameDpi * s.Sens, yaw) : 0;
                r.TurnTooFast = f == null && cm < DpiFinder.Fps.FastestCm;
                if (r.TurnTooFast && same >= DpiFinder.Fps.FastestCm && same <= DpiFinder.Fps.SlowestCm) r.Cm360 = same;
                r.Edpi = Units.Edpi(r.Cm360, yaw); r.Sens = r.Edpi / gameDpi;
            }
            else if (game.Custom)
            {
                // 没有系数也能按比例换算；但 DPI 相差几倍时，说明原来的手感本来就不对，要测过才好给建议
                double times = s.Dpi / gameDpi;
                if (f == null && s.Sens > 0 && times <= 4 && times >= 0.25) { r.Edpi = s.Dpi * s.Sens; r.Sens = r.Edpi / gameDpi; }
                else r.NeedTurn = true;
            }
            if (r.Sens > 0 && !r.DesktopAtEdge && !(r.FpsAtEdge && !r.FpsAtLimit)) r.FitAiming(gameDpi, d != null ? r.Level : current, s.Sens, game.MaxDigits, screenWidth);
            if (r.Sens > 0)
            {
                // 其余数值都按真正填进游戏的灵敏度算
                r.Sens = game.Settable(r.Sens, s.Sens); r.Edpi = r.Sens * (r.Dpi > 0 ? r.Dpi : s.Dpi);
                if (yaw > 0) r.Cm360 = Units.Cm360(r.Edpi, yaw);
            }
            return r;
        }

        /// <summary>另一个游戏配合这个方案要用的灵敏度。手感本来就合适的保持不变，只按 DPI 换算；算不出时返回 0。</summary>
        public double SensFor(GameSetting g, double oldDpi)
        {
            double dpi = Dpi > 0 ? Dpi : oldDpi, yaw = g.RealYaw, cm = g.Sens > 0 && yaw > 0 ? Units.Cm360(oldDpi * g.Sens, yaw) : 0;
            bool aim = Fps != null && Cm360 > 0 && yaw > 0 && !(FpsAtEdge && !FpsAtLimit) && (cm <= 0 || !Keep(Fps, 360 / cm));
            return Game.Find(g.Name).Settable(aim ? Units.Edpi(Cm360, yaw) / dpi : g.Sens * oldDpi / dpi, g.Sens);
        }

        /// <summary>DPI 不适合瞄准时，换一个合适的，灵敏度和 Windows 指针速度一起配好，瞄准和桌面的手感都不变。</summary>
        void FitAiming(double dpi, double level, double sens, int digits, int screenWidth)
        {
            bool low = dpi * 1.25 < MinDpi, high = dpi > 3200 && (Sens < (digits <= 2 ? 0.1 : 0.05) || Sens < sens / 5);      // 每个计数超过 1.25 个像素、灵敏度每格差一成以上，才值得为它改设置
            if (!low && !high) return;
            bool wild = Units.TooFast(level, screenWidth);         // 桌面指针本来就快得没法用，不必保持
            double least = Math.Max(low ? MinDpi : Math.Max(1600, MinDpi), wild ? 0 : level / 1.15);      // 不低于桌面速度，指针才不会跳像素
            var fit = Common.Where(q => q >= least).ToList();
            Func<double, double> off = q => Math.Abs(Math.Log(q * Units.Multiplier(Units.NearestSpeed(level / q)) / level));
            double better = wild ? fit.FirstOrDefault() : fit.Where(q => q <= 2 * fit[0]).Concat(fit).FirstOrDefault(q => off(q) < 0.03 || q == fit.Last());      // 优先选 Windows 指针速度正好能配准的
            if (!wild && fit.Count > 0 && off(better) >= 0.03) better = fit[0];
            if (better <= 0 || (low ? better <= dpi : better >= dpi)) return;
            PlainSens = Sens; Raised = low; Lowered = !low; PointerSlower = wild;
            Dpi = better; Sens = Edpi / better; Speed = wild ? 10 : Units.NearestSpeed(level / better); PointerChange = Math.Log(better * Units.Multiplier(Speed) / level); Others = new double[0];
        }

        /// <summary>要推荐的 DPI。常见档位的把握只差一点（1% 以内）时直接推荐它，更容易设置。</summary>
        public static double Settle(Decision d)
        {
            return Common.Where(q => d.ProbAt(q) >= d.ProbAt(d.Best) - 0.01).OrderBy(q => Math.Abs(Math.Log(q / d.Best))).DefaultIfEmpty(Units.RoundDpi(d.Best)).First();
        }

        /// <summary>
        /// 现在的速度是否不用改：换过去多不出多少把握，或只相差不到 10%。
        /// 不能只看“现在的速度有七成把握”就说不用改：模拟里那样做，最难测的一类人误判高达 15%，这样是 3%。
        /// </summary>
        public static bool Keep(Decision d, double current)
        {
            return d.ProbAt(current) >= d.ProbAt(d.Best) - d.Worth || Math.Abs(Math.Log(current / d.Best)) < Math.Log(1.1);
        }

        /// <summary>用户最终看到的建议。</summary>
        public static double Advice(Decision d, double current, bool dpi) { return Keep(d, current) ? current : dpi ? Settle(d) : d.Best; }
    }
}
