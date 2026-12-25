// 1) 单元检查  2) 用模拟用户检验推荐是否可靠。运行：dotnet run -c Release --project tests
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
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
        return Trajectory.Analyse(s, end, target, 0, width, 1);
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

        // 手的动作相同时，倍率高低（计数粗细）不应改变轨迹分析的结果
        var fine = Coarse(.5); var coarse = Coarse(5.66);
        Check(Math.Abs(fine.corrections - coarse.corrections) < .12 && fine.stalls > .97 && coarse.stalls > .97,
            string.Format("计数粗细不影响轨迹分析：修正 {0:0.00} 与 {1:0.00} 次，停顿检出 {2:P0} 与 {3:P0}", fine.corrections, coarse.corrections, fine.stalls, coarse.stalls));

        bool reach = true; var rg = new Random(4);
        foreach (double gain in new[] { 1, 2.83, 5.66, 8 })
            for (int i = 0; i < 2000; i++)
            {
                double ox = gain * rg.NextDouble(), oy = gain * rg.NextDouble(), near = new[] { (0.0, 0.0), (gain, 0), (0, gain), (gain, gain) }.Min(q => Math.Sqrt(Math.Pow(q.Item1 - ox, 2) + Math.Pow(q.Item2 - oy, 2)));
                reach &= near <= ShortTest.SmallTarget(6, gain) / 2;
            }
        Check(reach, "计数再粗，最小的圆点也点得到");
        Check(ShortTest.BetterDpi(800, ShortTest.DesktopLevels(800)) == 0 && ShortTest.BetterDpi(800, ShortTest.DesktopLevels(1600)) == 1600, "需要时才建议调高 DPI");

        // 接下来测哪几档
        Func<double, int, double[]> next = (best, count) => ShortTest.Next(Blocks(new Random(3), ShortTest.DesktopLevels(800), v => Loss(v, best, .2, .2), 1, .001, .001), ShortTest.Ladder, count, 2400);
        var middle = next(800, 4); var outside = next(3200, 4); var again = next(800, 8); var strict = ShortTest.Next(Blocks(new Random(3), ShortTest.DesktopLevels(800), v => Loss(v, 6400, .2, .2), 1, .001, .001), ShortTest.Ladder, 4, 3200, 0);
        Check(middle.Contains(800) && middle.Contains(566) && middle.Contains(1131) && middle.Distinct().Count() == 4 && outside.Contains(3200) && outside.Contains(4525) && again.Length == 8 && again.Max() <= 2400 && again.GroupBy(v => v).All(g => g.Count() <= 2) && strict.Max() == 3200
            && ShortTest.Next(Blocks(new Random(3), Fps.Levels(null), v => Loss(v, 60, .2, .2), 1, .001, .001), Fps.Ladder, 8).All(v => Fps.Ladder.Contains(v)),
            $"后面的组集中到最有希望的几档：最佳 800 时测 {string.Join("、", middle.OrderBy(v => v))}，最佳在范围外（3200）时测 {string.Join("、", outside.OrderBy(v => v))}");
        // 旧版本每组 9 次点击的成绩能和现在的 6 次合并
        var mr = new Random(8); var mixed = new List<BlockRecord>();
        foreach (int clicks in new[] { 9, 6 })
            for (int k = 0; k < 3; k++)
                foreach (var v in ShortTest.DesktopLevels(800))
                {
                    var logs = Enumerable.Range(0, clicks).Select(c => 6.5 + (clicks == 9 ? .1 : 0) * c + Loss(v, 1131, .2, .2) + .02 * Stats.Gauss(mr)).ToArray();
                    mixed.Add(new BlockRecord { Round = clicks + "-" + k, Level = v, Logs = logs, LogTime = logs.Average() });
                }
        var mix = ShortTest.Analyse(mixed); Check(mix.Reliable && Near(mix.Best, 1131, 120), $"旧版本的成绩能和新的合并：建议 {mix.Best:0}");

        // 走神：一次点击多花 3 秒，不应改变这一组的成绩
        double raw = 0, left = 0;
        for (int k = 0; k < 40; k++)
        {
            var calm = Session(new Random(k), new List<BlockRecord>(), 800, false, v => 0, .05, .3, 0); double before = ShortTest.Times(calm)[k % 10]; var hit = calm[k % 10].Logs;
            double was = hit[k % 6]; hit[k % 6] = Math.Log(Math.Exp(was) + 3000); raw += (hit[k % 6] - was) / 6 / 40; left += (ShortTest.Times(calm)[k % 10] - before) / 40;
        }
        Check(raw > .1 && left < raw / 2, string.Format("一次走神的影响减少一半以上：{0:0.000} 降到 {1:0.000}", raw, left));

        Check(Fps.Levels(null).Select(l => Math.Round(360 / l)).SequenceEqual(new double[] { 80, 57, 40, 28, 20, 14 }), "FPS 首次档位");
        Check(Fps.Levels(new Decision { Best = 360 / 14.0 }).Select(l => Math.Round(360 / l)).SequenceEqual(new double[] { 40, 28, 20, 14, 10, 7 })
            && Fps.Levels(new Decision { Best = 360 / 80.0 }).Select(l => Math.Round(360 / l)).First() == 160, "FPS 范围随上次结果移动");
        var slowest = Fps.Levels(new Decision { Best = 360 / 113.0 }); var fastest = Fps.Levels(new Decision { Best = 360 / 7.0 });
        Check(Fps.AtLimit(new Decision { Levels = slowest, Best = 360 / 113.0 }) && Fps.AtLimit(new Decision { Levels = fastest, Best = 360 / 7.0 })
            && !Fps.AtLimit(new Decision { Levels = Fps.Levels(null), Best = 360 / 14.0 }), "到了能测的极限就不再提示移动范围");

        Check(Near(Turns.Counts(new long[] { 40, -300, 12000, 12100 }, 945), 12050, 1) && Turns.Counts(new long[] { 12000, 9000 }, 945) == 0
            && Turns.Counts(new long[] { 12000, -12000 }, 945) == 0 && Turns.Counts(new long[] { 200, 201 }, 945) == 0, "转一圈：两圈一致才采用");
        Check(Game.Find("其他（填写 cm/360）").Custom && Game.Find("其他游戏").Custom && !Game.Find("").Plays, "旧数据里的“其他”游戏仍能识别");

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
        File.WriteAllText(file, "{坏"); Check(Store.Load(file).Game == "Valorant" && File.Exists(file + ".broken"), "数据损坏时改用上一份备份，坏文件也留着");
        File.WriteAllText(file + ".bak", ""); Check(Store.Load(file).Dpi == 800, "备份也损坏时从头开始，不崩溃");
        st = Store.Load(file); st.Sens = 2;
        using (File.Open(file + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None)) Check(!st.Save() && st.Error != null, "文件被占用时保存失败但不崩溃");
        Check(st.Save() && st.Error == null && Store.Load(file).Sens == 2, "占用解除后能重新保存");
        File.WriteAllText(file, "{\"Dpi\":1600}"); var part = Store.Load(file);
        Check(part.Dpi == 1600 && part.Days != null && part.Monitor.Arms != null, "数据缺少字段时补默认值");
        File.WriteAllText(file, "{\"Fps\":[{\"Level\":6.315789473684211}]}");
        Check(Fps.Levels(null).Contains(Store.Load(file).Fps[0].Level), "旧数据的 FPS 档位能与新数据合并");
        Directory.Delete(dir, true);

        // 换 DPI 后 eDPI 不变
        var s2 = new Store { Dpi = 800, Game = "CS2 / CS:GO", Sens = 1 };
        var rnd = new Random(3);
        s2.Desktop = Blocks(rnd, ShortTest.DesktopLevels(800), v => Loss(v, 1600, .25, .25), 9, 0.01, 0.05);
        var rec = Recommendation.Build(s2, 800, 1920);
        Check(!rec.KeepDesktop && rec.Dpi == 1600 && Near(rec.Sens * rec.Dpi, 800, 1), "建议 " + rec.Dpi + " DPI 时游戏灵敏度为 " + rec.Sens.ToString("0.###"));

        // 现在的速度已经合适、但指针速度不是默认值时，不能让用户改 DPI
        var s4 = new Store { Dpi = 800, Game = "CS2 / CS:GO", Sens = 1, Desktop = Blocks(rnd, ShortTest.DesktopLevels(800), v => Loss(v, 1200, .25, .25), 9, 0.01, 0.05) };
        var keep = Recommendation.Build(s4, 1200, 1920);
        Check(keep.KeepDesktop && keep.Dpi == 800 && keep.Level == 1200 && Near(keep.Sens, 1, 1e-9) && keep.Others.Length == 0, "速度已合适时，DPI、指针速度和游戏灵敏度都不变");
        // 优先推荐常见档位，并给出鼠标没有这一档时的替代
        s4.Desktop = Blocks(rnd, ShortTest.DesktopLevels(800), v => Loss(v, 1230, .1, .1), 9, 0.01, 0.05);
        var swap = Recommendation.Build(s4, 400, 1920);
        Check(!swap.KeepDesktop && swap.Dpi == 1200 && swap.Others.SequenceEqual(new double[] { 800, 1600 }), $"最佳约 1230 时推荐 {swap.Dpi}，没有这一档时可用 {string.Join("、", swap.Others)}");

        // 之前把 DPI 填错了：成绩重新换算后，要和一开始就填对时完全一样，档位也要对得上
        Store Filled(double dpi, double scale) { var r = new Random(9); var s = new Store { Dpi = dpi }; s.Desktop = Blocks(r, new double[] { 400, 566, 800, 1131, 1600, 2263 }, v => Loss(v * scale, 1600, .12, .08), 6, .02, .05); s.Fps = Blocks(r, Fps.Levels(null), v => Loss(v * scale, 12, .12, .08), 6, .02, .05); return s; }
        var wrongDpi = Filled(1600, 2); double wasBest = ShortTest.Analyse(wrongDpi.Desktop).Best; wrongDpi.Rescale(2);
        double nowBest = ShortTest.Analyse(wrongDpi.Desktop).Best; var merged = ShortTest.DesktopLevels(800).Concat(ShortTest.DesktopLevels(1600)).ToList();
        Check(wasBest < 1000 && Near(nowBest, 1600, 200) && wrongDpi.Desktop.All(b => merged.Contains(b.Level)) && wrongDpi.Fps.All(b => Fps.Levels(new Decision { Best = 20 }).Concat(Fps.Levels(null)).Contains(b.Level)),
            $"DPI 填错后重新换算：建议从 {wasBest:0} 改为 {nowBest:0}，档位与新成绩对得上");

        // 鼠标 DPI 很高（36000）：第一次测试仍在常见范围，灵敏度不能被四舍五入，监测前要先调低
        var high = Filled(36000, 1); high.Desktop.Clear(); high.Game = "CS2 / CS:GO"; high.Sens = 0.025;
        var fpsOnly = Recommendation.Build(high, 36000, 1920); high.Desktop = Filled(36000, 1).Desktop; var full = Recommendation.Build(high, 36000, 1920);
        var first = ShortTest.FirstLevels(36000);
        Check(first[0] >= 400 && first.Last() <= 3300 && fpsOnly.Lowered && fpsOnly.Dpi == 1600 && Near(fpsOnly.Sens * fpsOnly.Dpi, fpsOnly.Edpi, .01) && Near(fpsOnly.PlainSens * 36000, fpsOnly.Edpi, fpsOnly.Edpi * .01)
            && Units.SensText(280 / 36000.0) == "0.00778" && Units.SensText(1.2222) == "1.222" && full.Dpi <= 2400 && Near(full.Sens * full.Dpi, full.Edpi, .01)
            && DailyPlan.BetterDpi(36000, 1200, 2) == 2400 && DailyPlan.BetterDpi(1600, 1200, 3) == 0,
            $"鼠标 36000 DPI：第一次测 {first[0]} 到 {first.Last()}，只测 FPS 时建议 {fpsOnly.Dpi} DPI × {Units.SensText(fpsOnly.Sens)}（不降 DPI 就要设成 {Units.SensText(fpsOnly.PlainSens)}），测完桌面建议 {full.Dpi} DPI × {Units.SensText(full.Sens)}");

        // 在游戏里实测的系数：DPI 填错时也对；改 DPI 或灵敏度后，转一圈的距离跟着变，建议的手感不变
        var df = Filled(1600, 1); df.Game = "三角洲行动"; df.Sens = 3; df.Dpi = 36000; df.TurnMeasured(12000 / 36000.0 * 2.54);
        double yaw = df.CustomYaw, cm0 = df.CustomCm; Func<double> ratio = () => { var x = Recommendation.Build(df, 1600, 1920); return x.Edpi * x.Cm360 * yaw; }; double r0 = ratio(); df.Dpi = 1600; df.TurnFollows(); double cm1 = df.CustomCm; df.Sens = 1.5; df.TurnFollows();
        Check(Near(yaw, .01, 1e-6) && Near(cm1, 19.05, .01) && Near(df.CustomCm, 38.1, .01) && Near(r0, Units.Turn, .1) && Near(ratio(), Units.Turn, .1)
            && Turns.Counts(new long[] { 12000, 12050 }, Turns.LeastCounts(36000)) > 0 && Game.Find("三角洲行动").Custom,
            $"三角洲这类要实测的游戏：36000 DPI 时转一圈 {cm0:0.00} cm，改为 1600 后 {cm1:0.0} cm，灵敏度减半后 {df.CustomCm:0.0} cm，换算关系不变");

        // 还没有系数时：DPI 差几倍就要求先在游戏里测，只差一点就按比例换算；测过后给出灵敏度。现在快得没法瞄准时，不去保持这种手感
        Recommendation Walk(double dpi, double cm, bool desktop, bool fps) { var s = Filled(1600, 1); s.Dpi = dpi; s.Game = "三角洲行动"; s.Sens = 3; if (cm > 0) s.TurnMeasured(cm); if (!desktop) s.Desktop.Clear(); if (!fps) s.Fps.Clear(); return Recommendation.Build(s, dpi, 1920); }
        var w1 = Walk(36000, 0, true, false); var w2 = Walk(800, 0, true, false); var w3 = Walk(36000, 0, false, true); var w4 = Walk(36000, .8467, true, false); var w5 = Walk(36000, .8467, false, true); var w6 = Walk(36000, .8467, true, true);
        Check(w1.NeedTurn && w1.Edpi == 0 && !w2.NeedTurn && Near(w2.Sens * w2.Dpi, 2400, .01) && w3.NeedTurn && w4.TurnTooFast && Near(w4.Sens, 3, 1e-6) && w4.Cm360 > 10
            && w5.Lowered && w5.PointerSlower && Near(w5.Sens * w5.Dpi, w5.Edpi, .01) && !w6.NeedTurn && !w6.Lowered && Near(w6.Sens * w6.Dpi * .01 * w6.Cm360, Units.Turn, .1),
            $"没测过转一圈就不乱给灵敏度；测过后：{w6.Dpi} DPI × {Units.SensText(w6.Sens)}，转一圈 {w6.Cm360:0.0} cm");
        // 随机造各种用户（DPI、指针速度、灵敏度、测过哪些项目都不同），采用方案后重新计算：不能再要求改；换 DPI 时瞄准和桌面的速度都要保持
        var pr = new Random(77); int plans = 0, movedPlans = 0; string bad = "";
        var deskSets = new[] { 500.0, 900, 1500, 2600 }.Select(b => Blocks(pr, ShortTest.DesktopLevels(b), v => Loss(v, b, .12, .1), 6, .02, .05)).ToArray();
        var fpsSets = new[] { 60.0, 35, 20, 11 }.Select(cm => Blocks(pr, Fps.Levels(new Decision { Best = 360 / cm }), v => Loss(v, 360 / cm, .12, .1), 6, .02, .05)).ToArray();
        for (int k = 0; k < 400; k++)
        {
            var s = new Store { Dpi = new double[] { 200, 400, 800, 1000, 1600, 3200, 5000, 12000, 26000, 36000 }[pr.Next(10)], Game = new[] { "CS2 / CS:GO", "Valorant", "守望先锋 2", "三角洲行动" }[pr.Next(4)] };
            int speed = pr.Next(4) == 0 ? pr.Next(1, 21) : 10, wide = new[] { 1920, 2560, 3840 }[pr.Next(3)], what = pr.Next(3);
            double y = Game.Find(s.Game).Yaw; if (y == 0) y = s.CustomYaw = .01;
            s.Sens = Units.Edpi(Math.Exp(Math.Log(5) + Math.Log(20) * pr.NextDouble()), y) / s.Dpi; s.TurnFollows();
            if (what != 1) s.Desktop = deskSets[pr.Next(4)]; if (what != 0) s.Fps = fpsSets[pr.Next(4)];
            var one = Recommendation.Build(s, s.Dpi * Units.Multiplier(speed), wide);
            if (one.DesktopAtEdge || one.FpsAtEdge && !one.FpsAtLimit || one.NeedTurn) continue;
            plans++; string who = $"{s.Game} {s.Dpi} DPI × {s.Sens:0.####}，指针 {speed}，屏宽 {wide}，测了 {what}";
            double level = one.HasDesktop ? one.Level : s.Dpi * Units.Multiplier(speed), wasSens = s.Sens;
            if (one.Dpi > 0) s.Dpi = one.Dpi; if (one.Speed > 0) speed = one.Speed; s.Sens = one.Sens; s.TurnFollows();
            if (one.Raised || one.Lowered) { movedPlans++; if (Math.Abs(Math.Log(s.Dpi * Units.Multiplier(speed) / level)) > Math.Log(1.23) && !one.PointerSlower || speed > 10 || one.Raised && s.Dpi < one.MinDpi && s.Dpi < 6400) bad += "\n  速度没保持：" + who + $" → {s.Dpi} × {speed}"; }
            int digits = Game.Find(s.Game).MaxDigits; if (!Units.SameSens(s.Sens, wasSens) && Math.Abs(Math.Round(s.Sens, digits) - s.Sens) > 1e-9) bad += "\n  游戏里填不进去：" + who + " → " + s.Sens;
            var two = Recommendation.Build(s, s.Dpi * Units.Multiplier(speed), wide);
            if (two.Dpi > 0 && Math.Abs(two.Dpi - s.Dpi) >= 1 || two.Speed > 0 && two.Speed != speed || !Units.SameSens(two.Sens, s.Sens) || !Near(one.Sens * s.Dpi, one.Edpi, one.Edpi * .001))
                bad += "\n  采用后又要改：" + who + $" → {s.Dpi} × {Units.SensText(s.Sens)}，指针 {speed} → {two.Dpi} × {Units.SensText(two.Sens)}，指针 {two.Speed}";
        }
        Check(bad == "" && plans > 200 && movedPlans > 20, $"随机 {plans} 种用户采用方案后都不用再改，其中 {movedPlans} 种为瞄准换了 DPI{string.Concat(bad.Take(1500))}");
        // 灵敏度要能填进游戏：三角洲和守望先锋最多两位小数，Apex 尽量一位；够准时不多给位数
        Func<string, double, double, double> fill = (n, v, now) => Game.Find(n).Settable(v, now);
        Check(fill("三角洲行动", 2.0169, 3) == 2.02 && fill("三角洲行动", .0896, 3) == .09 && fill("守望先锋 2", 4.0748, 0) == 4.07 && fill("Apex Legends", 1.222, 0) == 1.2 && fill("Apex Legends", .347, 0) == .35
            && fill("Valorant", .3842, 0) == .384 && fill("CS2 / CS:GO", 1.2224, 0) == 1.22 && fill("CS2 / CS:GO", .02778, 0) == .028 && fill("CS2 / CS:GO", 1.2341, 1.234) == 1.234, "建议的灵敏度都能直接填进游戏，和现在几乎一样时不改");
        // 换游戏：各记各的，来回切换不丢；换 DPI 时别的游戏要一起换算；旧版本的数据能接着用
        var gs = Filled(800, 1); gs.Game = "三角洲行动"; gs.Sens = 3; gs.TurnMeasured(38.1); double gy = gs.CustomYaw;
        gs.SwitchGame("CS2 / CS:GO"); bool blank = gs.Sens == 0 && gs.CustomYaw == 0 && gs.CustomCm == 0; gs.Sens = 1.2;
        gs.SwitchGame("不玩 FPS 游戏"); gs.SwitchGame("Valorant"); gs.SwitchGame("三角洲行动"); bool back = gs.Sens == 3 && gs.CustomYaw == gy && Near(gs.CustomCm, 38.1, .01);
        var gr = Recommendation.Build(gs, gs.Dpi, 1920); var cs = gs.Games.Single(x => x.Name == "CS2 / CS:GO"); double gd = gr.Dpi > 0 ? gr.Dpi : 800, csNew = gr.SensFor(cs, 800);
        // 照着改完再切到 CS2，不能又要求改；两个游戏的手感也要一致
        var csStore = new Store { Dpi = gd, Game = cs.Name, Sens = csNew, Desktop = gs.Desktop, Fps = gs.Fps }; var csOwn = Recommendation.Build(csStore, gd, 1920);
        bool settled = Units.SameSens(csOwn.Sens, csNew) && csOwn.Dpi == gd && Near(csOwn.Cm360, gr.Cm360, gr.Cm360 * .01);
        gs.Sens = 0; var noSens = Recommendation.Build(gs, gs.Dpi, 1920);
        string oldFile = Path.GetTempFileName(); File.WriteAllText(oldFile, "{\"Dpi\":800,\"Game\":\"CS2 / CS:GO\",\"Sens\":1.2,\"CustomCm\":38.1,\"CustomYaw\":0.01,\"CustomGame\":\"三角洲行动\"}");
        var oldGames = Store.Load(oldFile); bool kept = oldGames.Sens == 1.2 && oldGames.CustomYaw == 0; oldGames.SwitchGame("三角洲行动"); kept &= oldGames.CustomYaw == .01 && oldGames.Sens == 0; File.Delete(oldFile);
        Check(blank && back && settled && !noSens.NeedTurn && noSens.Sens > 0 && kept, $"换游戏：灵敏度各记各的；CS2 的 1.2 换到 {gd} DPI 后是 {csNew:0.###}，切过去不用再改；测过的游戏没填灵敏度也能给出 {noSens.Sens:0.###}；旧数据里的系数还在");
        // 监测前要求调到的 DPI：调好后一定分得出两档以上，而且不会让指针跳像素
        bool armsFit = true;
        foreach (double wide in new[] { 1.2, 1.5, 2.5 }) for (double b = 250; b <= 4500; b *= 1.03)
        { double q = DailyPlan.BetterDpi(36000, b, 1); var set = DailyPlan.Arms(q, b, b / Math.Sqrt(wide), b * Math.Sqrt(wide)); armsFit &= set.Count >= 2 && set.Max() <= 11 && DailyPlan.BetterDpi(q, b, set.Count) == 0; }
        Check(armsFit, "日常监测前建议的 DPI，调好后都能直接开始");
        Check(DailyPlan.SmoothDpi(800, new[] { 8, 12, 14 }) == 1600 && DailyPlan.SmoothDpi(1600, new[] { 6, 8, 10 }) == 0 && DailyPlan.SmoothDpi(5000, new[] { 14 }) == 10000, "监测会让指针跳像素时，建议调到常见的 DPI");

        // 日常监测：同一天的两段必须是不同的档，各档出现次数接近
        var s3 = new Store { Dpi = 1600 }; s3.Monitor.Arms = new List<int> { 4, 6, 8 }; bool differ = true; var used = new List<int>();
        for (int k = 0; k < 60; k++) { int x = DailyPlan.Next(s3, rnd), y = DailyPlan.Next(s3, rnd, x); differ &= x != y; used.Add(x); used.Add(y); if (k % 2 == 0) { int z = DailyPlan.Next(s3, rnd, x, y); differ &= z != x && z != y; used.Add(z); } }
        s3.Monitor.Arms.Remove(8); s3.Monitor.Queue.Clear(); differ &= DailyPlan.Next(s3, rnd, 6, 4) == 6; s3.Monitor.Arms.Add(8);
        var counts = s3.Monitor.Arms.Select(z => used.Count(u => u == z)).ToArray();
        Check(differ && counts.Max() - counts.Min() <= 2, "同一天的各段不重复，各档次数均衡：" + string.Join("、", counts));

        // 每天状态差别很大（30%），但同一天内比较时会抵消
        var paired = new List<Unit>(); var arms = new[] { 600.0, 800, 1200 };
        for (int k = 0; k < 9; k++)
        {
            double state = .3 * Stats.Gauss(rnd);
            foreach (int q in new[] { k % 3, (k + 1) % 3 }) paired.Add(new Unit { Level = arms[q], Y = 7 + Loss(arms[q], 800, .5, .3) + state + .015 * Stats.Gauss(rnd), Nuisance = new double[0], Preference = 1, Group = "" + k });
        }
        var with = Stats.Decide(paired); foreach (var u in paired) u.Group = null; var without = Stats.Decide(paired);
        Check(with.Reliable && Near(with.Best, 800, 100) && !without.Reliable, $"当天状态的影响被抵消：把握 {with.Confidence:P0}，不处理时 {without.Confidence:P0}");
    }

    // 真实规律：最佳点两侧各有平台，超出后按 L 形上升（ln 用时）
    static double Loss(double v, double best, double slowCost, double fastCost)
    {
        double x = Math.Log(v / best, 2);
        return x < 0 ? slowCost * x * x : fastCost * x * x;
    }

    /// <summary>更刁钻的曲线：平台宽度以外按直线上升（宽度为 0 就是尖峰）。</summary>
    static double Cliff(double v, double best, double flat, double slowCost, double fastCost)
    {
        double x = Math.Log(v / best, 2);
        return x < -flat ? slowCost * (-x - flat) : x > flat ? fastCost * (x - flat) : 0;
    }

    static List<BlockRecord> Blocks(Random r, double[] levels, Func<double, double> loss, int rounds, double blockSd, double trialSd)
    {
        var o = new List<BlockRecord>();
        for (int k = 0; k < rounds; k++)
            foreach (var v in levels)
                o.Add(new BlockRecord { Round = "" + k, Level = v, LogTime = loss(v) - .04 * Math.Log(1 + k) + blockSd * Stats.Gauss(r) + trialSd / 3 * Stats.Gauss(r) });
        return o;
    }

    /// <summary>随机生成一条规律：最佳速度 300 到 3000，两侧陡缓、平台宽窄都不同。</summary>
    static Func<double, double> Anyone(Random r)
    {
        double best = 300 * Math.Pow(10, r.NextDouble()), slow = .02 + .15 * r.NextDouble(), fast = .02 + .12 * r.NextDouble(), flat = .6 * r.NextDouble();
        return r.Next(2) == 0 ? (v => Loss(v, best, slow, fast)) : (v => Cliff(v, best, flat, slow, fast));
    }

    /// <summary>现在用的速度。</summary>
    static double Home(Random r) { return new double[] { 400, 600, 800, 1000, 1200, 1600 }[r.Next(6)]; }

    /// <summary>一次测试，流程与程序相同：第一次先测 6 档，再把最有希望的 4 档各测一组；以后每次 8 组。每组 6 次点击。</summary>
    /// <param name="lapse">每次点击走神的概率，走神多花 0.5 到 4 秒。</param><param name="odd">与分析模型的假设不符的真人情况。</param>
    static List<BlockRecord> Session(Random r, List<BlockRecord> before, double home, bool fps, Func<double, double> loss, double blockSd, double trialSd, double lapse, string odd = "")
    {
        var o = new List<BlockRecord>(); double day = .05 * Stats.Gauss(r), last = home; int nth = 0, number = before.Select(b => b.Round.TrimEnd('+')).Distinct().Count();
        void Round(double[] levels, string id)
        {
            foreach (var v in levels.OrderBy(_ => r.Next()))
            {
                double block = 6.2 + loss(v) + day - (odd == "进步很快" ? .11 : .04) * Math.Log(1 + number * 1.5 + nth / 6.0) + blockSd * (odd == "偶尔整组失常" ? Heavy(r) : Stats.Gauss(r)), spread = trialSd;
                if (odd == "越测越累") block += .012 * nth;
                if (odd == "换档不适应") block += .06 * Math.Abs(Math.Log(v / last, 2));
                if (odd == "快档更不稳") spread *= 1 + .35 * Math.Max(0, Math.Log(v / 800, 2));
                nth++; last = v;
                var logs = Enumerable.Range(0, 6).Select(c =>
                {
                    double t = Math.Exp(block + .25 * (c / 2) + .4 * (1 - c % 2) + spread * Stats.Gauss(r));
                    return Math.Log(r.NextDouble() < lapse ? t + 500 + 3500 * r.NextDouble() : t);
                }).ToArray();
                o.Add(new BlockRecord { Round = id, Level = v, LogTime = logs.Average(), Logs = logs });
            }
        }
        var ladder = fps ? Fps.Ladder : ShortTest.Ladder; const double dpi = 800; double none = double.MaxValue;
        if (ShortTest.Analyse(before) != null) Round(ShortTest.Next(before, ladder, ShortTest.Again, fps ? none : 3 * dpi), "" + number);
        else
        {
            Round(fps ? Fps.Levels(null) : ShortTest.FirstLevels(home), "" + number);
            Round(ShortTest.Next(o, ladder, ShortTest.Focus, fps ? none : Math.Max(4 * dpi, o.Max(b => b.Level)), fps ? 2 : 0), number + "+");
        }
        return o;
    }

    /// <summary>厚尾分布（自由度 3 的 t 分布，标准差为 1）：平时正常，偶尔差很多。</summary>
    static double Heavy(Random r) { double c = 0; for (int i = 0; i < 3; i++) { double g = Stats.Gauss(r); c += g * g; } return Stats.Gauss(r) / Math.Sqrt(c); }

    /// <summary>同一批手部动作按不同粗细取整后，检出的平均修正次数和停顿比例。</summary>
    static (double corrections, double stalls) Coarse(double grain)
    {
        double corrections = 0, stalls = 0; const int N = 600;
        for (int i = 0; i < N; i++)
        {
            var r = new Random(i); double D = 672 * (1 + i % 2), t = 60, pos = 0; bool lift = i % 4 == 0;
            var parts = new List<(double t, double d, double dx)>();
            void Go(double to, double ms, double rest) { parts.Add((t, ms, to - pos)); pos = to; t += ms + rest; }
            if (lift) Go(.45 * D, 350, 170);
            Go((.88 + .2 * r.NextDouble()) * D, 420, 40);
            if (r.Next(2) == 0) Go(D + (D - pos) * -.35, 170, 40);
            Go(D, 170, 80);
            double phase = 6 * r.NextDouble(), hz = 8 + 3 * r.NextDouble(); long last = 0; var s = new List<Sample> { new Sample(0, 0, 0) };
            for (double q = 0; q < t; q++)
            {
                double x = .35 * grain * Math.Sin(2 * Math.PI * hz * q / 1000 + phase);   // 手抖
                foreach (var p in parts) { double u = Math.Clamp((q - p.t) / p.d, 0, 1); x += p.dx * u * u * u * (10 - 15 * u + 6 * u * u); }
                long c = (long)Math.Round(x / grain); if (c != last) { last = c; s.Add(new Sample(q, c * grain, 0)); }
            }
            var m = Trajectory.Analyse(s, t, D, 0, 16, grain);
            corrections += m.Corrections; if (lift && m.Stall) stalls++;
        }
        return (corrections / N, stalls / (N / 4));
    }

    static int People = 300, Watched = 200;      // 每类模拟用户的人数。README 里的数字用 dotnet run -c Release --project tests -- 1500 算出
    static void Simulate()
    {
        double worst = 0, good = 1;
        foreach (var (noise, lapse, title) in new[] { (.05, .02, "发挥稳定（组间波动 5%）"), (.10, .02, "发挥不稳（组间波动 10%）") })
        {
            Console.WriteLine("\n短测试模拟：" + title + "，单次点击波动 30%，2% 的点击走神，每类 " + People + " 个模拟用户");
            Console.WriteLine("用户类型\t组数\t建议真的够好\t程序自称的把握\t判为可靠\t误判为可靠");
            foreach (var (name, fps, f) in new (string, bool, Func<double, double>)[] { ("L形,偏800", false, v => Loss(v, 800, .12, .03)), ("山峰,800", false, v => Loss(v, 800, .08, .08)),
                ("山峰,1300", false, v => Loss(v, 1300, .12, .08)), ("尖峰,1000", false, v => Cliff(v, 1000, 0, .12, .12)), ("平台加陡坡", false, v => Cliff(v, 700, .5, .3, .04)),
                ("范围外偏快", false, v => Loss(v, 3200, .08, .08)), ("范围外偏慢", false, v => Loss(v, 283, .12, .08)), ("几乎没差别", false, v => Loss(v, 900, .01, .01)),
                ("FPS,35cm", true, v => Loss(v, 360 / 35.0, .12, .08)), ("FPS,10cm", true, v => Loss(v, 36, .12, .08)), ("随机用户", false, null) })
            {
                var res = new (bool ok, double conf, bool rel)[4, People];
                Parallel.For(0, People, i =>
                {
                    var r = new Random(i * 7919 + 3); var g = f ?? Anyone(r); double home = fps ? 360 / new double[] { 25, 35, 45, 60 }[r.Next(4)] : Home(r);
                    var data = new List<BlockRecord>(); Decision d = null;
                    for (int n = 0; n < 4; n++)
                    {
                        data.AddRange(Session(r, data, home, fps, g, noise, .3, lapse));
                        d = ShortTest.Analyse(data); double pick = Recommendation.Advice(d, home, !fps);
                        res[n, i] = (g(pick) <= Math.Log(1.05), d.ProbAt(pick), d.Reliable);   // 用户最终看到的建议，与真正的最佳速度比，不是与测过的最好一档比
                    }
                });
                for (int n = 0; n < 4; n++)
                {
                    var q = Enumerable.Range(0, People).Select(i => res[n, i]).ToArray();
                    Report(name, 10 + 8 * n, q, ref worst);
                    if (n == 3) good = Math.Min(good, q.Average(z => z.ok ? 1.0 : 0));
                }
            }
            if (noise < .06) Check(good >= .9, "发挥稳定时，测四次后（34 组）每类用户都有 90% 以上得到够好的建议：最低 " + good.ToString("P1"));
        }
        // 真人会一直测到程序说不用再测。每多测一次就多一次碰巧过线的机会，所以要按整个过程检验
        Console.WriteLine("\n测到程序说不用再测为止：随机用户，每种 " + People * 2 + " 个\n情况\t平均次数\t停下时建议真的够好\t判为可靠\t误判为可靠");
        double end = 1, wrong = 0;
        foreach (double noise in new[] { .05, .10 })
        {
            var res = new (bool ok, double conf, bool rel)[People * 2]; var times = new int[res.Length];
            Parallel.For(0, res.Length, i =>
            {
                var r = new Random(i * 4513 + 17); var g = Anyone(r); double home = Home(r); var data = new List<BlockRecord>(); Decision d = null;
                do { data.AddRange(Session(r, data, home, false, g, noise, .3, .02)); d = ShortTest.Analyse(data); times[i]++; } while (!d.Settled);
                double pick = Recommendation.Advice(d, home, true); res[i] = (g(pick) <= Math.Log(1.05), d.ProbAt(pick), d.Reliable);
            });
            double ok = res.Average(z => z.ok ? 1.0 : 0), bad = res.Average(z => z.rel && !z.ok ? 1.0 : 0); end = Math.Min(end, ok); wrong = Math.Max(wrong, bad);
            Console.WriteLine($"波动 {noise:P0}\t{times.Average():0.0}\t{ok:P1}\t{res.Average(z => z.rel ? 1.0 : 0):P0}\t{bad:P1}");
        }
        // 最佳速度在开头 6 档之外时，第一次测试的后 4 组就要移过去；不在时不能乱移，也不能乱说“你可能适合更快或更慢的速度”
        (double moved, double told) First(Func<double, double> f)
        {
            var res = new (bool moved, bool told)[People * 2]; double max = ShortTest.FirstLevels(800).Max();
            Parallel.For(0, res.Length, i => { var data = Session(new Random(i * 3571 + 29), new List<BlockRecord>(), 800, false, f, .05, .3, .02); res[i] = (data.Any(b => b.Level > max * 1.01), ShortTest.Analyse(data).Beyond); });
            return (res.Average(z => z.moved ? 1.0 : 0), res.Average(z => z.told ? 1.0 : 0));
        }
        var inside = First(v => Loss(v, 800, .12, .08)); var outside = First(v => Loss(v, 3200, .08, .08));
        Check(outside.moved >= .9 && inside.moved <= .25 && inside.told <= .05, $"最佳速度在开头 6 档之外时，第一次测试就会移过去测：{outside.moved:P0}；不在时移动的 {inside.moved:P0}，误提示的 {inside.told:P0}");
        Check(end >= .95 && wrong <= .04, $"跟着程序测到不用再测为止，建议够好的比例最低 {end:P1}，误判最高 {wrong:P1}");
        // 真人未必符合模型的假设。这些情况下建议的质量不能明显变差，更不能误判
        Console.WriteLine("\n短测试压力检查：随机用户，发挥不稳（10%），测到程序说不用再测，每种 600 个\n情况\t平均组数\t建议真的够好\t程序自称的把握\t判为可靠\t误判为可靠");
        double odds = 0, usual = 1;
        foreach (string odd in new[] { "符合假设", "越测越累", "进步很快", "偶尔整组失常", "换档不适应", "快档更不稳", "现用速度更熟练" })
        {
            var res = new (bool ok, double conf, bool rel)[600]; long blocks = 0;
            Parallel.For(0, res.Length, i =>
            {
                var r = new Random(i * 6151 + 11); var g = Anyone(r); double home = Home(r); var data = new List<BlockRecord>(); Decision d = null;
                // 现在用的速度因为熟练快 5%。换过去适应几天后，这个优势就没有了，所以仍按没有它时的表现评判
                Func<double, double> now = odd == "现用速度更熟练" ? v => g(v) - .05 * Math.Exp(-4 * Math.Pow(Math.Log(v / home, 2), 2)) : g;
                do { data.AddRange(Session(r, data, home, false, now, .10, .3, .02, odd)); d = ShortTest.Analyse(data); } while (!d.Settled); Interlocked.Add(ref blocks, data.Count);
                double pick = Recommendation.Advice(d, home, true); res[i] = (g(pick) <= Math.Log(1.05), d.ProbAt(pick), d.Reliable);
            });
            Report(odd, (int)(blocks / res.Length), res, ref odds); usual = Math.Min(usual, res.Average(z => z.ok ? 1.0 : 0));
        }
        Check(usual >= .9 && odds <= .03, $"疲劳、进步快、失常等情况下，跟着程序测完后建议够好的比例最低 {usual:P0}，误判最高 {odds:P1}");
        // 日间波动里有一部分是当天共有的状态，其余每段各不相同。真实比例未知，所以最后加一个最不利的假设：毫无共享，也常常没机会换档
        double severe = 0, hard = 0;
        foreach (var (noise, shared, chance, moves) in new[] { (.05, .5, .8, 360), (.10, .5, .8, 360), (.10, .5, .8, 1000), (.10, 0, .6, 360) })
        {
            bool worstCase = shared == 0; double top = 0;
            Console.WriteLine($"\n日常监测模拟：3 档，每天 {moves} 次移动，波动 {noise:P0}，其中当天共有 {shared:P0}，每段之后有 {chance:P0} 的机会换档，按程序的停止规则");
            Console.WriteLine("用户类型\t平均天数\t建议真的够好\t程序自称的把握\t判为可靠\t误判为可靠");
            foreach (var (name, f) in new (string, Func<double, double>)[] { ("山峰,800", v => Loss(v, 800, .12, .08)), ("偏快半档", v => Loss(v, 1000, .12, .08)), ("偏慢半档", v => Loss(v, 640, .12, .08)),
                ("尖峰,1000", v => Cliff(v, 1000, 0, .12, .12)), ("最佳在档外", v => Loss(v, 1600, .12, .08)), ("几乎没差别", v => Loss(v, 800, .02, .02)) })
            {
                var res = new (bool ok, double conf, bool rel)[Watched]; long days = 0; int bad = 0;
                Parallel.For(0, res.Length, i =>
                {
                    var r = new Random(i * 104729 + 5); int day = 0;
                    var s = new Store { Dpi = 1600 }; s.Monitor.Arms = DailyPlan.Arms(1600, 800, 566, 1131);
                    Decision d = null;
                    for (; !DailyPlan.Finished(s.Days, d); d = DailyPlan.Analyse(s.Days), day++)
                    {
                        double state = noise * Math.Sqrt(shared) * Stats.Gauss(r);
                        var used = new List<int>();
                        for (int left = moves; left > 0;)
                        {
                            bool rest = used.Count < DailyPlan.Periods - 1 && r.NextDouble() < chance; int n = rest ? Math.Min(left, 160 + r.Next(60)) : left;
                            DaySegment(s, r, f, day, state + (used.Count > 0 ? .03 : 0), noise * Math.Sqrt(1 - shared), n, used);
                            left -= n;
                        }
                    }
                    System.Threading.Interlocked.Add(ref days, day);
                    double pick = Recommendation.Advice(d, new double[] { 600, 800, 1100 }[r.Next(3)], true);
                    res[i] = (f(pick) <= Math.Log(1.05), d.ProbAt(pick), d.Reliable);
                    if (d.Reliable && f(pick) > .08) System.Threading.Interlocked.Increment(ref bad);
                });
                Report(name, days / (double)res.Length, res, ref top); severe = Math.Max(severe, bad / (double)res.Length);
            }
            if (worstCase) hard = top; else worst = Math.Max(worst, top);
        }
        Check(severe <= .02 && hard <= .1, $"日常监测里，把明显不好（损失超过 8%）的建议误判为可靠的不超过 2%：最高 {severe:P1}；最不利条件下误判最高 {hard:P1}");
        Check(worst <= .05, "每类用户中，把不够好的建议误判为可靠的都不超过 5%：最高 " + worst.ToString("P1"));
    }

    /// <summary>一天里的一段：按程序的规则取档，记下用过的档。</summary>
    static void DaySegment(Store s, Random r, Func<double, double> f, int day, double state, double own, int moves, List<int> used)
    {
        var last = s.Days.LastOrDefault(); int arm;
        if (last != null && !last.Valid && used.Count == 0) { arm = last.Speed; s.Days.Remove(last); }      // 前一天最后一段数据太少，同一档重来
        else arm = DailyPlan.Next(s, r, used.ToArray());
        used.Add(arm);
        double lv = 1600 * Units.Multiplier(arm), shift = own * Stats.Gauss(r), farther = .3 * Stats.Gauss(r);
        var rec = new DayRecord { Date = "" + day, Speed = arm, Level = lv };
        for (int k = 0; k < moves; k++)
        {
            double ld = Math.Log(300) + farther + .7 * Stats.Gauss(r);
            rec.Add(Math.Exp(ld), Math.Exp(5 + .25 * ld + f(lv) + state + shift - .003 * day + .35 * Stats.Gauss(r)), new MoveStats());
        }
        s.Days.Add(rec);
    }

    static void Report(string name, double n, (bool ok, double conf, bool rel)[] r, ref double worst)
    {
        double wrong = r.Average(x => x.rel && !x.ok ? 1.0 : 0);
        worst = Math.Max(worst, wrong);
        Console.WriteLine($"{name}\t{n:0.#}\t{r.Average(x => x.ok ? 1.0 : 0):P0}\t{r.Average(x => x.conf):P0}\t{r.Average(x => x.rel ? 1.0 : 0):P0}\t{wrong:P1}");
    }

    static int Main(string[] a) { if (a.Length > 0) { People = int.Parse(a[0]); Watched = Math.Max(200, People * 2 / 3); } Units_(); Simulate(); Console.WriteLine(failed == 0 ? "\n全部通过" : "\n失败 " + failed + " 项"); return failed; }
}
