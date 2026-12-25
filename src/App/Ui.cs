using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DpiFinder
{
    /// <summary>颜色、字体和绘图工具。所有尺寸按 96 DPI 书写，绘制时乘以缩放倍率。</summary>
    static class Ui
    {
        public static readonly Color
            Deep = Hex(0x10342B), DeepLine = Hex(0x2B5247), OnDeep = Color.White, OnDeepDim = Hex(0xA9C4BA),
            Mint = Hex(0x43C296), Sun = Hex(0xFFC857),
            Paper = Color.White, Field = Hex(0xF1F5F3), Line = Hex(0xDFE6E2), Ink = Hex(0x15201B), Dim = Hex(0x5B6963),
            Accent = Hex(0x0E7C5B), AccentDark = Hex(0x0A6349), Soft = Hex(0xDFF2EA), Warn = Hex(0x9A4A00);

        static Color Hex(int v) { return Color.FromArgb(255, v >> 16 & 255, v >> 8 & 255, v & 255); }

        /// <summary>屏幕放不下主窗口时的缩小倍率，平时为 1。</summary>
        public static float Fit = 1;
        public static float Scale(Control c) { return c.DeviceDpi / 96f * Fit; }

        static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();
        static readonly string NumberFace = Installed("Bahnschrift") ? "Bahnschrift" : "Segoe UI";
        static bool Installed(string n) { using (var f = new Font(n, 10)) return f.Name == n; }

        static Font Get(string face, float px, FontStyle st)
        {
            string k = face + px + st; Font f;
            return Fonts.TryGetValue(k, out f) ? f : Fonts[k] = new Font(face, px, st, GraphicsUnit.Pixel);
        }
        public static Font Text(float px, bool bold = false) { return Get("Microsoft YaHei UI", px, bold ? FontStyle.Bold : FontStyle.Regular); }
        /// <summary>数字用类似仪表刻度的字体。</summary>
        public static Font Num(float px) { return Get(NumberFace, px, FontStyle.Bold); }

        static readonly StringFormat Fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces };

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        public static SizeF Measure(Graphics g, string s, Font f, float width = 0) { return width > 0 ? g.MeasureString(s, f, (int)width, Fmt) : g.MeasureString(s, f, PointF.Empty, Fmt); }

        /// <summary>align：-1 左 0 中 1 右。返回占用的高度。</summary>
        public static float Draw(Graphics g, string s, Font f, Color c, float x, float y, float width = 0, int align = -1)
        {
            var size = Measure(g, s, f, width);
            using (var b = new SolidBrush(c))
                if (width > 0) g.DrawString(s, f, b, new RectangleF(x, y, width, size.Height + 2), Fmt);
                else g.DrawString(s, f, b, x - (align < 0 ? 0 : align == 0 ? size.Width / 2 : size.Width), y, Fmt);
            return size.Height;
        }

        /// <summary>按笔画的实际范围上下居中。不同字体的留白不一样，按行高居中会偏。</summary>
        public static void Centre(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var p = new GraphicsPath())
            {
                p.AddString(s, f.FontFamily, (int)f.Style, f.Size, PointF.Empty, Fmt); var b = p.GetBounds();
                Draw(g, s, f, c, x, y - b.Top - b.Height / 2, 0, 0);
            }
        }

        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath(); d = Math.Min(d * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        public static void Fill(Graphics g, RectangleF r, float radius, Color c) { using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
        public static void Stroke(Graphics g, RectangleF r, float radius, Color c, float w) { using (var p = Round(r, radius)) using (var b = new Pen(c, w)) g.DrawPath(b, p); }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        /// <summary>让标题栏与顶部面板同色（Windows 11 支持，旧系统自动忽略）。</summary>
        public static void DeepCaption(Form f)
        {
            try
            {
                int c = Deep.R | Deep.G << 8 | Deep.B << 16, w = 0xFFFFFF;
                DwmSetWindowAttribute(f.Handle, 35, ref c, 4); DwmSetWindowAttribute(f.Handle, 36, ref w, 4);
            }
            catch (DllNotFoundException) { }
        }

        public static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(32, 32)) using (var g = Graphics.FromImage(bmp)) using (var p = new Pen(Sun, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round }) using (var t = new Pen(Color.White, 2))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Fill(g, new RectangleF(0, 0, 32, 32), 7, Deep);
                foreach (int x in new[] { 7, 12, 20, 25 }) g.DrawLine(t, x, 23, x, x == 7 || x == 25 ? 17 : 20);
                g.DrawLine(p, 16, 8, 16, 23);
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }

    enum Look { Primary, Quiet, OnDeep, Sun }

    /// <summary>自绘控件的公共部分：缩放、悬停、键盘操作。</summary>
    abstract class UiControl : Control
    {
        protected bool Hot, Down;
        protected UiControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; Cursor = Cursors.Hand;
        }
        protected float S { get { return Ui.Scale(this); } }
        protected override void OnMouseEnter(EventArgs e) { Hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hot = Down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Down = true; Focus(); Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); base.OnTextChanged(e); }
        protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); base.OnKeyUp(e); }
        protected void FocusRing(Graphics g, Color c)
        {
            if (Focused && ShowFocusCues) Ui.Stroke(g, new RectangleF(1, 1, Width - 2.5f, Height - 2.5f), 8 * S, c, 2 * S);
        }
    }

    sealed class UiButton : UiControl
    {
        public Look Look;
        public UiButton(string text, Look look, Action click) { Look = look; Text = text; AccessibleRole = AccessibleRole.PushButton; Click += delegate { click(); }; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); Ui.Prepare(g);
            Color back = Color.Empty, fore = Ui.Ink;
            switch (Look)
            {
                case Look.Primary: back = Hot ? Ui.AccentDark : Ui.Accent; fore = Color.White; break;
                case Look.Quiet: back = Hot ? Ui.Line : Ui.Field; break;
                case Look.OnDeep: back = Hot ? Color.FromArgb(0x3A, 0x64, 0x58) : Ui.DeepLine; fore = Color.White; break;
                case Look.Sun: back = Hot ? Color.FromArgb(0xFF, 0xD6, 0x80) : Ui.Sun; fore = Ui.Deep; break;
            }
            if (!Enabled) { back = Look == Look.OnDeep ? Ui.Deep : Ui.Field; fore = Look == Look.OnDeep ? Ui.OnDeepDim : Ui.Dim; }
            Ui.Fill(g, new RectangleF(0, Down ? S : 0, Width, Height - S), 8 * S, back);
            var f = Ui.Text(14 * S, Look == Look.Primary || Look == Look.Sun);
            var m = Ui.Measure(g, Text, f);
            Ui.Draw(g, Text, f, fore, (Width - m.Width) / 2, (Height - m.Height) / 2 + (Down ? S : 0));
            FocusRing(g, Look == Look.OnDeep ? Color.White : Ui.Ink);
        }
    }

    sealed class UiToggle : UiControl
    {
        bool on; public event Action<bool> Toggled;
        public bool On { get { return on; } set { on = value; Invalidate(); } }
        public UiToggle(string text) { Text = text; AccessibleRole = AccessibleRole.CheckButton; Click += delegate { On = !on; var h = Toggled; if (h != null) h(on); }; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); Ui.Prepare(g);
            float w = 40 * S, h = 22 * S, y = (Height - h) / 2, d = h - 6 * S;
            Ui.Fill(g, new RectangleF(0, y, w, h), h / 2, on ? Ui.Accent : Color.FromArgb(0xB9, 0xC5, 0xBF));
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, on ? w - d - 3 * S : 3 * S, y + 3 * S, d, d);
            var f = Ui.Text(13 * S);
            Ui.Draw(g, Text, f, Ui.Ink, w + 10 * S, (Height - Ui.Measure(g, Text, f).Height) / 2);
            FocusRing(g, Ui.Ink);
        }
    }

    /// <summary>圆角数字输入框，内部仍是系统文本框，保留无障碍支持。关掉输入法，免得打出全角数字。</summary>
    sealed class UiInput : Panel
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None, ImeMode = ImeMode.Disable, BackColor = Ui.Field, ForeColor = Ui.Ink };
        public UiInput(string name)
        {
            DoubleBuffered = true; ResizeRedraw = true; Cursor = Cursors.IBeam; Box.AccessibleName = name;
            Controls.Add(Box); Click += delegate { Box.Focus(); };
            // 点进来就全选，直接输入会替换旧数字；再点一次可以放置光标
            bool fresh = false; Box.Enter += delegate { fresh = true; Box.SelectAll(); };
            Box.MouseUp += delegate { if (fresh && Box.SelectionLength == 0) Box.SelectAll(); fresh = false; };
            Box.GotFocus += delegate { Invalidate(); }; Box.LostFocus += delegate { Invalidate(); };
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            float s = Ui.Scale(this); Box.Font = Ui.Num(18 * s);
            Box.SetBounds((int)(12 * s), (Height - Box.PreferredHeight) / 2 + (int)s, Width - (int)(24 * s), Box.PreferredHeight);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            float s = Ui.Scale(this); e.Graphics.Clear(Parent.BackColor); Ui.Prepare(e.Graphics);
            var r = new RectangleF(s, s, Width - 2.5f * s, Height - 2.5f * s);
            Ui.Fill(e.Graphics, r, 8 * s, Ui.Field);
            if (Box.Focused) Ui.Stroke(e.Graphics, r, 8 * s, Ui.Accent, 2 * s);
        }
    }

    sealed class UiPicker : UiControl
    {
        readonly object[] items; public object Selected { get; private set; } public event Action Changed;
        public UiPicker(string name, object[] items, object selected)
        {
            this.items = items; Selected = selected; AccessibleRole = AccessibleRole.ComboBox; AccessibleDescription = name; AccessibleName = selected.ToString();
            Click += delegate { Open(); };
        }
        void Open()
        {
            var menu = new ContextMenuStrip { ShowImageMargin = false, Font = Ui.Text(14 * S), BackColor = Color.White, MinimumSize = new Size(Width, 0) };
            foreach (var i in items)
            {
                var item = i;
                var m = new ToolStripMenuItem(item.ToString()) { ForeColor = Ui.Ink, Padding = new Padding(4, (int)(5 * S), 4, (int)(5 * S)) };
                m.Click += delegate { Selected = item; AccessibleName = item.ToString(); Invalidate(); var h = Changed; if (h != null) h(); };
                menu.Items.Add(m);
            }
            menu.Show(this, 0, Height + (int)(4 * S));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); Ui.Prepare(g);
            Ui.Fill(g, new RectangleF(S, S, Width - 2.5f * S, Height - 2.5f * S), 8 * S, Hot ? Ui.Line : Ui.Field);
            var f = Ui.Text(14 * S); string t = Selected.ToString();
            Ui.Draw(g, t, f, Ui.Ink, 13 * S, (Height - Ui.Measure(g, t, f).Height) / 2);
            float x = Width - 22 * S, y = Height / 2f - 2 * S;
            using (var p = new Pen(Ui.Dim, 1.8f * S) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(x - 5 * S, y), new PointF(x, y + 5 * S), new PointF(x + 5 * S, y) });
            FocusRing(g, Ui.Ink);
        }
    }

    /// <summary>速度尺：对数刻度，标出合适区间、建议值和当前值。</summary>
    static class SpeedRuler
    {
        public static void Draw(Graphics g, RectangleF r, float s, double current, double low, double high, double best, string label = "建议")
        {
            double a = Math.Log(Math.Min(200, current * 0.8), 2), b = Math.Log(Math.Max(3200, Math.Max(current, high) * 1.25), 2);
            Func<double, float> X = v => (float)(r.Left + r.Width * (Math.Log(v, 2) - a) / (b - a));
            float baseY = r.Top + 34 * s;
            if (high > 0) Ui.Fill(g, new RectangleF(X(low), baseY - 26 * s, Math.Max(6 * s, X(high) - X(low)), 26 * s), 5 * s, Ui.Mint);
            using (var tick = new Pen(Ui.OnDeepDim, 1.4f * s)) using (var minor = new Pen(Color.FromArgb(0x52, 0x78, 0x6C), 1.2f * s))
            using (var dark = new Pen(Color.FromArgb(0x23, 0x80, 0x62), 1.2f * s))
            {
                for (double v = 100; v <= Math.Pow(2, b); v += v < 1000 ? 50 : v < 3200 ? 100 : v < 6400 ? 400 : v < 12800 ? 800 : 3200)
                {
                    float x = X(v); if (x < r.Left - 1) continue;
                    bool major = v == 200 || v == 400 || v == 800 || v == 1600 || v == 3200 || v == 6400 || v == 12800 || v == 25600;
                    bool inBand = high > 0 && v >= low && v <= high;
                    g.DrawLine(inBand ? dark : major ? tick : minor, x, baseY, x, baseY - (major ? 16 : 8) * s);
                    if (major) Ui.Draw(g, v.ToString("0"), Ui.Num(13 * s), Ui.OnDeepDim, x, baseY + 6 * s, 0, 0);
                }
                g.DrawLine(tick, r.Left, baseY, r.Right, baseY);
            }
            bool same = best <= 0 || Math.Abs(Math.Log(best / current)) < 0.04;
            Pin(g, X(current), baseY, s, same && best > 0 ? Ui.Sun : Color.White, same && best > 0 ? label == "建议" ? "当前，不用改" : "当前，" + label : "当前", !same && best < current ? -1 : 1);
            if (!same) Pin(g, X(best), baseY, s, Ui.Sun, label, best < current ? 1 : -1, true);
        }

        static void Pin(Graphics g, float x, float y, float s, Color c, string label, int side, bool flip = false)
        {
            using (var p = new Pen(c, 3 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, x, y, x, y - 40 * s);
            side = flip ? -side : side;
            Ui.Draw(g, label, Ui.Text(13 * s, true), c, x + side * 9 * s, y - 48 * s, 0, side > 0 ? -1 : 1);
        }
    }

    /// <summary>与主界面同风格的确认框。</summary>
    sealed class UiDialog : Form
    {
        readonly string title, body; readonly UiButton ok, cancel; DialogResult second = DialogResult.Cancel;
        UiDialog(string title, string body, string yes, string no)
        {
            this.title = title; this.body = body; Text = "DPI Finder"; BackColor = Ui.Paper; Icon = Ui.MakeIcon();
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; DoubleBuffered = true; KeyPreview = true;
            ok = new UiButton(yes, Look.Primary, () => { DialogResult = DialogResult.OK; });
            Controls.Add(ok);
            if (no != null) { cancel = new UiButton(no, Look.Quiet, () => { DialogResult = second; }); Controls.Add(cancel); }
        }
        protected override void OnLoad(EventArgs e)
        {
            float s = Ui.Scale(this), w = 480 * s, bodyH;
            using (var g = CreateGraphics()) bodyH = Ui.Measure(g, body, Ui.Text(14 * s), w - 64 * s).Height;
            ClientSize = new Size((int)w, (int)(76 * s + bodyH + 84 * s));
            int bw = (int)(120 * s), bh = (int)(40 * s), y = ClientSize.Height - bh - (int)(24 * s), x = ClientSize.Width - (int)(32 * s) - bw;
            ok.SetBounds(x, y, bw, bh); if (cancel != null) cancel.SetBounds(x - bw - (int)(10 * s), y, bw, bh);
            if (Owner != null) Location = new Point(Owner.Left + (Owner.Width - Width) / 2, Owner.Top + (Owner.Height - Height) / 2);
            ok.Select(); base.OnLoad(e);
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            float s = Ui.Scale(this); Ui.Prepare(e.Graphics);
            Ui.Draw(e.Graphics, title, Ui.Text(19 * s, true), Ui.Ink, 32 * s, 28 * s);
            Ui.Draw(e.Graphics, body, Ui.Text(14 * s), Ui.Ink, 32 * s, 70 * s, ClientSize.Width - 64 * s);
        }
        public static bool Ask(IWin32Window owner, string title, string body, string yes, string no)
        {
            using (var d = new UiDialog(title, body, yes, no) { StartPosition = FormStartPosition.Manual }) return d.ShowDialog(owner) == DialogResult.OK;
        }
        /// <summary>两个选择都不是“取消”时用：第一个返回 1，第二个返回 2，直接关掉返回 0。</summary>
        public static int Pick(IWin32Window owner, string title, string body, string first, string other)
        {
            using (var d = new UiDialog(title, body, first, other) { StartPosition = FormStartPosition.Manual, second = DialogResult.No })
            { var r = d.ShowDialog(owner); return r == DialogResult.OK ? 1 : r == DialogResult.No ? 2 : 0; }
        }
        public static void Tell(IWin32Window owner, string title, string body) { Ask(owner, title, body, "知道了", null); }
    }
}
