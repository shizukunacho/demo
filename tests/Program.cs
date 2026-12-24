// 1) 单元检查  2) 用模拟用户检验推荐是否可靠。运行：dotnet run -c Release --project tests
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DpiFinder;

static class Program
{
    static int failed;
    static void Check(bool ok, string name) { if (!ok) failed++; Console.WriteLine((ok ? "通过  " : "失败  ") + name); }
    static bool Near(double a, double b, double tol) { return Math.Abs(a - b) <= tol; }

    // 若干段最小急动度移动拼成的轨迹：(开始ms, 时长ms, 位移)
    static MoveStats Move(double target, double width, params (double t, double d, double dx)[] parts)
    {
        double end = parts.Max(p => p.t + p.d) + 80;
        var s = new List<Sample>(); double last = double.NaN;
        for (double t = 0; t <= end; t += 4)
        {
            double x = 0;
            foreach (var p in parts) { double u = Math.Clamp((t - p.t) / p.d, 0, 1); x += p.dx * u * u * u * (10 - 15 * u + 6 * u * u); }
            x = Math.Round(x);
            if (x != last) { s.Add(new Sample(t, x, 0)); last = x; }
        }
        return Trajectory.Analyse(s, end, target, 0, width);
    }

    static void Units_()
    {
        var clean = Move(500, 20, (0, 400, 500));
        Check(clean.Corrections == 0 && !clean.Overshoot && !clean.Stall && Near(clean.Landing, 1, .03), "一次到位");
        var shortOne = Move(500, 20, (0, 350, 440), (380, 200, 60));
        Check(shortOne.Corrections == 1 && !shortOne.Overshoot && Near(shortOne.Landing, .88, .05), "第一下没到位，修正一次");
        var over = Move(500, 20, (0, 300, 560), (330, 200, -60));
        Check(over.Overshoot && over.Corrections == 1 && over.Landing > 1.05, "冲过头再拉回");
        var clutch = Move(900, 20, (0, 300, 450), (550, 300, 450));
        Check(clutch.Stall && !clutch.Overshoot, "中途抬鼠标");
        Check(!Move(500, 20, (0, 350, 490), (600, 150, 10)).Stall, "到目标旁边再停顿不算抬鼠标");

        Check(Near(Units.Cm360(800, 0.022), 51.95, .01), "eDPI 800 的 CS2 约为 51.95 cm/360");
        Check(Near(Units.Edpi(Units.Cm360(280, .07), .022), 280 * .07 / .022, 1e-6), "Valorant 与 CS2 互相换算");
        Check(Units.NearestSpeed(1) == 10 && Units.NearestSpeed(.5) == 6 && Units.NearestSpeed(9) == 20, "Windows 速度倍率");
        Check(Units.MinDpi(30, 1920) > 350 && Units.MinDpi(30, 1920) < 450, "FPS 最低 DPI");
        Check(Stats.Unimodal(new double[] { 3, 1, 2, 0, 4 }, new double[] { 1, 1, 1, 1, 1 }).SequenceEqual(new[] { 3, 1.5, 1.5, 0, 4 }), "先降后升拟合");
        Check(ShortTest.DesktopLevels(800).SequenceEqual(new double[] { 400, 566, 800, 1131, 1600, 2263 }), "桌面档位");
        Check(DailyPlan.Arms(1600, 800, 566, 1131).SequenceEqual(new[] { 5, 6, 8 }) , "日常监测档位 " + string.Join(",", DailyPlan.Arms(1600, 800, 566, 1131)));

        var dir = Path.Combine(Path.GetTempPath(), "dpi" + Guid.NewGuid()); var file = Path.Combine(dir, "d.json");
        var st = Store.Load(file); st.Game = "Valorant"; st.Days.Add(new DayRecord { N = 3 }); st.Save(); st.Save();
        Check(Store.Load(file).Game == "Valorant" && Store.Load(file).Days[0].N == 3, "存取数据");
        File.WriteAllText(file, "{坏"); Check(Store.Load(file).Dpi == 800 && File.Exists(file + ".broken"), "数据损坏时保留备份");
        File.WriteAllText(file, "{\"Dpi\":1600}"); var part = Store.Load(file);
        Check(part.Dpi == 1600 && part.Days != null && part.Monitor.Arms != null, "数据缺少字段时补默认值");
        Directory.Delete(dir, true);

        // 换 DPI 后 eDPI 不变
        var s2 = new Store { Dpi = 800, Game = "CS2 / CS:GO", Sens = 1 };
        var rnd = new Random(3);
        s2.Desktop = Blocks(rnd, ShortTest.DesktopLevels(800), v => Loss(v, 1600, .25, .25), 9, 0.01, 0.05);
        var rec = Recommendation.Build(s2, 800, 1920);
        Check(!rec.KeepDesktop && rec.Dpi > 1200 && Near(rec.Sens * rec.Dpi, 800, 1), "建议 " + rec.Dpi + " DPI 时游戏灵敏度为 " + rec.Sens.ToString("0.###"));
    }

    // 真实规律：最佳点两侧各有平台，超出后按 L 形上升（ln 用时）
    static double Loss(double v, double best, double slowCost, double fastCost)
    {
        double x = Math.Log(v / best, 2);
        return x < 0 ? slowCost * x * x : fastCost * x * x;
    }

    static List<BlockRecord> Blocks(Random r, double[] levels, Func<double, double> loss, int rounds, double blockSd, double trialSd)
    {
        var o = new List<BlockRecord>();
        for (int k = 0; k < rounds; k++)
            foreach (var v in levels)
                o.Add(new BlockRecord { Round = "" + k, Level = v, Feel = 2, LogTime = loss(v) - .04 * Math.Log(1 + k) + blockSd * Stats.Gauss(r) + trialSd / 3 * Stats.Gauss(r) });
        return o;
    }

    static void Simulate()
    {
        Console.WriteLine("\n短测试模拟（组间波动 5%，单次点击波动 30%，每格 300 个模拟用户）");
        Console.WriteLine("用户类型\t轮数\t建议真的够好\t程序自称的把握\t判为可靠\t误判为可靠");
        double worst = 0;
        foreach (var (name, best, slow, fast) in new[] { ("L形,偏800", 800.0, .12, .03), ("山峰,800", 800, .08, .08), ("山峰,1300", 1300, .12, .08), ("最快档外", 3200, .08, .08), ("几乎没差别", 900, .01, .01) })
            foreach (int rounds in new[] { 3, 6, 9 })
            {
                var res = new (bool ok, double conf, bool rel)[300];
                Parallel.For(0, res.Length, i =>
                {
                    var levels = ShortTest.DesktopLevels(800); Func<double, double> f = v => Loss(v, best, slow, fast);
                    var d = ShortTest.Analyse(Blocks(new Random(i * 7919 + rounds), levels, f, rounds, .05, .3));
                    res[i] = (f(d.Best) - levels.Min(f) <= Math.Log(1.05), d.Confidence, d.Reliable);
                });
                Report(name, rounds, res, ref worst);
            }
        Console.WriteLine("\n日常监测模拟（3 档、每天 300 次有效移动、日间波动 5%，按程序的停止规则）");
        Console.WriteLine("用户类型\t平均天数\t建议真的够好\t程序自称的把握\t判为可靠\t误判为可靠");
        foreach (var (name, best, slow, fast) in new[] { ("山峰,800", 800.0, .3, .3), ("最好在慢侧", 560, .3, .3), ("几乎没差别", 800, .02, .02) })
        {
            var res = new (bool ok, double conf, bool rel)[200]; long days = 0;
            Parallel.For(0, res.Length, i =>
            {
                var r = new Random(i * 104729 + 5); Func<double, double> f = v => Loss(v, best, slow, fast);
                var s = new Store { Dpi = 1600 }; s.Monitor.Arms = DailyPlan.Arms(1600, 800, 566, 1131);
                Decision d = null;
                while (!DailyPlan.Finished(s.Days, d))
                {
                    int arm = DailyPlan.Next(s, r); double lv = 1600 * Units.Multiplier(arm), day = .05 * Stats.Gauss(r), farther = .3 * Stats.Gauss(r);
                    var rec = new DayRecord { Date = "" + s.Days.Count, Speed = arm, Level = lv };
                    for (int k = 0; k < 360; k++)
                    {
                        double ld = Math.Log(300) + farther + .7 * Stats.Gauss(r);
                        rec.Add(Math.Exp(ld), Math.Exp(5 + .25 * ld + f(lv) + day - .003 * s.Days.Count + .35 * Stats.Gauss(r)), new MoveStats());
                    }
                    s.Days.Add(rec); d = DailyPlan.Analyse(s.Days);
                }
                System.Threading.Interlocked.Add(ref days, s.Days.Count);
                res[i] = (f(d.Best) - s.Monitor.Arms.Min(a => f(1600 * Units.Multiplier(a))) <= Math.Log(1.05), d.Confidence, d.Reliable);
            });
            Report(name, days / (double)res.Length, res, ref worst);
        }
        Check(worst <= .05, "每类用户中，把不够好的建议误判为可靠的都不超过 5%：最高 " + worst.ToString("P1"));
    }

    static void Report(string name, double n, (bool ok, double conf, bool rel)[] r, ref double worst)
    {
        double wrong = r.Average(x => x.rel && !x.ok ? 1.0 : 0);
        worst = Math.Max(worst, wrong);
        Console.WriteLine($"{name}\t{n:0.#}\t{r.Average(x => x.ok ? 1.0 : 0):P0}\t{r.Average(x => x.conf):P0}\t{r.Average(x => x.rel ? 1.0 : 0):P0}\t{wrong:P1}");
    }

    static int Main() { Units_(); Simulate(); Console.WriteLine(failed == 0 ? "\n全部通过" : "\n失败 " + failed + " 项"); return failed; }
}
