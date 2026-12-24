using System;
using System.Collections.Generic;
using System.Linq;

namespace DpiFinder
{
    /// <summary>一个实验单位：短测试里的一组，或日常监测里的一天。</summary>
    public sealed class Unit
    {
        public double Level;        // 速度，数值越大越快
        public double Y;            // 平均 ln(用时)
        public double[] Nuisance;   // 要排除的干扰（轮次、练习趋势）
        public double Preference;   // 用时打平时用来取舍，越大越好
    }

    public sealed class Decision
    {
        public double[] Levels;
        public double[] Slower;           // 比最快档慢多少（0.08 = 8%）
        public double[] SlowerLow, SlowerHigh; // 80% 区间
        public double[] Prob;             // 与最佳速度相差不到 5% 的概率
        public int Lo, Hi;                // 合适区间的首末档
        public double Best;               // 建议速度
        public double Confidence;         // 建议速度与最佳相差不到 5% 的概率
        public double EdgeRisk;           // 首档或末档明显优于中间各档的概率
        public bool Preliminary;          // 数据太少，只能算初步结果
        public bool Outside;              // 最好的一档就在测试范围边缘，真正的最佳值可能在范围外
        public bool Reliable { get { return Confidence >= Stats.Reliable && !Outside && !Preliminary; } }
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
        public const double Reliable = 0.9;
        const int Draws = 2000;
        // 先验：曲线是平滑的。速度差一倍以内表现相近，整体起伏约 15%（文献中慢速档约慢 10%-14%）
        const double PriorSd = 0.15, PriorOctaves = 1;

        /// <summary>
        /// 贝叶斯线性模型 ln(用时) = 档位 + 干扰项 + 误差。从后验分布抽样，
        /// 计算每一档与最佳档相差不到 5% 的概率。数据不足时返回 null。
        /// </summary>
        public static Decision Decide(IList<Unit> units)
        {
            if (units.Count == 0) return null;
            var levels = units.Select(u => u.Level).Distinct().OrderBy(v => v).ToArray();
            int L = levels.Length, K = units[0].Nuisance.Length, P = L + K, df = units.Count - P;
            if (L < 2 || df < 1) return null;

            var xtx = new double[P, P]; var xty = new double[P];
            var rows = units.Select(u =>
            {
                var r = new double[P];
                r[Array.IndexOf(levels, u.Level)] = 1;
                Array.Copy(u.Nuisance, 0, r, L, K);
                return r;
            }).ToArray();
            for (int n = 0; n < rows.Length; n++)
                for (int i = 0; i < P; i++)
                {
                    xty[i] += rows[n][i] * units[n].Y;
                    for (int j = 0; j < P; j++) xtx[i, j] += rows[n][i] * rows[n][j];
                }
            for (int i = 0; i < P; i++) xtx[i, i] += 1e-6;
            var inv = Invert(xtx);
            var beta = new double[P];
            for (int i = 0; i < P; i++) for (int j = 0; j < P; j++) beta[i] += inv[i, j] * xty[j];
            double rss = 0;
            for (int n = 0; n < rows.Length; n++)
            {
                double e = units[n].Y;
                for (int i = 0; i < P; i++) e -= rows[n][i] * beta[i];
                rss += e * e;
            }
            rss = Math.Max(rss, df * 1e-4);

            // 消去干扰项后，档位效应的信息矩阵
            var info = Invert(Sub(inv, L));
            var prior = new double[L, L];
            for (int i = 0; i < L; i++)
                for (int j = 0; j < L; j++)
                {
                    double o = Math.Log(levels[i] / levels[j], 2) / PriorOctaves;
                    prior[i, j] = PriorSd * PriorSd * Math.Exp(-o * o / 2) + 100 + (i == j ? 1e-5 : 0); // 100：总体快慢不设限
                }
            var priorInv = Invert(prior);
            double level0 = beta.Take(L).Average();
            var weight = Enumerable.Range(0, L).Select(i => (double)units.Count(u => u.Level == levels[i])).ToArray();
            var rnd = new Random(20240607);    // 固定种子，同样的数据总得到同样的结论
            var good = new int[L]; int edge = 0;
            var rel = new double[L][];
            for (int i = 0; i < L; i++) rel[i] = new double[Draws];
            for (int d = 0; d < Draws; d++)
            {
                double chi = 0;
                for (int i = 0; i < df; i++) { double g = Gauss(rnd); chi += g * g; }
                double prec = chi / rss;       // 误差方差也不确定，一并抽样
                var post = new double[L, L]; var rhs = new double[L];
                for (int i = 0; i < L; i++)
                    for (int j = 0; j < L; j++)
                    {
                        post[i, j] = prec * info[i, j] + priorInv[i, j];
                        rhs[i] += prec * info[i, j] * (beta[j] - level0);
                    }
                var cov = Invert(post); var chol = Cholesky(cov, L);
                var z = new double[L]; var draw = new double[L];
                for (int i = 0; i < L; i++) z[i] = Gauss(rnd);
                for (int i = 0; i < L; i++)
                {
                    for (int j = 0; j < L; j++) draw[i] += cov[i, j] * rhs[j];
                    for (int j = 0; j <= i; j++) draw[i] += chol[i, j] * z[j];
                }
                double mean = draw.Average();
                for (int i = 0; i < L; i++) rel[i][d] = draw[i] - mean;
                var fit = Unimodal(draw, weight);
                double min = fit.Min();
                if (L > 2 && Math.Min(fit[0], fit[L - 1]) < fit.Skip(1).Take(L - 2).Min() - 0.01) edge++;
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

        /// <summary>先降后升的保序回归。只假设“太慢和太快都不会更好”，不假设曲线左右对称。</summary>
        public static double[] Unimodal(double[] y, double[] w)
        {
            double[] best = null; double bestSse = double.MaxValue;
            for (int m = 0; m < y.Length; m++)
            {
                var left = Isotonic(y.Take(m + 1).Select(v => -v).ToArray(), w.Take(m + 1).ToArray()).Select(v => -v);
                var fit = left.Concat(Isotonic(y.Skip(m + 1).ToArray(), w.Skip(m + 1).ToArray())).ToArray();
                double sse = 0;
                for (int i = 0; i < y.Length; i++) sse += w[i] * (fit[i] - y[i]) * (fit[i] - y[i]);
                if (sse < bestSse - 1e-12) { bestSse = sse; best = fit; }
            }
            return best;
        }

        static double[] Isotonic(double[] y, double[] w)
        {
            var val = new List<double>(); var wt = new List<double>(); var len = new List<int>();
            for (int i = 0; i < y.Length; i++)
            {
                val.Add(y[i]); wt.Add(w[i]); len.Add(1);
                for (int k = val.Count - 1; k > 0 && val[k - 1] > val[k]; k--)
                {
                    double s = wt[k - 1] + wt[k];
                    val[k - 1] = (val[k - 1] * wt[k - 1] + val[k] * wt[k]) / s; wt[k - 1] = s; len[k - 1] += len[k];
                    val.RemoveAt(k); wt.RemoveAt(k); len.RemoveAt(k);
                }
            }
            return val.SelectMany((v, i) => Enumerable.Repeat(v, len[i])).ToArray();
        }

        static double[,] Sub(double[,] a, int n)
        {
            var o = new double[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) o[i, j] = a[i, j];
            return o;
        }

        static double[,] Invert(double[,] a)
        {
            int n = a.GetLength(0);
            var m = new double[n, 2 * n];
            for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) m[i, j] = a[i, j]; m[i, n + i] = 1; }
            for (int c = 0; c < n; c++)
            {
                int p = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
                for (int j = 0; j < 2 * n; j++) { double t = m[c, j]; m[c, j] = m[p, j]; m[p, j] = t; }
                double d = m[c, c];
                for (int j = 0; j < 2 * n; j++) m[c, j] /= d;
                for (int r = 0; r < n; r++)
                {
                    double k = m[r, c];
                    if (r != c && k != 0) for (int j = 0; j < 2 * n; j++) m[r, j] -= k * m[c, j];
                }
            }
            var o = new double[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) o[i, j] = m[i, n + j];
            return o;
        }

        static double[,] Cholesky(double[,] a, int n)
        {
            var l = new double[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j <= i; j++)
                {
                    double s = a[i, j];
                    for (int k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                    l[i, j] = i == j ? Math.Sqrt(Math.Max(s, 1e-12)) : s / l[j, j];
                }
            return l;
        }

        public static double Gauss(Random r)
        {
            return Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
        }
    }
}
