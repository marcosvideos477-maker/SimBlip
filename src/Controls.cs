using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SimBlip
{
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(18, 20, 24);
        public static readonly Color Side = Color.FromArgb(13, 14, 17);
        public static readonly Color Card = Color.FromArgb(27, 30, 36);
        public static readonly Color Panel2 = Color.FromArgb(39, 43, 52);
        public static readonly Color Border = Color.FromArgb(62, 67, 80);
        public static readonly Color Hover = Color.FromArgb(50, 55, 66);
        public static readonly Color Grid = Color.FromArgb(52, 57, 68);
        public static readonly Color Text = Color.FromArgb(234, 236, 239);
        public static readonly Color Dim = Color.FromArgb(150, 156, 167);
        public static readonly Color Accent = Color.FromArgb(255, 110, 30);
        public static readonly Color AccentDim = Color.FromArgb(150, 72, 28);
        public static readonly Color Blue = Color.FromArgb(56, 160, 232);
        public static readonly Color BlueDim = Color.FromArgb(32, 88, 130);
        public static readonly Color Green = Color.FromArgb(46, 204, 113);
        public static readonly Color Red = Color.FromArgb(235, 87, 87);
        public static readonly Color Yellow = Color.FromArgb(242, 201, 76);

        public static Font F(float size, FontStyle style)
        {
            return new Font("Segoe UI", size, style, GraphicsUnit.Point);
        }
    }

    /// <summary>Barra de nivel dibujada a mano (sin la animación lenta del ProgressBar de Windows).</summary>
    internal sealed class LevelBar : Control
    {
        float value;
        public Color BarColor = Theme.Accent;
        public string Caption = "";

        public LevelBar()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Font = Theme.F(9f, FontStyle.Regular);
        }

        public float Value
        {
            get { return value; }
            set
            {
                float v = value < 0 ? 0 : (value > 1 ? 1 : value);
                if (Math.Abs(v - this.value) < 0.002f) return;
                this.value = v;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = ClientRectangle;
            using (SolidBrush bg = new SolidBrush(Theme.Panel2)) g.FillRectangle(bg, r);
            int w = (int)Math.Round(r.Width * value);
            if (w > 0) using (SolidBrush fb = new SolidBrush(BarColor)) g.FillRectangle(fb, 0, 0, w, r.Height);
            Rectangle tr = new Rectangle(8, 0, r.Width - 16, r.Height);
            TextRenderer.DrawText(g, Caption, Font, tr, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, ((int)Math.Round(value * 100)).ToString() + " %", Font, tr, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }
    }

    internal sealed class NoWheelTrackBar : TrackBar
    {
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandledMouseEventArgs h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true; // que la rueda del ratón desplace la página y no cambie el ajuste
            if (Parent != null)
            {
                Control p = Parent;
                while (p != null && !(p is ScrollableControl && ((ScrollableControl)p).AutoScroll)) p = p.Parent;
                if (p != null)
                {
                    ScrollableControl sc = (ScrollableControl)p;
                    Point pos = sc.AutoScrollPosition;
                    sc.AutoScrollPosition = new Point(-pos.X, Math.Max(0, -pos.Y - e.Delta / 2));
                }
            }
        }
    }

    /// <summary>Fila con texto + deslizador + casilla numérica sincronizados.</summary>
    internal sealed class SliderRow
    {
        public readonly TrackBar Track;
        public readonly NumericUpDown Num;
        readonly Label caption, unit;
        bool sync;
        public event EventHandler Changed;

        public SliderRow(Control parent, string text, string unitText, int min, int max, int y)
        {
            caption = new Label();
            caption.Text = text;
            caption.Location = new Point(16, y + 5);
            caption.Size = new Size(170, 22);
            caption.ForeColor = Theme.Text;
            caption.Font = Theme.F(9.5f, FontStyle.Regular);
            parent.Controls.Add(caption);

            Track = new NoWheelTrackBar();
            Track.Minimum = min;
            Track.Maximum = max;
            Track.TickStyle = TickStyle.None;
            Track.AutoSize = false;
            Track.Location = new Point(186, y);
            Track.Size = new Size(380, 32);
            Track.BackColor = Theme.Card;
            Track.SmallChange = 1;
            Track.LargeChange = Math.Max(1, (max - min) / 10);
            parent.Controls.Add(Track);

            Num = new NumericUpDown();
            Num.Minimum = min;
            Num.Maximum = max;
            Num.Location = new Point(574, y + 3);
            Num.Size = new Size(70, 24);
            Num.BackColor = Theme.Panel2;
            Num.ForeColor = Theme.Text;
            Num.BorderStyle = BorderStyle.FixedSingle;
            Num.TextAlign = HorizontalAlignment.Right;
            Num.Font = Theme.F(9.5f, FontStyle.Regular);
            parent.Controls.Add(Num);

            unit = new Label();
            unit.Text = unitText;
            unit.Location = new Point(648, y + 5);
            unit.Size = new Size(46, 22);
            unit.ForeColor = Theme.Dim;
            unit.Font = Theme.F(9.5f, FontStyle.Regular);
            parent.Controls.Add(unit);

            Track.ValueChanged += delegate
            {
                if (sync) return;
                sync = true; Num.Value = Track.Value; sync = false;
                Fire();
            };
            Num.ValueChanged += delegate
            {
                if (sync) return;
                sync = true; Track.Value = (int)Num.Value; sync = false;
                Fire();
            };
        }

        void Fire()
        {
            EventHandler h = Changed;
            if (h != null) h(this, EventArgs.Empty);
        }

        public int Value
        {
            get { return (int)Num.Value; }
            set
            {
                int v = Math.Max(Track.Minimum, Math.Min(Track.Maximum, value));
                sync = true;
                Track.Value = v;
                Num.Value = v;
                sync = false;
            }
        }

        public bool Enabled
        {
            set
            {
                Track.Enabled = value;
                Num.Enabled = value;
                caption.ForeColor = value ? Theme.Text : Theme.Dim;
            }
        }
    }

    /// <summary>Gráfico de lo que recibe el juego durante un cambio (gas, embrague y momento del cambio).</summary>
    internal sealed class TimelinePreview : Control
    {
        readonly bool down;
        readonly Func<Settings> source;
        Rectangle plot;
        double total;

        public TimelinePreview(bool down, Func<Settings> source)
        {
            this.down = down;
            this.source = source;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel2;
            Font = Theme.F(8.5f, FontStyle.Regular);
        }

        float X(double ms) { return (float)(plot.Left + ms / total * plot.Width); }
        float Y(double v) { return (float)(plot.Bottom - v * plot.Height); }

        static double NiceStep(double t)
        {
            double[] steps = { 5, 10, 20, 25, 50, 100, 200, 250, 500 };
            foreach (double st in steps) if (t / st <= 8) return st;
            return 1000;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Settings s = source();
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            if (s == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int fh = Font.Height;
            plot = new Rectangle(fh * 3, fh, Width - fh * 3 - 14, Height - fh * 2 - 10);
            if (plot.Width < 20 || plot.Height < 20) return;

            bool fwd = s.ForwardShifts;
            bool gasOn, cluOn, cutOn;
            double shiftAt, end, gS = 0, gE = 0, gR = 0, gL = 0, cE = 0, cL = 0, cutE = 0;
            if (down)
            {
                gasOn = (s.Mode == 1 || s.Mode == 3) && s.BlipLevel > 0;
                cluOn = s.ClutchOnDownshift && s.ClutchDownLevel > 0;
                cutOn = false;
                shiftAt = fwd && (gasOn || cluOn) ? s.ShiftDownDelayMs : 0;
                gS = s.BlipDelayMs;
                gE = gS + s.BlipDurationMs;
                if (fwd && gE < shiftAt + 10) gE = shiftAt + 10;
                gR = gE + s.BlipRampMs;
                gL = s.BlipLevel / 100.0;
                cE = s.ClutchDownMs;
                if (fwd && cE < shiftAt + 20) cE = shiftAt + 20;
                cL = s.ClutchDownLevel / 100.0;
                end = Math.Max(gasOn ? gR : 0, cluOn ? cE : 0);
            }
            else
            {
                gasOn = false;
                cluOn = (s.Mode == 2 || s.Mode == 3) && s.ClutchUpLevel > 0;
                cutOn = s.CutOnUpshift;
                shiftAt = fwd && (cluOn || cutOn) ? s.ShiftUpDelayMs : 0;
                cE = s.ClutchUpMs;
                if (fwd && cE < shiftAt + 20) cE = shiftAt + 20;
                cL = s.ClutchUpLevel / 100.0;
                cutE = s.CutMs;
                if (fwd && cutE < shiftAt + 20) cutE = shiftAt + 20;
                end = Math.Max(cluOn ? cE : 0, cutOn ? cutE : 0);
            }
            end = Math.Max(end, shiftAt + 20);
            total = Math.Max(60, end * 1.15);

            double step = NiceStep(total);
            using (Pen grid = new Pen(Theme.Grid))
            {
                for (double t = 0; t <= total + 0.001; t += step)
                {
                    float x = X(t);
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                    TextRenderer.DrawText(g, t.ToString("0") + " ms", Font, new Point((int)x - fh, plot.Bottom + 3), Theme.Dim);
                }
                for (int i = 0; i <= 4; i++)
                {
                    float y = Y(i / 4.0);
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                }
            }
            TextRenderer.DrawText(g, "100%", Font, new Rectangle(0, (int)Y(1) - fh / 2, plot.Left - 4, fh), Theme.Dim, TextFormatFlags.Right);
            TextRenderer.DrawText(g, "0%", Font, new Rectangle(0, (int)Y(0) - fh / 2, plot.Left - 4, fh), Theme.Dim, TextFormatFlags.Right);

            if (cutOn)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(60, Theme.Red)))
                    g.FillRectangle(b, X(0), plot.Top, X(cutE) - X(0), plot.Height);
                TextRenderer.DrawText(g, "gas cortado", Font, new Point((int)X(0) + 4, plot.Top + 2), Theme.Red);
            }
            if (cluOn)
            {
                PointF[] pts = { new PointF(X(0), Y(0)), new PointF(X(0), Y(cL)), new PointF(X(cE), Y(cL)), new PointF(X(cE), Y(0)) };
                using (SolidBrush b = new SolidBrush(Color.FromArgb(55, Theme.Blue))) g.FillPolygon(b, pts);
                using (Pen p = new Pen(Theme.Blue, 2.5f)) g.DrawLines(p, pts);
            }
            if (gasOn)
            {
                PointF[] pts = { new PointF(X(0), Y(0)), new PointF(X(gS), Y(0)), new PointF(X(gS), Y(gL)), new PointF(X(gE), Y(gL)), new PointF(X(gR), Y(0)), new PointF(X(total), Y(0)) };
                using (SolidBrush b = new SolidBrush(Color.FromArgb(55, Theme.Accent))) g.FillPolygon(b, pts);
                using (Pen p = new Pen(Theme.Accent, 2.5f)) g.DrawLines(p, pts);
            }
            using (Pen sp = new Pen(Theme.Text, 1.5f))
            {
                sp.DashStyle = DashStyle.Dash;
                float x = X(shiftAt);
                g.DrawLine(sp, x, plot.Top, x, plot.Bottom);
            }
            TextRenderer.DrawText(g, fwd ? "cambio (vJoy)" : "cambio", Font, new Point((int)X(shiftAt) + 4, plot.Bottom - fh - 2), Theme.Text);

            int lx = plot.Right - fh * 9;
            using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, lx, plot.Top + 3, fh - 4, fh - 4);
            TextRenderer.DrawText(g, "Gas", Font, new Point(lx + fh, plot.Top), Theme.Text);
            using (SolidBrush b = new SolidBrush(Theme.Blue)) g.FillRectangle(b, lx + fh * 4, plot.Top + 3, fh - 4, fh - 4);
            TextRenderer.DrawText(g, "Embrague", Font, new Point(lx + fh * 5, plot.Top), Theme.Text);

            string msg = null;
            if (down && !gasOn && !cluOn) msg = "El modo elegido no actúa al reducir";
            if (!down && !cluOn && !cutOn) msg = "El modo elegido no actúa al subir";
            if (msg != null)
                TextRenderer.DrawText(g, msg, Theme.F(10f, FontStyle.Bold), plot, Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    internal static class Dialogs
    {
        public static string Prompt(IWin32Window owner, string title, string text, string def)
        {
            using (Form f = new Form())
            {
                f.AutoScaleDimensions = new SizeF(96F, 96F);
                f.AutoScaleMode = AutoScaleMode.Dpi;
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.ClientSize = new Size(400, 136);
                f.BackColor = Theme.Bg;
                f.ForeColor = Theme.Text;
                f.Font = Theme.F(9.5f, FontStyle.Regular);
                Label l = new Label();
                l.Text = text;
                l.Location = new Point(16, 14);
                l.Size = new Size(368, 22);
                TextBox tb = new TextBox();
                tb.Text = def ?? "";
                tb.Location = new Point(16, 42);
                tb.Size = new Size(368, 26);
                tb.BackColor = Theme.Panel2;
                tb.ForeColor = Theme.Text;
                tb.BorderStyle = BorderStyle.FixedSingle;
                Button ok = new Button();
                ok.Text = "Aceptar";
                ok.DialogResult = DialogResult.OK;
                ok.Location = new Point(196, 88);
                ok.Size = new Size(90, 32);
                ok.FlatStyle = FlatStyle.Flat;
                ok.BackColor = Theme.Accent;
                ok.ForeColor = Color.Black;
                Button cancel = new Button();
                cancel.Text = "Cancelar";
                cancel.DialogResult = DialogResult.Cancel;
                cancel.Location = new Point(294, 88);
                cancel.Size = new Size(90, 32);
                cancel.FlatStyle = FlatStyle.Flat;
                cancel.BackColor = Theme.Panel2;
                cancel.ForeColor = Theme.Text;
                f.Controls.Add(l);
                f.Controls.Add(tb);
                f.Controls.Add(ok);
                f.Controls.Add(cancel);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? tb.Text.Trim() : null;
            }
        }
    }
}
