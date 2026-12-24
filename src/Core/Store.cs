using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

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

        public Store() { Defaults(default(StreamingContext)); }

        // 反序列化不经过构造函数，缺少的字段要在这里补默认值，否则旧版本的数据文件会让程序崩溃
        [OnDeserializing]
        void Defaults(StreamingContext c)
        {
            Dpi = 800; Game = ""; MouseId = "";
            Desktop = new List<BlockRecord>(); Fps = new List<BlockRecord>(); Days = new List<DayRecord>(); Monitor = new MonitorState();
        }

        public static string DefaultPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DpiFinder", "data.json"); }
        }

        string path;

        public static Store Load(string path)
        {
            Store s = null;
            if (File.Exists(path))
            {
                try { using (var f = File.OpenRead(path)) s = (Store)new DataContractJsonSerializer(typeof(Store)).ReadObject(f); }
                catch (SerializationException) { File.Copy(path, path + ".broken", true); }
            }
            s = s ?? new Store();
            foreach (var b in s.Fps) b.Level = Math.Round(b.Level, 4);   // 旧数据没有取整，对不上现在的档位
            s.path = path;
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // 先写临时文件再替换，断电也不会损坏已有数据
            string tmp = path + ".tmp";
            using (var f = File.Create(tmp)) new DataContractJsonSerializer(typeof(Store)).WriteObject(f, this);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
    }
}
