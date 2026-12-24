using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DpiFinder
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
        [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint header);
        [DllImport("user32.dll")] public static extern uint GetRawInputBuffer(IntPtr data, ref uint size, uint header);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW")] public static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, StringBuilder data, ref uint size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWaitableTimerExW")] public static extern IntPtr CreateWaitableTimerEx(IntPtr security, string name, uint flags, uint access);
        [DllImport("kernel32.dll")] public static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr done, IntPtr arg, bool resume);
        [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("imm32.dll")] public static extern IntPtr ImmAssociateContext(IntPtr window, IntPtr context);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
#if DEBUG
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
#endif
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiGet(uint a, uint u, ref int v, uint f);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiSet(uint a, uint u, IntPtr v, uint f);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiArr(uint a, uint u, int[] v, uint f);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        // 第四个参数为 0：只对本次登录生效，不写入注册表。即使程序崩溃，注销或重启后也会恢复原样
        public static int PointerSpeed
        {
            get { int v = 10; SpiGet(0x70, 0, ref v, 0); return v; }
            set
            {
#if DEBUG
                if (OnWine) { SpiSet(0x71, (uint)value, new IntPtr(value), 0); return; }   // Wine 从第二个参数取值
#endif
                SpiSet(0x71, 0, new IntPtr(value), 0);
            }
        }
#if DEBUG
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string n);
        [DllImport("kernel32.dll")] static extern IntPtr GetProcAddress(IntPtr h, string n);
        public static readonly bool OnWine = GetProcAddress(GetModuleHandle("ntdll.dll"), "wine_get_version") != IntPtr.Zero;
#endif
        public static int[] PointerAccel
        {
            get { var v = new int[3]; SpiArr(3, 0, v, 0); return v; }
            set { SpiArr(4, 0, value, 0); }
        }
        /// <summary>按用户的确认永久修改（写入用户设置，重启后仍有效）：指针速度，并关闭“提高指针精确度”。</summary>
        public static bool SavePointer(int speed)
        {
            uint second = 0;
#if DEBUG
            if (OnWine) second = (uint)speed;
#endif
            return SpiSet(0x71, second, new IntPtr(speed), 3) & SpiArr(4, 0, new[] { 0, 0, 0 }, 3) && PointerSpeed == speed && !AccelOn;
        }
        public static bool AccelOn { get { return PointerAccel[2] != 0; } }

        /// <summary>前台是别的程序的全屏窗口（多半是游戏或视频）。</summary>
        public static bool FullscreenAppActive()
        {
            int state;
            if (SHQueryUserNotificationState(out state) == 0 && state == 3) return true;
            IntPtr h = GetForegroundWindow();
            uint pid; RECT r;
            if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return false;
            GetWindowThreadProcessId(h, out pid);
            if (pid == Process.GetCurrentProcess().Id) return false;
            var name = new StringBuilder(64);
            GetClassName(h, name, 64);
            string c = name.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
            var rect = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            return rect.Contains(Screen.FromHandle(h).Bounds) && !IsMaximized(h);
        }
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        static bool IsMaximized(IntPtr h) { return IsZoomed(h) && (GetWindowLong(h, -16) & 0x00C00000) == 0x00C00000; }
    }

    struct MouseEventRaw
    {
        public double Time; public int Dx, Dy; public ushort Buttons; public IntPtr Device; public bool Absolute;
        public bool LeftDown { get { return (Buttons & 1) != 0; } }
        public bool LeftUp { get { return (Buttons & 2) != 0; } }
        public bool Other { get { return (Buttons & ~3) != 0; } }
    }

    /// <summary>
    /// 通过 Raw Input 读取鼠标的原始计数，不受 Windows 指针速度和加速影响。
    /// 只登记鼠标，不接收键盘，也不使用钩子或注入。
    /// </summary>
    sealed class RawMouse : NativeWindow, IDisposable
    {
        Action<MouseEventRaw> input;
        /// <summary>有人订阅时才向系统登记，没有时（例如全屏游戏中）不收任何鼠标消息，零开销。</summary>
        public event Action<MouseEventRaw> Input
        {
            add { if (input == null) Register(0x100, Handle); input += value; }      // RIDEV_INPUTSINK：窗口不在前台时也接收
            remove { bool had = input != null; input -= value; if (had && input == null) Register(1, IntPtr.Zero); }
        }
        /// <summary>省电模式：攒 4 毫秒再一起读，免得高回报率鼠标每秒唤醒程序几千次。正式测试时关闭，保证画面及时。</summary>
        public bool Gentle = true;
        readonly IntPtr rest = Native.CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x1F0003);      // 2：高精度计时
#if DEBUG
        internal static bool Single;      // 对照用：一条消息只读一个事件
#endif
        /// <summary>一批事件处理完，适合在这时更新画面。</summary>
        public event Action Done;
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static readonly uint HeaderSize = (uint)(8 + 2 * IntPtr.Size);
        const int BufferSize = 16384;
        readonly IntPtr one = Marshal.AllocHGlobal(256), buffer = Marshal.AllocHGlobal(BufferSize); bool reading;
        readonly Dictionary<IntPtr, string> names = new Dictionary<IntPtr, string>();
        public static double Now { get { return Clock.Elapsed.TotalMilliseconds; } }

        public RawMouse()
        {
            CreateHandle(new CreateParams { Caption = "DpiFinderInput" });
        }

        static void Register(uint flags, IntPtr target)
        {
            var d = new[] { new Native.RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = flags, Target = target } };
            if (!Native.RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE))) && flags != 1)
                throw new System.ComponentModel.Win32Exception();
        }

        /// <summary>鼠标型号标识（VID/PID），用来忽略触控板和其他鼠标。</summary>
        public string DeviceId(IntPtr dev)
        {
            string id;
            if (names.TryGetValue(dev, out id)) return id;
            uint n = 0;
            Native.GetRawInputDeviceInfo(dev, 0x20000007, null, ref n);
            var sb = new StringBuilder((int)n + 1);
            if (n > 0) Native.GetRawInputDeviceInfo(dev, 0x20000007, sb, ref n);
            var parts = sb.ToString().Split('#');
            id = parts.Length > 1 ? parts[1].Split('&').Length > 1 ? parts[1].Split('&')[0] + "&" + parts[1].Split('&')[1] : parts[1] : "";
            return names[dev] = id;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0xFF)
            {
                uint size = 256;
                uint got = Native.GetRawInputData(m.LParam, 0x10000003, one, ref size, HeaderSize);
                if (got != uint.MaxValue) Raise(one);
                if (!reading)
                {
                    // 高回报率鼠标每秒有几千个事件，逐条走消息循环开销太大，所以把已经排队的一次读完。
                    // 限时 4 毫秒，留时间给重绘和键盘
                    reading = true;
                    if (Gentle) Rest();
                    double start = Now;
#if DEBUG
                    if (Single) start = double.NegativeInfinity;
#endif
                    try { while (Now - start < 4 && ReadQueued()) { } }
                    finally { reading = false; }
                    var h = Done;
                    if (h != null) h();
                }
            }
            base.WndProc(ref m);
        }

        void Rest()
        {
            long due = -40000;      // 单位 100 纳秒，负数表示从现在算起
            if (rest == IntPtr.Zero || !Native.SetWaitableTimer(rest, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) System.Threading.Thread.Sleep(1);
            else Native.WaitForSingleObject(rest, 20);
        }

        bool ReadQueued()
        {
            uint size = BufferSize, n = Native.GetRawInputBuffer(buffer, ref size, HeaderSize);
            if (n == uint.MaxValue) return false;
            IntPtr p = buffer;
            for (uint k = 0; k < n; k++)
            {
                Raise(p);
                p += (Marshal.ReadInt32(p, 4) + IntPtr.Size - 1) & -IntPtr.Size;      // 每条按指针大小对齐
            }
            return n > 0;
        }

        void Raise(IntPtr p)
        {
            var h = input;
            if (h == null || Marshal.ReadInt32(p) != 0) return;
            int o = (int)HeaderSize;
            h(new MouseEventRaw
            {
                Time = Now,
                Device = Marshal.ReadIntPtr(p, 8),
                Absolute = (Marshal.ReadInt16(p, o) & 1) != 0,
                Buttons = (ushort)Marshal.ReadInt16(p, o + 4),
                Dx = Marshal.ReadInt32(p, o + 12),
                Dy = Marshal.ReadInt32(p, o + 16),
            });
        }

        public void Dispose() { input = null; Register(1, IntPtr.Zero); DestroyHandle(); Native.CloseHandle(rest); Marshal.FreeHGlobal(one); Marshal.FreeHGlobal(buffer); }
    }
}
