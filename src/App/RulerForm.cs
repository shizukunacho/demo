using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DpiFinder
{
    /// <summary>用尺子实测 DPI：移动 10 厘米，数一数鼠标报了多少个计数。</summary>
    sealed class RulerForm : Form
    {
        const int Times = 3;
        double Cm { get { return card ? 8.56 : 10; } }      // 银行卡长边的标准长度（ISO/IEC 7810 ID-1）
        bool card; readonly UiButton swap;
        readonly RawMouse mouse; readonly List<double> results = new List<double>();
        string line1 = "", line2 = "";
        long dx, dy; bool measuring;
        public double Dpi { get; private set; }

        public RulerForm(RawMouse mouse)
        {
            this.mouse = mouse;
            Text = "用尺子测 DPI"; BackColor = Ui.Paper; Icon = Ui.MakeIcon();
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true; DoubleBuffered = true;
            float s = Ui.Scale(this); ClientSize = new Size((int)(560 * s), (int)(322 * s));
            swap = new UiButton("没有尺子？用银行卡", Look.Quiet, () => { card = !card; swap.Text = card ? "改用尺子" : "没有尺子？用银行卡"; measuring = false; results.Clear(); Show_(""); });
            swap.SetBounds((int)(190 * s), (int)(270 * s), (int)(180 * s), (int)(34 * s)); swap.TabStop = false; Controls.Add(swap);
            Show_("");
            mouse.Input += OnRaw;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DeepCaption(this); }

        void Show_(string extra)
        {
            line1 = measuring ? card ? "贴着银行卡的长边，直线移到另一端，停稳后按空格" : "贴着尺子直线移动 10 厘米，停稳后按空格"
                : card ? "把鼠标边缘对准银行卡长边的一端，按空格" : "把鼠标边缘对准尺子的 0，按空格";
            line2 = extra + (measuring ? "" : string.Format("第 {0} 次，共 {1} 次", results.Count + 1, Times));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; float s = Ui.Scale(this); Ui.Prepare(g);
            Ui.Fill(g, new RectangleF(0, 0, ClientSize.Width, 160 * s), 0.1f, Ui.Deep);
            if (card) Ui.Stroke(g, new RectangleF(40 * s, 72 * s, 411 * s, 64 * s), 12 * s, Ui.OnDeepDim, 1.4f * s);
            else using (var p = new Pen(Ui.OnDeepDim, 1.4f * s))
                for (int mm = 0; mm <= 100; mm += 2)
                {
                    float x = (40 + mm * 4.8f) * s;
                    g.DrawLine(p, x, 112 * s, x, (112 - (mm % 10 == 0 ? 22 : 10)) * s);
                    if (mm % 10 == 0) Ui.Draw(g, (mm / 10).ToString(), Ui.Num(13 * s), Ui.OnDeepDim, x, 120 * s, 0, 0);
                }
            // 鼠标示意：测量时移到右端
            float mx = (measuring ? card ? 451 : 520 : 40) * s;
            using (var p = new Pen(Ui.Sun, 3 * s) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round }) g.DrawLine(p, mx, 112 * s, mx, 56 * s);
            Ui.Draw(g, line1, Ui.Text(18 * s, true), Ui.Ink, ClientSize.Width / 2f, 194 * s, 0, 0);
            Ui.Draw(g, line2, Ui.Text(14 * s), Ui.Dim, ClientSize.Width / 2f, 232 * s, 0, 0);
        }

        // 点过下面的按钮后，焦点在按钮上，空格不能再触发它
        protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space) e.Handled = true; base.OnKeyUp(e); }

        void OnRaw(MouseEventRaw e) { if (measuring && !e.Absolute) { dx += e.Dx; dy += e.Dy; } }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { Close(); return; }
            if (e.KeyCode != Keys.Space) return;
            e.Handled = true;
            if (!measuring) { dx = dy = 0; measuring = true; Show_(""); return; }
            measuring = false;
            double dpi = Math.Sqrt((double)dx * dx + (double)dy * dy) / Cm * 2.54;
            if (dpi < 50) { Show_("没有收到足够的移动，请重来。"); return; }
            results.Add(dpi);
            if (results.Count < Times) { Show_("这次测得 " + dpi.ToString("0") + "。"); return; }
            if (results.Max() / results.Min() > 1.08) { results.Clear(); Show_("三次相差太大，请重新测。"); return; }
            Dpi = Units.RoundDpi(results.OrderBy(v => v).ElementAt(1));
            DialogResult = DialogResult.OK;
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { mouse.Input -= OnRaw; base.OnFormClosed(e); }
    }
}
