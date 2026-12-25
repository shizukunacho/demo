using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace DpiFinder
{
    /// <summary>短测试中的一组。只存统计值。</summary>
    [DataContract]
    public sealed class BlockRecord
    {
        [DataMember] public string Round;      // 同一轮的各组共用一个编号
        [DataMember] public string Date;
        [DataMember] public double Level;      // 桌面：等效 DPI；FPS：每厘米转动角度
        [DataMember] public double LogTime;
        [DataMember] public double Time, SmallTime, Corrections, Landing, Overshoot, Stall, Misses;
        [DataMember] public double[] Logs;     // 每次点击的 ln(用时)，按“距离 × 大小”组合排列
        [DataMember] public int Feel;          // 1 太慢 2 刚好 3 太快
    }

    /// <summary>日常监测中的一天。只存累计值，不存位置和时间点。</summary>
    [DataContract]
    public sealed class DayRecord
    {
        [DataMember] public string Date;
        [DataMember] public int Speed;         // Windows 指针速度 1-20
        [DataMember] public double Level;      // 等效 DPI
        [DataMember] public int Skipped, N;
        [DataMember] public double SumD, SumT, SumDD, SumDT, Corrections, Overshoot, Stall;

        public bool Valid { get { return N >= DailyPlan.MinMoves; } }

        public void Add(double distance, double ms, MoveStats s)
        {
            if (Skipped < DailyPlan.Washout) { Skipped++; return; }
            double d = Math.Log(distance), t = Math.Log(ms);
            N++; SumD += d; SumT += t; SumDD += d * d; SumDT += d * t;
            Corrections += s.Corrections; if (s.Overshoot) Overshoot++; if (s.Stall) Stall++;
        }
    }

    [DataContract]
    public sealed class MonitorState
    {
        [DataMember] public bool Running;
        [DataMember] public List<int> Arms;
        [DataMember] public List<int> Queue;
        [DataMember] public bool Announced;    // 已提示过结论
        [DataMember] public string Manual;     // 用户这一天手动改过速度，当天不再干预。要存盘，否则重开程序又会改回去

        public MonitorState() { Defaults(default(StreamingContext)); }
        [OnDeserializing] void Defaults(StreamingContext c) { Arms = new List<int>(); Queue = new List<int>(); }
    }

    /// <summary>改动系统设置之前的原值，用来恢复。</summary>
    [DataContract]
    public sealed class SavedPointer
    {
        [DataMember] public int Speed;
        [DataMember] public int[] Accel;
    }

    /// <summary>一个游戏里现在用的设置。每个游戏的灵敏度和系数都不同，要分开记。</summary>
    [DataContract]
    public sealed class GameSetting
    {
        [DataMember] public string Name;
        [DataMember] public double Sens, Cm, Yaw;      // Cm、Yaw 只有要实测的游戏才有
        /// <summary>灵敏度为 1 时每个计数转动的角度，不知道时为 0。</summary>
        public double RealYaw { get { var g = DpiFinder.Game.Find(Name); return g.Custom ? Yaw : g.Yaw; } }
    }

    [DataContract]
    public sealed class Store
    {
        [DataMember] public double Dpi;
        [DataMember] public string Game;
        [DataMember] public double Sens, CustomCm;
        [DataMember] public string MouseId;
        [DataMember] public List<BlockRecord> Desktop;
        [DataMember] public List<BlockRecord> Fps;
        [DataMember] public List<DayRecord> Days;
        [DataMember] public MonitorState Monitor;
        [DataMember] public SavedPointer Original;
        [DataMember] public bool DpiKnown;     // 用户确认、量过或自己填过 DPI。没有时，第一次测试前要先确认
        [DataMember] public double TestedDpi;  // 已有成绩是按哪个 DPI 算的

        [DataMember] public double CustomYaw;  // 实测出的系数：灵敏度为 1 时每个计数转动的角度。只取决于游戏，改 DPI 和灵敏度都不变
        [DataMember] public string CustomGame; // 上一个版本用的：系数属于哪个游戏。只用来转换旧数据
        [DataMember] public List<GameSetting> Games;      // 其他游戏的设置。当前游戏的在 Sens、CustomCm、CustomYaw 里

        /// <summary>换游戏：存下现在这个游戏的设置，取出新游戏的。没填过的留空，不能沿用上一个游戏的灵敏度。</summary>
        public void SwitchGame(string name)
        {
            if (name == Game) return;
            var old = DpiFinder.Game.Find(Game);
            Games.RemoveAll(x => x.Name == old.Name || x.Name == Game);
            if (old.Plays && (Sens > 0 || CustomYaw > 0)) Games.Add(new GameSetting { Name = old.Name, Sens = Sens, Cm = old.Custom ? CustomCm : 0, Yaw = old.Custom ? CustomYaw : 0 });
            var g = Games.FirstOrDefault(x => x.Name == name) ?? new GameSetting();
            Games.Remove(g);
            Game = name; Sens = g.Sens; CustomCm = g.Cm; CustomYaw = g.Yaw;
            TurnFollows();      // 期间可能换过 DPI
        }

        void Upgrade()
        {
            var g = DpiFinder.Game.Find(Game);
            if (CustomGame != null && CustomGame != g.Name && CustomYaw > 0 && Games.All(x => x.Name != CustomGame)) Games.Add(new GameSetting { Name = CustomGame, Yaw = CustomYaw });
            CustomGame = null;
            if (!g.Custom) CustomCm = CustomYaw = 0;
        }

        /// <summary>填了或测了新的转一圈距离：由此算出这个游戏的系数。</summary>
        public void TurnMeasured(double cm) { CustomCm = cm; CustomYaw = 0; TurnFollows(); }

        /// <summary>DPI 或灵敏度变了，转一圈的距离要跟着变。系数还没有时，数值一齐就算出来。</summary>
        public void TurnFollows()
        {
            if (Sens <= 0 || Dpi <= 0) return;
            if (CustomYaw > 0) CustomCm = Units.Cm360(Dpi * Sens, CustomYaw);
            else if (CustomCm > 0) CustomYaw = Units.Turn / (CustomCm * Dpi * Sens);
        }

        /// <summary>DPI 之前填错了：真实值是原来的 k 倍，已有成绩的速度也都要乘上 k。</summary>
        public void Rescale(double k)
        {
            foreach (var b in Desktop) b.Level = ShortTest.Snap(b.Level * k);
            foreach (var b in Fps) b.Level = DpiFinder.Fps.Snap(b.Level * k);
            foreach (var d in Days) d.Level *= k;
        }

        public Store() { Defaults(default(StreamingContext)); }

        // 反序列化不经过构造函数，缺少的字段要在这里补默认值，否则旧版本的数据文件会让程序崩溃
        [OnDeserializing]
        void Defaults(StreamingContext c)
        {
            Dpi = 800; Game = ""; MouseId = "";
            Desktop = new List<BlockRecord>(); Fps = new List<BlockRecord>(); Days = new List<DayRecord>(); Monitor = new MonitorState(); Games = new List<GameSetting>();
        }

        public static string DefaultPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DpiFinder", "data.json"); }
        }

        string path;

        /// <summary>最近一次保存失败的原因，成功时为 null。</summary>
        public string Error { get; private set; }

        public static Store Load(string path)
        {
            var s = Read(path);
            if (s == null)
            {
                if (File.Exists(path)) try { File.Copy(path, path + ".broken", true); } catch (Exception e) when (Disk(e)) { }
                s = Read(path + ".bak") ?? new Store();
            }
            foreach (var b in s.Fps) b.Level = Math.Round(b.Level, 4);   // 旧数据没有取整，对不上现在的档位
            s.Upgrade();
            s.path = path;
            return s;
        }

        static bool Disk(Exception e) { return e is IOException || e is UnauthorizedAccessException; }

        static Store Read(string path)
        {
            for (int k = 0; k < 5 && File.Exists(path); k++)
                try
                {
                    using (var f = File.OpenRead(path)) return (Store)new DataContractJsonSerializer(typeof(Store)).ReadObject(f);
                }
                catch (SerializationException) { return null; }
                catch (Exception e) when (Disk(e)) { Thread.Sleep(100); }           // 可能正被杀毒或备份软件占用
            return null;
        }

        /// <summary>保存。文件被占用或磁盘已满时返回 false，不抛异常；数据仍在内存里，下次保存会再试。</summary>
        public bool Save()
        {
            string tmp = path + ".tmp";
            for (int k = 0; ; k++)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    // 先完整写进临时文件并落盘，再替换，断电也不会损坏已有数据。上一份留作备份
                    using (var f = File.Create(tmp)) { new DataContractJsonSerializer(typeof(Store)).WriteObject(f, this); f.Flush(true); }
                    if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true); else File.Move(tmp, path);
                    Error = null;
                    return true;
                }
                catch (Exception e) when (Disk(e))
                {
                    Error = e.Message;
                    if (k == 2) return false;
                    Thread.Sleep(60);
                }
        }
    }
}
