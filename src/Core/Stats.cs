using System;
using System.Collections.Generic;
using System.Linq;

namespace DpiFinder
{
    /// <summary>一个实验单位：短测试里的一组，或日常监测里的一段。</summary>
    public sealed class Unit
    {
        public double Level;        // 速度，数值越大越快
        public double Y;            // 平均 ln(用时)
        public double[] Nuisance;   // 要排除的干扰（轮次、练习趋势）
        public double Preference;   // 用时打平时用来取舍，越大越好
        public string Group;        // 同一组（同一天）的单位共享当天的状态；null 表示互相独立
    }

    public sealed class Decision
    {
        public double[] Levels;
        public double[] Slower;           // 用时比最好的一档多多少（0.08 = 8%）
        public double[] SlowerLow, SlowerHigh; // 80% 区间
        public double[] Prob;             // 与最佳速度相差不到 5% 的概率
        public int Lo, Hi;                // 合适区间的首末档
        public double Best;               // 建议速度
        public double Need = Stats.Reliable;   // 达到多少把握才算可靠
        public double Confidence;         // 建议速度与最佳相差不到 5% 的概率
        public double EdgeRisk;           // 首档或末档明显优于中间各档的概率
        public bool Preliminary;          // 数据太少，只能算初步结果
        public int More;                  // 至少还要测几次，才不算初步结果
        public bool Enough;               // 还不够可靠，但再测多半也差不了多少
        /// <summary>不用再测：已经可靠，或再测也差不了多少。</summary>
        public bool Settled { get { return Reliable || Enough && !Preliminary; } }
        public double Worth = 0.05;       // 换过去至少要多出这么多把握，才值得重新适应
        public bool Outside;              // 最佳值有两成以上的可能在测试范围外：不能算可靠
        public bool AtEdge;               // 有六成以上的可能在范围外：才值得告诉用户。只测一次时，两成的门槛会让七成人白担心
        public bool Beyond { get { return AtEdge && !Settled; } }      // 提示用户再测一次，让范围移过去
        public bool Reliable { get { return Confidence >= Need && !Outside && !Preliminary; } }
        /// <summary>最佳值在范围外时，真正的最佳值在更快还是更慢的方向。</summary>
        public bool Faster { get { return Best > Math.Sqrt(Levels[0] * Levels[Levels.Length - 1]); } }
        public bool EdgeLow { get { return Lo == 0; } }
        public bool EdgeHigh { get { return Hi == Levels.Length - 1; } }
        /// <summary>合适区间的边界：概率降到 50% 的位置，在两档之间插值。</summary>
        public double RangeLow { get { return Lo == 0 ? Levels[0] : Cross(Lo, Lo - 1); } }
        public double RangeHigh { get { return Hi == Levels.Length - 1 ? Levels[Hi] : Cross(Hi, Hi + 1); } }
        double Cross(int inside, int outside)
        {
            double f = Prob[inside] <= 0.5 ? 0 : (Prob[inside] - 0.5) / (Prob[inside] - Prob[outside]);
            return Math.Exp(Math.Log(Levels[inside]) + f * Math.Log(Levels[outside] / Levels[inside]));
        }

        /// <summary>任意速度的概率，在相邻两档之间按对数插值；测试范围外返回 0。</summary>
        public double ProbAt(double level)
        {
            double x = Math.Log(level);
            if (x < Math.Log(Levels[0]) - 0.05 || x > Math.Log(Levels[Levels.Length - 1]) + 0.05) return 0;
            for (int i = 0; i + 1 < Levels.Length; i++)
            {
                double a = Math.Log(Levels[i]), b = Math.Log(Levels[i + 1]);
                if (x <= b) { double f = Math.Max(0, (x - a) / (b - a)); return Prob[i] + (Prob[i + 1] - Prob[i]) * f; }
            }
            return Prob[Levels.Length - 1];
        }
    }

    public static class Stats
    {
        public const double Tolerance = 0.05;   // 相差 5% 以内视为一样好
        public const double Reliable = 0.95;
        const int Draws = 2000;
        // 先验：曲线是平滑的，整体起伏约 15%（文献中慢速档约慢 10%-14%）。平滑范围与可靠门槛是一起选的：
        // 在各类模拟用户（包括尖峰、陡坡）误判都不超过 5% 的组合里，可靠率最高
        const double PriorSd = 0.15, PriorOctaves = 1.5;

        /// <summary>
        /// 贝叶斯线性模型 ln(用时) = 档位 + 干扰项 + 误差。从后验分布抽样，
        /// 计算每一档与最佳档相差不到 5% 的概率。数据不足时返回 null。
        /// </summary>
        /// <param name="soft">各干扰项的先验强度（误差方差 ÷ 干扰项方差）。0 或省略表示大小完全不知道；大于 0 表示知道它不会太大。</param>
        public static Decision Decide(IList<Unit> units, double[] soft = null)
        {
            if (units.Count == 0) return null;
            var levels = units.Select(u => u.Level).Distinct().OrderBy(v => v).ToArray();
            int L = levels.Length, K = units[0].Nuisance.Length, P = L + K, df = units.Count - P + (soft == null ? 0 : soft.Count(v => v > 0));
            if (L < 2 || df < 1) return null;

            var rows = units.Select(u =>
            {
                var r = new double[P];
                r[Array.IndexOf(levels, u.Level)] = 1;
                Array.Copy(u.Nuisance, 0, r, L, K);
                return r;
            }).ToArray();
            // 同一天内的几段共享当天的状态。这部分波动占多大比例并不知道，逐个尝试，按数据支持的程度加权
            // 只有一段的日子也带着当天的状态，波动比段内大，不能漏掉
            var groups = units.Select((u, n) => n).Where(n => units[n].Group != null).GroupBy(n => units[n].Group).Select(g => g.ToArray()).ToArray();
            var fits = (groups.All(g => g.Length < 2) ? new[] { 0.0 } : new[] { 0, .25, .5, 1, 2, 4, 8 }).Select(ratio => new Fit(rows, units, groups, ratio, soft, L, P, df)).ToArray();
            double bestLog = fits.Max(f => f.Log), total = fits.Sum(f => Math.Exp(f.Log - bestLog));
            var prior = new double[L, L];
            for (int i = 0; i < L; i++)
                for (int j = 0; j < L; j++)
                {
                    double o = Math.Log(levels[i] / levels[j], 2) / PriorOctaves;
                    prior[i, j] = PriorSd * PriorSd * Math.Exp(-o * o / 2) + 100 + (i == j ? 1e-5 : 0); // 100：总体快慢不设限
                }
            var priorInv = Invert(prior);
            var weight = Enumerable.Range(0, L).Select(i => (double)units.Count(u => u.Level == levels[i])).ToArray();
            var rnd = new Random(20240607);    // 固定种子，同样的数据总得到同样的结论
            var good = new int[L]; int edge = 0;
            var rel = new double[L][];
            for (int i = 0; i < L; i++) rel[i] = new double[Draws];
            var post = new double[L, L]; var chol = new double[L, L]; var draw = new double[L];
            for (int d = 0; d < Draws; d++)
            {
                var fit0 = fits[0];
                if (fits.Length > 1) { double u = rnd.NextDouble() * total; foreach (var f in fits) { fit0 = f; u -= Math.Exp(f.Log - bestLog); if (u <= 0) break; } }
                double chi = 0;
                for (int i = 0; i < df; i++) { double g = Gauss(rnd); chi += g * g; }
                double prec = chi / fit0.Rss;       // 误差方差也不确定，一并抽样
                for (int i = 0; i < L; i++)
                {
                    double q = 0;
                    for (int j = 0; j < L; j++) { post[i, j] = prec * fit0.Info[i, j] + priorInv[i, j]; q += prec * fit0.Info[i, j] * (fit0.Beta[j] - fit0.Mean); }
                    draw[i] = q;
                }
                // 后验精度矩阵 = C·Cᵀ。先解 C·u = 右端，再解 Cᵀ·x = u + 标准正态，x 就是一次后验抽样
                Cholesky(post, chol, L);
                for (int i = 0; i < L; i++) { for (int j = 0; j < i; j++) draw[i] -= chol[i, j] * draw[j]; draw[i] /= chol[i, i]; }
                for (int i = 0; i < L; i++) draw[i] += Gauss(rnd);
                for (int i = L - 1; i >= 0; i--) { for (int j = i + 1; j < L; j++) draw[i] -= chol[j, i] * draw[j]; draw[i] /= chol[i, i]; }
                double mean = draw.Average();
                for (int i = 0; i < L; i++) rel[i][d] = draw[i] - mean;
                var fit = Unimodal(draw, weight);
                double inner = double.MaxValue;
                for (int i = 1; i < L - 1; i++) inner = Math.Min(inner, fit[i]);
                double min = Math.Min(inner, Math.Min(fit[0], fit[L - 1]));
                if (L > 2 && min < inner - 0.01) edge++;
                for (int i = 0; i < L; i++) if (fit[i] - min <= Math.Log(1 + Tolerance)) good[i]++;
            }

            var r2 = new Decision { Levels = levels, EdgeRisk = edge / (double)Draws, Prob = good.Select(g => g / (double)Draws).ToArray() };
            var est = rel.Select(v => v.Average()).ToArray();
            double zero = Unimodal(est, weight).Min();
            r2.Slower = est.Select(e => Math.Exp(e - zero) - 1).ToArray();
            r2.SlowerLow = new double[L]; r2.SlowerHigh = new double[L];
            for (int i = 0; i < L; i++)
            {
                Array.Sort(rel[i]);
                r2.SlowerLow[i] = Math.Exp(rel[i][Draws / 10] - zero) - 1;
                r2.SlowerHigh[i] = Math.Exp(rel[i][Draws * 9 / 10] - zero) - 1;
            }

            int top = 0;
            for (int i = 1; i < L; i++) if (r2.Prob[i] > r2.Prob[top]) top = i;
            r2.Lo = r2.Hi = top;
            while (r2.Lo > 0 && r2.Prob[r2.Lo - 1] >= 0.5) r2.Lo--;
            while (r2.Hi < L - 1 && r2.Prob[r2.Hi + 1] >= 0.5) r2.Hi++;

            // 区间内用时基本打平：越有把握、修正越少、手感越好的档权重越大
            double sw = 0, sx = 0;
            for (int i = r2.Lo; i <= r2.Hi; i++)
            {
                double w = Math.Pow(r2.Prob[i], 4) * units.Where(u => u.Level == levels[i]).Average(u => u.Preference);
                sw += w; sx += w * Math.Log(levels[i]);
            }
            r2.Best = sw > 0 ? Math.Exp(sx / sw) : levels[top];
            r2.Confidence = r2.ProbAt(r2.Best);
            return r2;
        }

        /// <summary>
        /// 按现有成绩粗略估计各档的 ln(用时)（只差一个常数），用来决定接下来测哪几档。和 Decide 用同样的平滑先验，
        /// 但假定误差大小已知（每组约 12%），所以一轮的数据也能用。
        /// </summary>
        public static double[] Expect(double[] levels, double[] y, string[] rounds, double[] at)
        {
            int n = levels.Length; double mean = y.Average(); var v = new double[n, n];
            Func<double, double, double> near = (a, b) => { double o = Math.Log(a / b, 2) / PriorOctaves; return PriorSd * PriorSd * Math.Exp(-o * o / 2); };
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++) v[i, j] = near(levels[i], levels[j]) + 100 + (rounds[i] == rounds[j] ? 0.01 : 0) + (i == j ? 0.0144 : 0);      // 100：总体快慢不设限；0.01：各轮的状态不同
            var inv = Invert(v); var w = new double[n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) w[i] += inv[i, j] * (y[j] - mean);
            return at.Select(l => Enumerable.Range(0, n).Sum(i => near(l, levels[i]) * w[i])).ToArray();
        }

        /// <summary>给定“当天状态的方差 ÷ 段内方差”之后的广义最小二乘拟合。</summary>
        sealed class Fit
        {
            public readonly double[] Beta; public readonly double[,] Info; public readonly double Rss, Mean, Log;

            public Fit(double[][] rows, IList<Unit> units, int[][] groups, double ratio, double[] soft, int L, int P, int df)
            {
                var xtx = new double[P, P]; var xty = new double[P]; double logV = 0;
                for (int n = 0; n < rows.Length; n++)
                    for (int i = 0; i < P; i++)
                    {
                        xty[i] += rows[n][i] * units[n].Y;
                        for (int j = 0; j < P; j++) xtx[i, j] += rows[n][i] * rows[n][j];
                    }
                if (ratio > 0)
                    foreach (var g in groups)
                    {
                        double c = ratio / (1 + ratio * g.Length), y = g.Sum(n => units[n].Y); var x = new double[P];
                        foreach (int n in g) for (int i = 0; i < P; i++) x[i] += rows[n][i];
                        for (int i = 0; i < P; i++) { xty[i] -= c * x[i] * y; for (int j = 0; j < P; j++) xtx[i, j] -= c * x[i] * x[j]; }
                        logV += Math.Log(1 + ratio * g.Length);
                    }
                for (int i = 0; i < P; i++) xtx[i, i] += 1e-6 + (i >= L && soft != null ? soft[i - L] : 0);
                var inv = Invert(xtx);
                Beta = new double[P];
                for (int i = 0; i < P; i++) for (int j = 0; j < P; j++) Beta[i] += inv[i, j] * xty[j];
                var e = new double[rows.Length];
                for (int n = 0; n < rows.Length; n++)
                {
                    e[n] = units[n].Y;
                    for (int i = 0; i < P; i++) e[n] -= rows[n][i] * Beta[i];
                    Rss += e[n] * e[n];
                }
                if (ratio > 0) foreach (var g in groups) { double y = g.Sum(n => e[n]); Rss -= ratio / (1 + ratio * g.Length) * y * y; }
                if (soft != null) for (int i = L; i < P; i++) Rss += soft[i - L] * Beta[i] * Beta[i];
                Rss = Math.Max(Rss, df * 1e-4);
                Info = Invert(Sub(inv, L));            // 消去干扰项后，档位效应的信息矩阵
                Mean = Beta.Take(L).Average();
                var chol = new double[P, P]; Cholesky(xtx, chol, P);
                Log = -logV / 2 - Enumerable.Range(0, P).Sum(i => Math.Log(chol[i, i])) - df / 2.0 * Math.Log(Rss);
            }
        }

        /// <summary>先降后升的保序回归。只假设“太慢和太快都不会更好”，不假设曲线左右对称。</summary>
        public static double[] Unimodal(double[] y, double[] w)
        {
            int n = y.Length;
            var fit = new double[n]; var best = new double[n]; double bestSse = double.MaxValue;
            var val = new double[n]; var wt = new double[n]; var len = new int[n];
            for (int m = 0; m < n; m++)
            {
                Isotonic(y, w, 0, m + 1, -1, fit, val, wt, len);
                Isotonic(y, w, m + 1, n, 1, fit, val, wt, len);
                double sse = 0;
                for (int i = 0; i < n; i++) sse += w[i] * (fit[i] - y[i]) * (fit[i] - y[i]);
                if (sse < bestSse - 1e-12) { bestSse = sse; var t = best; best = fit; fit = t; }
            }
            return best;
        }

        // 对 y[from..to) 做保序回归（sign = 1 递增，-1 递减），写入 fit。val、wt、len 是反复使用的工作区
        static void Isotonic(double[] y, double[] w, int from, int to, int sign, double[] fit, double[] val, double[] wt, int[] len)
        {
            int k = 0;
            for (int i = from; i < to; i++)
            {
                val[k] = sign * y[i]; wt[k] = w[i]; len[k] = 1; k++;
                for (; k > 1 && val[k - 2] > val[k - 1]; k--)
                {
                    double s = wt[k - 2] + wt[k - 1];
                    val[k - 2] = (val[k - 2] * wt[k - 2] + val[k - 1] * wt[k - 1]) / s; wt[k - 2] = s; len[k - 2] += len[k - 1];
                }
            }
            for (int j = 0, i = from; j < k; j++) for (int c = 0; c < len[j]; c++) fit[i++] = sign * val[j];
        }

        static double[,] Sub(double[,] a, int n)
        {
            var o = new double[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) o[i, j] = a[i, j];
            return o;
        }

        static double[,] Invert(double[,] a)
        {
            int n = a.GetLength(0), w = 2 * n;
            var m = new double[n][];
            for (int i = 0; i < n; i++) { m[i] = new double[w]; for (int j = 0; j < n; j++) m[i][j] = a[i, j]; m[i][n + i] = 1; }
            for (int c = 0; c < n; c++)
            {
                int p = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(m[r][c]) > Math.Abs(m[p][c])) p = r;
                var pivot = m[p]; m[p] = m[c]; m[c] = pivot;
                double d = pivot[c];
                for (int j = c; j < w; j++) pivot[j] /= d;
                for (int r = 0; r < n; r++)
                {
                    var row = m[r]; double k = row[c];
                    if (r != c && k != 0) for (int j = c; j < w; j++) row[j] -= k * pivot[j];
                }
            }
            var o = new double[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) o[i, j] = m[i][n + j];
            return o;
        }

        static void Cholesky(double[,] a, double[,] l, int n)
        {
            for (int i = 0; i < n; i++)
                for (int j = 0; j <= i; j++)
                {
                    double s = a[i, j];
                    for (int k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                    l[i, j] = i == j ? Math.Sqrt(Math.Max(s, 1e-12)) : s / l[j, j];
                }
        }

        public static double Gauss(Random r)
        {
            return Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
        }
    }
}
