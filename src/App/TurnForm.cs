using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace DpiFinder
{
    /// <summary>在游戏里实测转一圈的距离：连续转两圈，数两次点击之间的鼠标计数。只读取鼠标，不接触游戏。</summary>
    sealed class TurnForm : Form
    {
        readonly RawMouse mouse; readonly double dpi;
        readonly List<long> turns = new List<long>(); readonly UiButton ok, again, admin;
        long net; int clicks; bool left; string note = "";      // note：切回来还没测成时的原因
        public double Cm { get; private set; }
        public string CmText { get { return Cm.ToString(Cm < 10 ? "0.00" : "0.0"); } }
#if DEBUG
        internal bool AnyWindow;      // 自动测试时没有真的游戏窗口
#endif

        public TurnForm(RawMouse mouse, double dpi)
        {
            this.mouse = mouse; this.dpi = dpi;
            Text = "在游戏里测一圈"; BackColor = Ui.Paper; Icon = Ui.MakeIcon();
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; DoubleBuffered = true;
            float s = Ui.Scale(this); ClientSize = new Size((int)(560 * s), (int)(372 * s));
            ok = new UiButton("采用", Look.Primary, () => { DialogResult = DialogResult.OK; }) { Visible = false };
            again = new UiButton("重新测", Look.Quiet, Restart) { Visible = false };
            admin = new UiButton("以管理员身份重开", Look.Primary, () => { DialogResult = DialogResult.Retry; }) { Visible = false };
            admin.SetBounds((int)(368 * s), (int)(304 * s), (int)(160 * s), (int)(40 * s)); Controls.Add(admin);
            ok.SetBounds((int)(408 * s), (int)(304 * s), (int)(120 * s), (int)(40 * s)); again.SetBounds((int)(278 * s), (int)(304 * s), (int)(120 * s), (int)(40 * s));
            Controls.Add(ok); Controls.Add(again);
            mouse.Input += OnRaw;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DeepCaption(this); }
        protected override void OnFormClosed(FormClosedEventArgs e) { mouse.Input -= OnRaw; base.OnFormClosed(e); }
        void Restart() { turns.Clear(); net = 0; clicks = 0; Cm = 0; left = false; note = ""; ok.Visible = again.Visible = admin.Visible = false; Invalidate(); }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); left = true; }
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (!left || Cm > 0) return;
            admin.Visible = turns.Count == 0 && !Program.IsAdmin;
            note = turns.Count == 0 ? admin.Visible ? "没有收到游戏里的点击。如果游戏以管理员身份运行，本程序也要这样打开才能测。" : "没有收到游戏里的点击。切到游戏后，对准一个小物体点左键。"
                : turns.Count > 2 ? "还没有连续两圈一致。对准同一个物体再点，转慢一点，中途不要往回转。"
                : "还没测完：一共要点三次左键，中间转两圈。";
            Invalidate();
        }

        static bool OwnWindow()
        {
            uint pid; Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
            return pid == Process.GetCurrentProcess().Id;
        }

        void OnRaw(MouseEventRaw e)
        {
            if (e.Absolute || Cm > 0) return;
            net += e.Dx;
            if (!e.LeftDown) return;
            bool own = OwnWindow();
#if DEBUG
            own &= !AnyWindow;
#endif
            if (own) { net = 0; return; }          // 在本窗口里的点击不算
            double least = Turns.LeastCounts(dpi);
            turns.Add(net); clicks = Math.Abs(net) >= least && clicks > 0 ? 2 : 1; net = 0;
            double counts = Turns.Counts(turns, least);
            if (counts > 0)
            {
                clicks = 3; admin.Visible = false; Cm = counts / dpi * 2.54; ok.Visible = again.Visible = true; ok.Select();
                System.Media.SystemSounds.Asterisk.Play();
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; float s = Ui.Scale(this); Ui.Prepare(g);
            Ui.Fill(g, new RectangleF(0, 0, ClientSize.Width, 136 * s), 0.1f, Ui.Deep);
            for (int i = 0; i < 3; i++)
            {
                float x = (100 + 180 * i) * s, y = 60 * s, r = 19 * s; bool done = i < clicks;
                if (i < 2)
                    using (var p = new Pen(i + 1 < clicks ? Ui.Sun : Ui.OnDeepDim, 2 * s)) g.DrawLine(p, x + 30 * s, y, x + 150 * s, y);
                if (i < 2) Ui.Draw(g, "转满一圈", Ui.Text(13 * s), Ui.OnDeepDim, x + 90 * s, y - 26 * s, 0, 0);
                if (done) Ui.Fill(g, new RectangleF(x - r, y - r, 2 * r, 2 * r), r, Ui.Sun);
                else Ui.Stroke(g, new RectangleF(x - r, y - r, 2 * r, 2 * r), r, Ui.OnDeepDim, 2 * s);
                Ui.Centre(g, (i + 1).ToString(), Ui.Num(18 * s), done ? Ui.Deep : Color.White, x, y);
                Ui.Draw(g, "点左键", Ui.Text(13 * s), Ui.OnDeepDim, x, y + 28 * s, 0, 0);
            }
            Ui.Draw(g, Cm > 0 ? "转一圈 " + CmText + " 厘米" : "切到游戏，连续转两圈", Ui.Text(20 * s, true), Ui.Ink, 32 * s, 160 * s);
            string[] lines = Cm > 0 ? new[] { "两圈的结果一致。采用后会填到“转一圈”里。", "请确认“游戏内灵敏度”填的是刚才测的那个值。",
                    Cm < 5 ? "这是按 " + dpi + " DPI 算的。如果刚才手移动得更远，请先用尺子测一下 DPI。" : "以后在游戏里改了视野、显示器距离系数等设置，要重新测。" }
                : new[] { "进训练场，不要开镜，准星对准一个小物体，点左键。", "只朝一个方向转满一圈，对准同一个物体再点左键。再转一圈，再点一次。", "两圈一致时会响一声提示音，然后切回这里。" };
            if (note != "" && Cm == 0) Ui.Draw(g, note, Ui.Text(14 * s), Ui.Warn, 32 * s, 296 * s, (admin.Visible ? 316 : 496) * s);
            for (int i = 0; i < lines.Length; i++) Ui.Draw(g, lines[i], Ui.Text(14 * s), Ui.Dim, 32 * s, (200 + 26 * i) * s);
        }
    }
}
