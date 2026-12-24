using System;
using System.Collections.Generic;

namespace DpiFinder
{
    /// <summary>轨迹上的一个点。T 为毫秒，X/Y 为像素或角度。</summary>
    public struct Sample
    {
        public double T, X, Y;
        public Sample(double t, double x, double y) { T = t; X = x; Y = y; }
    }

    public sealed class MoveStats
    {
        public double Distance;    // 起点到目标中心
        public double PathRatio;   // 实际路程 / 直线距离
        public double Landing;     // 第一下大幅移动结束时走完的比例
        public int Corrections;    // 第一下之后的修正次数
        public bool Overshoot;     // 越过目标远端边缘
        public bool Stall;         // 离目标还远时停顿（多半是抬起鼠标重放）
    }

    /// <summary>把一次移动拆成“第一下大幅移动”和“后续修正”。</summary>
    public static class Trajectory
    {
        const double Step = 10;            // 重采样间隔 ms
        const double Sigma = 2;            // 平滑宽度，单位为采样格（20 ms）
        const double NoiseFloor = 0.05;    // 低于峰值速度 5% 视为静止
        const double ValleyRatio = 0.6;    // 两峰之间的谷低于较小峰的 60% 才算两次移动
        const double StallMs = 100;
        const double MinCounts = 1.5;      // 位移不到 1.5 个鼠标计数的峰是取整或手抖，不算修正
        const double StillRate = 0.6;      // 每 10 ms 不到 0.6 个计数视为静止

        /// <param name="grain">一个鼠标计数对应的像素或角度。倍率越高计数越粗，不考虑它会把高速档的取整误差当成修正。</param>
        public static MoveStats Analyse(IList<Sample> raw, double endTime, double tx, double ty, double width, double grain)
        {
            var r = new MoveStats();
            var s0 = raw[0];
            double dx = tx - s0.X, dy = ty - s0.Y;
            r.Distance = Math.Sqrt(dx * dx + dy * dy);
            if (raw.Count < 3 || r.Distance <= 0) { r.PathRatio = 1; r.Landing = 1; return r; }
            double ux = dx / r.Distance, uy = dy / r.Distance;

            double path = 0, furthest = 0;
            for (int i = 1; i < raw.Count; i++)
            {
                path += Hypot(raw[i].X - raw[i - 1].X, raw[i].Y - raw[i - 1].Y);
                furthest = Math.Max(furthest, (raw[i].X - s0.X) * ux + (raw[i].Y - s0.Y) * uy);
            }
            r.PathRatio = path / r.Distance;
            r.Overshoot = furthest > r.Distance + width / 2;

            // 鼠标不动时系统不发事件，所以长间隔要当作“停在原地”，而不是缓慢移动
            var pts = new List<Sample> { s0 };
            for (int i = 1; i < raw.Count; i++)
            {
                var prev = raw[i - 1];
                if (raw[i].T - prev.T > 30) pts.Add(new Sample(raw[i].T - 16, prev.X, prev.Y));
                pts.Add(raw[i]);
            }
            var last = pts[pts.Count - 1];
            if (endTime > last.T) pts.Add(new Sample(endTime, last.X, last.Y));

            int n = Math.Max(2, (int)Math.Ceiling((pts[pts.Count - 1].T - s0.T) / Step) + 1);
            var x = new double[n]; var y = new double[n];
            for (int i = 0, k = 0; i < n; i++)
            {
                double t = s0.T + i * Step;
                while (k < pts.Count - 2 && pts[k + 1].T <= t) k++;
                Sample a = pts[k], b = pts[k + 1];
                double f = b.T > a.T ? Math.Min(1, Math.Max(0, (t - a.T) / (b.T - a.T))) : 1;
                x[i] = a.X + (b.X - a.X) * f; y[i] = a.Y + (b.Y - a.Y) * f;
            }
            var v = new double[n];
            for (int i = 1; i < n; i++) v[i] = Hypot(x[i] - x[i - 1], y[i] - y[i - 1]);
            v = Smooth(v);

            double peak = 0;
            foreach (var q in v) peak = Math.Max(peak, q);
            if (peak <= 0) { r.Landing = 0; return r; }

            var peaks = FindPeaks(v, peak * NoiseFloor);
            for (int i = peaks.Count - 1; i > 0; i--)
            {
                int a = ValleyBetween(v, peaks[i - 1], peaks[i]), b = i + 1 < peaks.Count ? ValleyBetween(v, peaks[i], peaks[i + 1]) : n - 1;
                if (Hypot(x[b] - x[a], y[b] - y[a]) < MinCounts * grain) peaks.RemoveAt(i);
            }
            int first = peaks.FindIndex(p => v[p] >= peak * 0.2);
            r.Corrections = peaks.Count - first - 1;
            int end = first + 1 < peaks.Count ? ValleyBetween(v, peaks[first], peaks[first + 1]) : n - 1;
            r.Landing = ((x[end] - s0.X) * ux + (y[end] - s0.Y) * uy) / r.Distance;

            double far = Math.Max(2 * width, 0.15 * r.Distance), slow = Math.Max(peak * NoiseFloor, StillRate * grain), still = 0;
            for (int i = peaks[first]; i < n; i++)
            {
                bool stopped = v[i] < slow && Hypot(tx - x[i], ty - y[i]) > far;
                still = stopped ? still + Step : 0;
                if (still >= StallMs) { r.Stall = true; break; }
            }
            return r;
        }

        static List<int> FindPeaks(double[] v, double floor)
        {
            var peaks = new List<int>();
            for (int i = 0; i < v.Length; i++)
            {
                double l = i > 0 ? v[i - 1] : 0, h = i < v.Length - 1 ? v[i + 1] : 0;
                if (v[i] >= floor && v[i] > l && v[i] >= h) peaks.Add(i);
            }
            // 谷不够深的相邻峰合并，保留较高的一个
            for (int i = 0; i + 1 < peaks.Count;)
            {
                int a = peaks[i], b = peaks[i + 1];
                if (v[ValleyBetween(v, a, b)] > ValleyRatio * Math.Min(v[a], v[b]))
                {
                    peaks.RemoveAt(v[a] >= v[b] ? i + 1 : i);
                    if (i > 0) i--;
                }
                else i++;
            }
            return peaks;
        }

        static int ValleyBetween(double[] v, int a, int b)
        {
            int m = a;
            for (int i = a; i <= b; i++) if (v[i] < v[m]) m = i;
            return m;
        }

        static double[] Smooth(double[] v)
        {
            const int R = 6;
            var o = new double[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                double s = 0, w = 0;
                for (int j = Math.Max(0, i - R); j <= Math.Min(v.Length - 1, i + R); j++)
                {
                    double g = Math.Exp(-(i - j) * (i - j) / (2 * Sigma * Sigma));
                    s += g * v[j]; w += g;
                }
                o[i] = s / w;
            }
            return o;
        }

        static double Hypot(double a, double b) { return Math.Sqrt(a * a + b * b); }
    }
}
