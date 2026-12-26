using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SimBlip
{
    internal sealed class MainForm : Form
    {
        static readonly int[] AxisIds = { 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37 };
        static readonly string[] AxisNames = { "X", "Y", "Z", "Rx", "Ry", "Rz", "Slider 1", "Slider 2" };
        const string VJoyUrl = "https://github.com/BrunnerInnovation/vJoy/releases";

        readonly Engine engine = new Engine();
        Settings cur = new Settings();
        string profile = "";
        bool loading, engineStarted, lastActiveShown, firstTick = true;
        int tickCount;

        Panel content;
        readonly List<Panel> pages = new List<Panel>();
        readonly List<Button> navs = new List<Button>();
        Label sideStatus;

        // Panel
        Button btnAssist;
        RadioButton rbBlip, rbClutch, rbBoth;
        ComboBox cbProfile;
        LevelBar barPThr, barOThr, barPClu, barOClu;
        Label lampUp, lampDown, lblCounts, lblVJoy, lblInputs, lblHint, lblPerf;
        // Golpe de gas
        SliderRow sBlipLevel, sBlipDur, sBlipDelay, sBlipRamp, sCluDownLevel, sCluDownMs;
        CheckBox chkCluDown;
        TimelinePreview prevDown;
        // Embrague
        SliderRow sCluUpLevel, sCluUpMs, sCutMs;
        CheckBox chkCut;
        TimelinePreview prevUp;
        // Controles
        Label lblDetect, valUp, valDown, valThr, valClu, valToggle;
        LevelBar barThrRaw, barThrCal, barCluRaw, barCluCal;
        SliderRow sDeadzone, sDebounce;
        ListBox lstDevices;
        TextBox helpBox;
        string[] lastDeviceLines = new string[0];
        // vJoy
        Label lblVJ2, lblCountdown;
        Button btnAssign;
        bool assignShown;
        NumericUpDown numVJoyId, numBtnUp, numBtnDown;
        ComboBox cbThrAxis, cbCluAxis;
        CheckBox chkForward, chkBeep, chkTray;
        SliderRow sShiftUpDelay, sShiftDownDelay, sPulse;

        readonly System.Windows.Forms.Timer uiTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer saveTimer = new System.Windows.Forms.Timer();
        NotifyIcon tray;

        // Detección
        int detectKind, detectStartTick, detectSeq;
        readonly Dictionary<HidDevice, double[]> detBase = new Dictionary<HidDevice, double[]>();
        readonly Dictionary<HidDevice, double[]> detMax = new Dictionary<HidDevice, double[]>();
        readonly Dictionary<HidDevice, double[]> detExt = new Dictionary<HidDevice, double[]>();

        public MainForm(int startPage)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "SimBlip " + Program.Version + " — Golpe de gas y embrague automáticos";
            ClientSize = new Size(980, 700);
            MinimumSize = new Size(820, 520);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.F(9.5f, FontStyle.Regular);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel side = new Panel();
            side.Dock = DockStyle.Left;
            side.Width = 200;
            side.BackColor = Theme.Side;
            content = new Panel();
            content.Dock = DockStyle.Fill;
            content.BackColor = Theme.Bg;
            Controls.Add(content);
            Controls.Add(side);

            BuildSidebar(side);
            BuildDashboard();
            BuildBlipPage();
            BuildClutchPage();
            BuildInputsPage();
            BuildVJoyPage();
            BuildHelpPage();
            ShowPage(startPage >= 0 && startPage < pages.Count ? startPage : 0);

            ResumeLayout(false);
            PerformLayout();

            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (Width > wa.Width || Height > wa.Height)
            {
                Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
                Location = wa.Location;
            }

            tray = new NotifyIcon();
            tray.Icon = Icon;
            tray.Text = "SimBlip";
            tray.Visible = false;
            tray.DoubleClick += delegate { RestoreFromTray(); };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Abrir SimBlip", null, delegate { RestoreFromTray(); });
            menu.Items.Add("Activar / pausar asistencia", null, delegate { engine.ToggledOn = !engine.ToggledOn; });
            menu.Items.Add("Salir", null, delegate { Close(); });
            tray.ContextMenuStrip = menu;

            saveTimer.Interval = 700;
            saveTimer.Tick += delegate { FlushSave(); };

            LoadInitialProfile();
            engine.Start(cur);
            engineStarted = true;

            uiTimer.Interval = 33;
            uiTimer.Tick += OnUiTick;
            uiTimer.Start();
        }

        // ===================== Construcción de la interfaz =====================

        static Label Lbl(Control parent, string text, int x, int y, int w, int h, float size, Color color, bool bold)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.Size = new Size(w, h);
            l.Font = Theme.F(size, bold ? FontStyle.Bold : FontStyle.Regular);
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            parent.Controls.Add(l);
            return l;
        }

        static Button Btn(Control parent, string text, int x, int y, int w, int h, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Theme.Border;
            b.FlatAppearance.MouseOverBackColor = Theme.Hover;
            b.BackColor = Theme.Panel2;
            b.ForeColor = Theme.Text;
            b.Font = Theme.F(9f, FontStyle.Regular);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            if (click != null) b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        CheckBox Chk(Control parent, string text, int x, int y, int w)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.Location = new Point(x, y);
            c.Size = new Size(w, 26);
            c.ForeColor = Theme.Text;
            c.Font = Theme.F(9.5f, FontStyle.Regular);
            c.Cursor = Cursors.Hand;
            c.CheckedChanged += OnChanged;
            parent.Controls.Add(c);
            return c;
        }

        NumericUpDown Num(Control parent, int x, int y, int min, int max)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Location = new Point(x, y);
            n.Size = new Size(64, 24);
            n.BackColor = Theme.Panel2;
            n.ForeColor = Theme.Text;
            n.BorderStyle = BorderStyle.FixedSingle;
            n.TextAlign = HorizontalAlignment.Right;
            n.ValueChanged += OnChanged;
            parent.Controls.Add(n);
            return n;
        }

        ComboBox AxisCombo(Control parent, int x, int y)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Theme.Panel2;
            c.ForeColor = Theme.Text;
            c.Location = new Point(x, y);
            c.Size = new Size(96, 26);
            c.Items.AddRange(AxisNames);
            c.SelectedIndexChanged += OnChanged;
            DarkCombo(c);
            parent.Controls.Add(c);
            return c;
        }

        static void DarkCombo(ComboBox c)
        {
            c.FlatStyle = FlatStyle.Standard;
            c.DrawMode = DrawMode.OwnerDrawFixed;
            c.DrawItem += delegate(object s, DrawItemEventArgs e)
            {
                bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                using (SolidBrush b = new SolidBrush(sel ? Theme.Accent : Theme.Panel2)) e.Graphics.FillRectangle(b, e.Bounds);
                if (e.Index < 0 || e.Index >= c.Items.Count) return;
                Rectangle r = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, Convert.ToString(c.Items[e.Index]), c.Font, r, sel ? Color.Black : Theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
            c.HandleCreated += delegate { try { Native.SetWindowTheme(c.Handle, "DarkMode_CFD", null); } catch { } };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1;
                if (Native.DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) Native.DwmSetWindowAttribute(Handle, 19, ref on, 4);
            }
            catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ActiveControl = null;
            try
            {
                foreach (Panel p in pages) Native.SetWindowTheme(p.Handle, "DarkMode_Explorer", null);
                Native.SetWindowTheme(lstDevices.Handle, "DarkMode_Explorer", null);
                if (helpBox != null) Native.SetWindowTheme(helpBox.Handle, "DarkMode_Explorer", null);
            }
            catch { }
        }

        SliderRow Slider(Control parent, string text, string unit, int min, int max, int y)
        {
            SliderRow r = new SliderRow(parent, text, unit, min, max, y);
            r.Changed += OnChanged;
            return r;
        }

        LevelBar Bar(Control parent, string caption, int x, int y, int w, Color color)
        {
            LevelBar b = new LevelBar();
            b.Caption = caption;
            b.BarColor = color;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 24);
            parent.Controls.Add(b);
            return b;
        }

        Panel NewPage(string title, string subtitle)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.AutoScroll = true;
            p.BackColor = Theme.Bg;
            p.Visible = false;
            Label t = Lbl(p, title, 24, 14, 320, 36, 16f, Theme.Text, true);
            t.SendToBack();
            if (subtitle != null) Lbl(p, subtitle, 26, 50, 710, 22, 9.5f, Theme.Dim, false);
            content.Controls.Add(p);
            pages.Add(p);
            return p;
        }

        static Panel Card(Control page, string title, int y, int h)
        {
            Panel c = new Panel();
            c.Location = new Point(24, y);
            c.Size = new Size(710, h);
            c.BackColor = Theme.Card;
            Lbl(c, title, 16, 10, 670, 24, 10.5f, Theme.Accent, true);
            page.Controls.Add(c);
            return c;
        }

        static void Spacer(Control page, int y)
        {
            Panel s = new Panel();
            s.Location = new Point(0, y);
            s.Size = new Size(1, 24);
            s.BackColor = Theme.Bg;
            page.Controls.Add(s);
        }

        void BuildSidebar(Panel side)
        {
            Lbl(side, "SimBlip", 18, 16, 170, 42, 21f, Theme.Accent, true);
            Lbl(side, "Golpe de gas · Embrague", 21, 58, 176, 20, 8.5f, Theme.Dim, false);
            string[] names = { "Panel", "Golpe de gas", "Embrague", "Controles", "vJoy y juego", "Ayuda" };
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                Button b = new Button();
                b.Text = "    " + names[i];
                b.TextAlign = ContentAlignment.MiddleLeft;
                b.Location = new Point(0, 100 + i * 46);
                b.Size = new Size(200, 46);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = Theme.Hover;
                b.BackColor = Theme.Side;
                b.ForeColor = Theme.Text;
                b.Font = Theme.F(10.5f, FontStyle.Regular);
                b.Cursor = Cursors.Hand;
                b.Click += delegate { ShowPage(idx); };
                side.Controls.Add(b);
                navs.Add(b);
            }
            Label ver = new Label();
            ver.Text = "v" + Program.Version;
            ver.Dock = DockStyle.Bottom;
            ver.Height = 26;
            ver.Padding = new Padding(20, 0, 0, 6);
            ver.ForeColor = Theme.Dim;
            ver.Font = Theme.F(8.5f, FontStyle.Regular);
            side.Controls.Add(ver);
            sideStatus = new Label();
            sideStatus.Text = "● ACTIVO";
            sideStatus.Dock = DockStyle.Bottom;
            sideStatus.Height = 34;
            sideStatus.Padding = new Padding(18, 0, 0, 0);
            sideStatus.TextAlign = ContentAlignment.MiddleLeft;
            sideStatus.ForeColor = Theme.Green;
            sideStatus.Font = Theme.F(11f, FontStyle.Bold);
            side.Controls.Add(sideStatus);
        }

        void ShowPage(int idx)
        {
            for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == idx;
            for (int i = 0; i < navs.Count; i++)
            {
                bool sel = i == idx;
                navs[i].BackColor = sel ? Theme.Card : Theme.Side;
                navs[i].ForeColor = sel ? Theme.Accent : Theme.Text;
                navs[i].Font = Theme.F(10.5f, sel ? FontStyle.Bold : FontStyle.Regular);
            }
        }

        RadioButton ModeButton(Panel card, string text, int x)
        {
            RadioButton r = new RadioButton();
            r.Appearance = Appearance.Button;
            r.FlatStyle = FlatStyle.Flat;
            r.TextAlign = ContentAlignment.MiddleCenter;
            r.Text = text;
            r.Location = new Point(x, 42);
            r.Size = new Size(218, 58);
            r.Font = Theme.F(10f, FontStyle.Bold);
            r.BackColor = Theme.Panel2;
            r.ForeColor = Theme.Text;
            r.FlatAppearance.BorderColor = Theme.Border;
            r.FlatAppearance.CheckedBackColor = Theme.Accent;
            r.Cursor = Cursors.Hand;
            r.CheckedChanged += delegate
            {
                r.ForeColor = r.Checked ? Color.Black : Theme.Text;
                if (r.Checked) OnChanged(r, EventArgs.Empty);
            };
            card.Controls.Add(r);
            return r;
        }

        void BuildDashboard()
        {
            Panel p = NewPage("Panel", null);
            Lbl(p, "Perfil", 352, 22, 52, 22, 9.5f, Theme.Dim, false);
            cbProfile = new ComboBox();
            cbProfile.DropDownStyle = ComboBoxStyle.DropDownList;
            cbProfile.FlatStyle = FlatStyle.Flat;
            cbProfile.BackColor = Theme.Panel2;
            cbProfile.ForeColor = Theme.Text;
            cbProfile.Location = new Point(404, 19);
            cbProfile.Size = new Size(170, 26);
            cbProfile.SelectedIndexChanged += OnProfileSelected;
            DarkCombo(cbProfile);
            p.Controls.Add(cbProfile);
            Btn(p, "Nuevo…", 580, 18, 76, 28, OnNewProfile);
            Btn(p, "Borrar", 660, 18, 74, 28, OnDeleteProfile);

            Panel c1 = Card(p, "Estado", 62, 130);
            btnAssist = Btn(c1, "ASISTENCIA ACTIVADA", 16, 44, 300, 70, delegate { engine.ToggledOn = !engine.ToggledOn; });
            btnAssist.Font = Theme.F(13f, FontStyle.Bold);
            btnAssist.FlatAppearance.BorderSize = 0;
            lblVJoy = Lbl(c1, "vJoy: …", 334, 44, 362, 22, 9.5f, Theme.Text, false);
            lblVJoy.AutoEllipsis = true;
            lblInputs = Lbl(c1, "", 334, 68, 362, 22, 9.5f, Theme.Text, false);
            lblInputs.AutoEllipsis = true;
            lblHint = Lbl(c1, "", 334, 92, 362, 22, 9f, Theme.Yellow, false);
            lblHint.AutoEllipsis = true;

            Panel c2 = Card(p, "Modo", 206, 116);
            rbBlip = ModeButton(c2, "GOLPE DE GAS\nal reducir", 16);
            rbClutch = ModeButton(c2, "EMBRAGUE\nal subir", 246);
            rbBoth = ModeButton(c2, "AMBOS\ngas + embrague", 476);

            Panel c3 = Card(p, "Monitor en vivo", 336, 214);
            barPThr = Bar(c3, "Acelerador (pedal)", 16, 44, 460, Theme.AccentDim);
            barOThr = Bar(c3, "Acelerador → juego", 16, 74, 460, Theme.Accent);
            barPClu = Bar(c3, "Embrague (pedal)", 16, 114, 460, Theme.BlueDim);
            barOClu = Bar(c3, "Embrague → juego", 16, 144, 460, Theme.Blue);
            lampUp = Lbl(c3, "▲  SUBIR", 494, 44, 200, 44, 11f, Theme.Dim, true);
            lampUp.TextAlign = ContentAlignment.MiddleCenter;
            lampUp.BackColor = Theme.Panel2;
            lampDown = Lbl(c3, "▼  BAJAR", 494, 96, 200, 44, 11f, Theme.Dim, true);
            lampDown.TextAlign = ContentAlignment.MiddleCenter;
            lampDown.BackColor = Theme.Panel2;
            lblCounts = Lbl(c3, "", 494, 146, 200, 22, 9.5f, Theme.Dim, false);
            lblCounts.TextAlign = ContentAlignment.MiddleCenter;
            lblPerf = Lbl(c3, "", 16, 180, 680, 22, 9f, Theme.Dim, false);
            lblPerf.AutoEllipsis = true;
            Spacer(p, 556);
        }

        void BuildBlipPage()
        {
            Panel p = NewPage("Golpe de gas al reducir", "Al pulsar la leva de bajar, el acelerador sube al instante para igualar vueltas.");
            Panel c = Card(p, "Golpe de gas", 84, 210);
            sBlipLevel = Slider(c, "Intensidad", "%", 5, 100, 42);
            sBlipDur = Slider(c, "Duración", "ms", 10, 400, 82);
            sBlipDelay = Slider(c, "Retardo", "ms", 0, 100, 122);
            sBlipRamp = Slider(c, "Bajada suave", "ms", 0, 100, 162);
            Panel c2 = Card(p, "Embrague al reducir (opcional)", 308, 152);
            chkCluDown = Chk(c2, "Pisar también el embrague al reducir (caja en H o coches sin auto-embrague)", 16, 40, 680);
            sCluDownLevel = Slider(c2, "Profundidad", "%", 10, 100, 72);
            sCluDownMs = Slider(c2, "Duración", "ms", 10, 400, 110);
            Panel c3 = Card(p, "Vista previa: lo que recibe el juego al reducir", 474, 190);
            prevDown = new TimelinePreview(true, GetCur);
            prevDown.Location = new Point(16, 40);
            prevDown.Size = new Size(678, 136);
            c3.Controls.Add(prevDown);
            Spacer(p, 670);
        }

        void BuildClutchPage()
        {
            Panel p = NewPage("Embrague al subir", "Al pulsar la leva de subir, el embrague se pisa al instante durante el cambio.");
            Panel c = Card(p, "Embrague automático", 84, 132);
            sCluUpLevel = Slider(c, "Profundidad", "%", 10, 100, 42);
            sCluUpMs = Slider(c, "Duración", "ms", 10, 400, 82);
            Panel c2 = Card(p, "Corte de gas al subir (opcional)", 230, 116);
            chkCut = Chk(c2, "Cortar el gas durante el cambio (como un «flat shift»)", 16, 40, 680);
            sCutMs = Slider(c2, "Duración del corte", "ms", 5, 300, 72);
            Panel c3 = Card(p, "Vista previa: lo que recibe el juego al subir", 360, 190);
            prevUp = new TimelinePreview(false, GetCur);
            prevUp.Location = new Point(16, 40);
            prevUp.Size = new Size(678, 136);
            c3.Controls.Add(prevUp);
            Spacer(p, 556);
        }

        Label BindRow(Panel card, string caption, int y, int kind)
        {
            Lbl(card, caption, 16, y + 4, 130, 22, 9.5f, Theme.Text, true);
            Label v = Lbl(card, "Sin asignar", 150, y + 4, 330, 22, 9.5f, Theme.Dim, false);
            v.AutoEllipsis = true;
            Btn(card, "Detectar", 490, y, 100, 30, delegate { StartDetect(kind); });
            Btn(card, "Quitar", 598, y, 96, 30, delegate { ClearBinding(kind); });
            return v;
        }

        void BuildInputsPage()
        {
            Panel p = NewPage("Controles", "Asigna tus levas y pedales: pulsa «Detectar» y después mueve el control.");
            lblDetect = Lbl(p, "", 24, 76, 710, 26, 10.5f, Theme.Yellow, true);
            Panel c1 = Card(p, "Levas de cambio", 106, 122);
            valUp = BindRow(c1, "Subir marcha", 42, 1);
            valDown = BindRow(c1, "Bajar marcha", 80, 2);

            Panel c2 = Card(p, "Pedales", 242, 244);
            valThr = BindRow(c2, "Acelerador", 42, 4);
            barThrRaw = Bar(c2, "Señal", 150, 78, 260, Theme.AccentDim);
            barThrCal = Bar(c2, "Calibrado", 418, 78, 276, Theme.Accent);
            Btn(c2, "Fijar reposo", 150, 108, 124, 28, delegate { SetCal(true, true); });
            Btn(c2, "Fijar a fondo", 282, 108, 124, 28, delegate { SetCal(true, false); });
            valClu = BindRow(c2, "Embrague", 150, 5);
            barCluRaw = Bar(c2, "Señal", 150, 186, 260, Theme.BlueDim);
            barCluCal = Bar(c2, "Calibrado", 418, 186, 276, Theme.Blue);
            Btn(c2, "Fijar reposo", 150, 214, 124, 28, delegate { SetCal(false, true); });
            Btn(c2, "Fijar a fondo", 282, 214, 124, 28, delegate { SetCal(false, false); });

            Panel c3 = Card(p, "Otros", 500, 170);
            valToggle = BindRow(c3, "Botón ON/OFF", 42, 3);
            sDeadzone = Slider(c3, "Zona muerta pedales", "%", 0, 15, 84);
            sDebounce = Slider(c3, "Anti-rebote levas", "ms", 0, 100, 124);

            Panel c4 = Card(p, "Dispositivos detectados", 684, 172);
            lstDevices = new ListBox();
            lstDevices.Location = new Point(16, 40);
            lstDevices.Size = new Size(678, 118);
            lstDevices.BackColor = Theme.Panel2;
            lstDevices.ForeColor = Theme.Text;
            lstDevices.BorderStyle = BorderStyle.None;
            lstDevices.IntegralHeight = false;
            lstDevices.Font = Theme.F(9f, FontStyle.Regular);
            c4.Controls.Add(lstDevices);
            Spacer(p, 870);
        }

        void BuildVJoyPage()
        {
            Panel p = NewPage("vJoy y juego", "El juego recibe el acelerador y el embrague desde un mando virtual vJoy.");
            Panel c1 = Card(p, "Salida vJoy", 84, 176);
            lblVJ2 = Lbl(c1, "", 16, 40, 680, 44, 10f, Theme.Text, true);
            Lbl(c1, "Dispositivo vJoy", 16, 94, 130, 22, 9.5f, Theme.Text, false);
            numVJoyId = Num(c1, 146, 92, 1, 16);
            Lbl(c1, "Eje acelerador", 236, 94, 110, 22, 9.5f, Theme.Text, false);
            cbThrAxis = AxisCombo(c1, 346, 91);
            Lbl(c1, "Eje embrague", 466, 94, 110, 22, 9.5f, Theme.Text, false);
            cbCluAxis = AxisCombo(c1, 576, 91);
            Btn(c1, "Descargar vJoy (web)", 16, 132, 190, 30, delegate { OpenUrl(VJoyUrl); });
            Btn(c1, "Reintentar conexión", 214, 132, 170, 30, delegate { engine.RetryVJoy(); });
            Btn(c1, "Abrir «Dispositivos de juego»", 392, 132, 230, 30, delegate { OpenUrl("joy.cpl"); });

            Panel c2 = Card(p, "Asignar en el juego (calibración)", 274, 236);
            Lbl(c2, "Al calibrar NO pises los pedales: si los pisas, el juego se queda con tu pedal y no con vJoy. Usa el modo asignación: en el asistente del juego, la leva SUBIR mueve el acelerador de vJoy y la leva BAJAR el embrague.", 16, 38, 680, 40, 9f, Theme.Dim, false);
            btnAssign = Btn(c2, "ACTIVAR MODO ASIGNACIÓN CON LAS LEVAS (3 min)", 16, 84, 678, 40, delegate { ToggleAssignMode(); });
            btnAssign.Font = Theme.F(10.5f, FontStyle.Bold);
            btnAssign.BackColor = Theme.Accent;
            btnAssign.ForeColor = Color.Black;
            btnAssign.FlatAppearance.BorderSize = 0;
            Lbl(c2, "O con el ratón (5 s de margen para volver al juego):", 16, 134, 680, 20, 9f, Theme.Dim, false);
            Btn(c2, "Mover acelerador", 16, 158, 164, 32, delegate { StartTest(1); });
            Btn(c2, "Mover embrague", 188, 158, 164, 32, delegate { StartTest(2); });
            Btn(c2, "Pulsar SUBIR (vJoy)", 360, 158, 164, 32, delegate { StartTest(3); });
            Btn(c2, "Pulsar BAJAR (vJoy)", 532, 158, 162, 32, delegate { StartTest(4); });
            lblCountdown = Lbl(c2, "", 16, 198, 680, 30, 9.5f, Theme.Yellow, true);

            Panel c3 = Card(p, "Cambios sincronizados por vJoy (opcional)", 524, 272);
            chkForward = Chk(c3, "Reenviar los cambios por vJoy: el embrague o el gas llegan SIEMPRE antes que el cambio", 16, 40, 680);
            Lbl(c3, "En el juego asigna Subir/Bajar marcha a estos botones de vJoy y QUITA tus levas físicas de esas funciones (si no, cambiarás dos marchas).", 16, 68, 680, 40, 9f, Theme.Dim, false);
            Lbl(c3, "Botón vJoy SUBIR", 16, 116, 130, 22, 9.5f, Theme.Text, false);
            numBtnUp = Num(c3, 146, 114, 1, 128);
            Lbl(c3, "Botón vJoy BAJAR", 236, 116, 130, 22, 9.5f, Theme.Text, false);
            numBtnDown = Num(c3, 366, 114, 1, 128);
            sShiftUpDelay = Slider(c3, "Retardo cambio al subir", "ms", 0, 60, 152);
            sShiftDownDelay = Slider(c3, "Retardo cambio al reducir", "ms", 0, 60, 190);
            sPulse = Slider(c3, "Duración de la pulsación", "ms", 10, 200, 228);

            Panel c4 = Card(p, "General", 810, 100);
            chkBeep = Chk(c4, "Pitido al activar/pausar con el botón del volante", 16, 40, 680);
            chkTray = Chk(c4, "Al minimizar, ocultar junto al reloj (bandeja del sistema)", 16, 66, 680);
            Spacer(p, 922);
        }

        void BuildHelpPage()
        {
            Panel p = NewPage("Ayuda", null);
            TextBox tb = new TextBox();
            helpBox = tb;
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = Theme.Card;
            tb.ForeColor = Theme.Text;
            tb.Font = Theme.F(10f, FontStyle.Regular);
            tb.Location = new Point(24, 60);
            tb.Size = new Size(710, 560);
            tb.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Bottom;
            tb.Text = HelpText.Text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            tb.Select(0, 0);
            p.Controls.Add(tb);
        }

        static void OpenUrl(string target)
        {
            try { Process.Start(target); }
            catch (Exception ex) { MessageBox.Show("No se pudo abrir: " + target + "\n" + ex.Message, "SimBlip"); }
        }

        Settings GetCur() { return cur; }

        // ===================== Ajustes <-> controles =====================

        void WriteControls()
        {
            loading = true;
            try
            {
                rbBlip.Checked = cur.Mode == 1;
                rbClutch.Checked = cur.Mode == 2;
                rbBoth.Checked = cur.Mode == 3;
                sBlipLevel.Value = cur.BlipLevel;
                sBlipDur.Value = cur.BlipDurationMs;
                sBlipDelay.Value = cur.BlipDelayMs;
                sBlipRamp.Value = cur.BlipRampMs;
                chkCluDown.Checked = cur.ClutchOnDownshift;
                sCluDownLevel.Value = cur.ClutchDownLevel;
                sCluDownMs.Value = cur.ClutchDownMs;
                sCluUpLevel.Value = cur.ClutchUpLevel;
                sCluUpMs.Value = cur.ClutchUpMs;
                chkCut.Checked = cur.CutOnUpshift;
                sCutMs.Value = cur.CutMs;
                sDeadzone.Value = cur.DeadzonePct;
                sDebounce.Value = cur.DebounceMs;
                numVJoyId.Value = cur.VJoyId;
                cbThrAxis.SelectedIndex = Math.Max(0, Array.IndexOf(AxisIds, cur.VJoyThrottleAxis));
                cbCluAxis.SelectedIndex = Math.Max(0, Array.IndexOf(AxisIds, cur.VJoyClutchAxis));
                chkForward.Checked = cur.ForwardShifts;
                numBtnUp.Value = cur.VJoyBtnUp;
                numBtnDown.Value = cur.VJoyBtnDown;
                sShiftUpDelay.Value = cur.ShiftUpDelayMs;
                sShiftDownDelay.Value = cur.ShiftDownDelayMs;
                sPulse.Value = cur.ShiftPulseMs;
                chkBeep.Checked = cur.Beep;
                chkTray.Checked = cur.MinimizeToTray;
            }
            finally
            {
                loading = false;
            }
            UpdateEnables();
            RefreshBindingLabels();
            prevDown.Invalidate();
            prevUp.Invalidate();
        }

        void ReadControls()
        {
            cur.Mode = rbBlip.Checked ? 1 : (rbClutch.Checked ? 2 : 3);
            cur.BlipLevel = sBlipLevel.Value;
            cur.BlipDurationMs = sBlipDur.Value;
            cur.BlipDelayMs = sBlipDelay.Value;
            cur.BlipRampMs = sBlipRamp.Value;
            cur.ClutchOnDownshift = chkCluDown.Checked;
            cur.ClutchDownLevel = sCluDownLevel.Value;
            cur.ClutchDownMs = sCluDownMs.Value;
            cur.ClutchUpLevel = sCluUpLevel.Value;
            cur.ClutchUpMs = sCluUpMs.Value;
            cur.CutOnUpshift = chkCut.Checked;
            cur.CutMs = sCutMs.Value;
            cur.DeadzonePct = sDeadzone.Value;
            cur.DebounceMs = sDebounce.Value;
            cur.VJoyId = (int)numVJoyId.Value;
            cur.VJoyThrottleAxis = AxisIds[Math.Max(0, cbThrAxis.SelectedIndex)];
            cur.VJoyClutchAxis = AxisIds[Math.Max(0, cbCluAxis.SelectedIndex)];
            cur.ForwardShifts = chkForward.Checked;
            cur.VJoyBtnUp = (int)numBtnUp.Value;
            cur.VJoyBtnDown = (int)numBtnDown.Value;
            cur.ShiftUpDelayMs = sShiftUpDelay.Value;
            cur.ShiftDownDelayMs = sShiftDownDelay.Value;
            cur.ShiftPulseMs = sPulse.Value;
            cur.Beep = chkBeep.Checked;
            cur.MinimizeToTray = chkTray.Checked;
        }

        void UpdateEnables()
        {
            sCluDownLevel.Enabled = chkCluDown.Checked;
            sCluDownMs.Enabled = chkCluDown.Checked;
            sCutMs.Enabled = chkCut.Checked;
            bool f = chkForward.Checked;
            sShiftUpDelay.Enabled = f;
            sShiftDownDelay.Enabled = f;
            sPulse.Enabled = f;
            numBtnUp.Enabled = f;
            numBtnDown.Enabled = f;
        }

        void OnChanged(object sender, EventArgs e)
        {
            if (loading) return;
            ReadControls();
            Commit();
            UpdateEnables();
        }

        /// <summary>Envía los ajustes al motor (efecto inmediato) y los guarda en el perfil.</summary>
        void Commit()
        {
            cur.Clamp();
            if (engineStarted) engine.Apply(cur);
            prevDown.Invalidate();
            prevUp.Invalidate();
            saveTimer.Stop();
            saveTimer.Start();
        }

        // ===================== Perfiles =====================

        void LoadInitialProfile()
        {
            Profiles.EnsureDefault();
            List<string> list = Profiles.List();
            string last = Profiles.LastName;
            if (!Profiles.Exists(last)) last = list.Count > 0 ? list[0] : "Assetto Corsa";
            RefreshProfileList(last);
            LoadProfile(last);
        }

        void RefreshProfileList(string select)
        {
            loading = true;
            try
            {
                cbProfile.Items.Clear();
                foreach (string n in Profiles.List()) cbProfile.Items.Add(n);
                if (!cbProfile.Items.Contains(select)) cbProfile.Items.Add(select);
                cbProfile.SelectedItem = select;
            }
            finally
            {
                loading = false;
            }
        }

        void LoadProfile(string name)
        {
            profile = name;
            cur = Profiles.Load(name);
            cur.Clamp();
            Profiles.LastName = name;
            WriteControls();
            if (engineStarted) engine.Apply(cur);
        }

        void FlushSave()
        {
            saveTimer.Stop();
            if (string.IsNullOrEmpty(profile)) return;
            try { Profiles.Save(profile, cur); }
            catch (Exception ex) { Log.Write("No se pudo guardar el perfil: " + ex.Message); }
        }

        void OnProfileSelected(object sender, EventArgs e)
        {
            if (loading) return;
            string name = cbProfile.SelectedItem as string;
            if (string.IsNullOrEmpty(name) || name == profile) return;
            FlushSave();
            LoadProfile(name);
        }

        void OnNewProfile(object sender, EventArgs e)
        {
            string name = Dialogs.Prompt(this, "Nuevo perfil", "Nombre (p. ej. ACC, iRacing, Ferrari 488). Copia los ajustes actuales:", profile + " 2");
            name = Profiles.Sanitize(name);
            if (string.IsNullOrEmpty(name)) return;
            if (Profiles.Exists(name) && MessageBox.Show(this, "Ya existe el perfil «" + name + "». ¿Sobrescribirlo?", "SimBlip",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            FlushSave();
            profile = name;
            try { Profiles.Save(name, cur); } catch (Exception ex) { MessageBox.Show(this, "No se pudo guardar: " + ex.Message, "SimBlip"); return; }
            Profiles.LastName = name;
            RefreshProfileList(name);
        }

        void OnDeleteProfile(object sender, EventArgs e)
        {
            List<string> list = Profiles.List();
            if (list.Count <= 1)
            {
                MessageBox.Show(this, "No puedes borrar el único perfil.", "SimBlip", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "¿Borrar el perfil «" + profile + "»? No se puede deshacer.", "SimBlip",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            saveTimer.Stop();
            Profiles.Delete(profile);
            list = Profiles.List();
            string next = list.Count > 0 ? list[0] : "Assetto Corsa";
            RefreshProfileList(next);
            LoadProfile(next);
        }

        // ===================== Asignación de controles =====================

        HidDevice FindDev(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            foreach (HidDevice d in engine.Devices)
                if (d.Connected && !d.IsVJoy && d.Key == key) return d;
            return null;
        }

        void StartDetect(int kind)
        {
            detectKind = kind;
            detectStartTick = Environment.TickCount;
            detectSeq = engine.LastBtnSeq;
            detBase.Clear();
            detMax.Clear();
            detExt.Clear();
            if (kind >= 4)
                foreach (HidDevice d in engine.Devices)
                    if (!d.IsVJoy && d.Connected) SnapshotBase(d);
            lblDetect.ForeColor = Theme.Yellow;
            lblDetect.Text = kind <= 3 ? "Pulsa ahora la leva o el botón…" : "Pisa el pedal A FONDO y suéltalo…";
        }

        void SnapshotBase(HidDevice d)
        {
            double[] b = (double[])d.AxisValues.Clone();
            detBase[d] = b;
            detMax[d] = new double[b.Length];
            detExt[d] = (double[])b.Clone();
        }

        void PollDetect()
        {
            if (detectKind == 0) return;
            if (Environment.TickCount - detectStartTick > 15000)
            {
                detectKind = 0;
                lblDetect.ForeColor = Theme.Red;
                lblDetect.Text = "No se detectó nada. Vuelve a pulsar «Detectar».";
                return;
            }
            if (detectKind <= 3)
            {
                int seq = engine.LastBtnSeq;
                if (seq != detectSeq)
                {
                    HidDevice d = engine.LastBtnDev;
                    int u = engine.LastBtnUsage;
                    detectSeq = seq;
                    if (d != null && !d.IsVJoy)
                    {
                        AssignButton(detectKind, d, u);
                        detectKind = 0;
                    }
                }
                return;
            }
            HidDevice best = null;
            int bestAx = -1;
            double bestDev = 0;
            foreach (HidDevice d in engine.Devices)
            {
                if (d.IsVJoy || !d.Connected) continue;
                if (!detBase.ContainsKey(d)) { SnapshotBase(d); continue; }
                double[] b = detBase[d], mx = detMax[d], ex = detExt[d], v = d.AxisValues;
                for (int i = 0; i < v.Length && i < b.Length; i++)
                {
                    double dv = Math.Abs(v[i] - b[i]);
                    if (dv > mx[i]) { mx[i] = dv; ex[i] = v[i]; }
                    if (mx[i] > bestDev) { bestDev = mx[i]; best = d; bestAx = i; }
                }
            }
            if (best != null && bestDev > 0.4)
            {
                double now = best.AxisValues[bestAx];
                double b0 = detBase[best][bestAx];
                if (Math.Abs(now - b0) < 0.06)
                {
                    AssignAxis(detectKind, best, bestAx, b0, detExt[best][bestAx]);
                    detectKind = 0;
                }
                else
                {
                    lblDetect.Text = string.Format("Detectado {0} · eje {1}. Ahora suelta el pedal…", best.Name, best.Axes[bestAx].Name);
                }
            }
        }

        void AssignButton(int kind, HidDevice d, int usage)
        {
            if (kind == 1) { cur.UpDev = d.Key; cur.UpDevName = d.Name; cur.UpBtn = usage; }
            else if (kind == 2) { cur.DownDev = d.Key; cur.DownDevName = d.Name; cur.DownBtn = usage; }
            else if (kind == 3) { cur.ToggleDev = d.Key; cur.ToggleDevName = d.Name; cur.ToggleBtn = usage; }
            string warn = "";
            if (kind != 1 && cur.UpBtn == usage && cur.UpDev == d.Key) warn = "  (¡es el mismo botón que «Subir marcha»!)";
            if (kind != 2 && cur.DownBtn == usage && cur.DownDev == d.Key) warn = "  (¡es el mismo botón que «Bajar marcha»!)";
            lblDetect.ForeColor = warn.Length > 0 ? Theme.Red : Theme.Green;
            lblDetect.Text = string.Format("✔ Asignado: {0} · botón {1}{2}", d.Name, usage, warn);
            Commit();
            RefreshBindingLabels();
        }

        void AssignAxis(int kind, HidDevice d, int ax, double rest, double full)
        {
            AxisInfo a = d.Axes[ax];
            if (kind == 4)
            {
                cur.ThrDev = d.Key; cur.ThrDevName = d.Name; cur.ThrAxis = a.Key; cur.ThrAxisName = a.Name;
                cur.ThrRest = rest; cur.ThrFull = full;
            }
            else
            {
                cur.CluDev = d.Key; cur.CluDevName = d.Name; cur.CluAxis = a.Key; cur.CluAxisName = a.Name;
                cur.CluRest = rest; cur.CluFull = full;
            }
            lblDetect.ForeColor = Theme.Green;
            lblDetect.Text = string.Format("✔ Asignado y calibrado: {0} · eje {1}", d.Name, a.Name);
            Commit();
            RefreshBindingLabels();
        }

        void ClearBinding(int kind)
        {
            if (detectKind == kind) detectKind = 0;
            switch (kind)
            {
                case 1: cur.UpDev = ""; cur.UpDevName = ""; cur.UpBtn = 0; break;
                case 2: cur.DownDev = ""; cur.DownDevName = ""; cur.DownBtn = 0; break;
                case 3: cur.ToggleDev = ""; cur.ToggleDevName = ""; cur.ToggleBtn = 0; break;
                case 4: cur.ThrDev = ""; cur.ThrDevName = ""; cur.ThrAxis = ""; cur.ThrAxisName = ""; cur.ThrRest = 0; cur.ThrFull = 1; break;
                case 5: cur.CluDev = ""; cur.CluDevName = ""; cur.CluAxis = ""; cur.CluAxisName = ""; cur.CluRest = 0; cur.CluFull = 1; break;
            }
            lblDetect.Text = "";
            Commit();
            RefreshBindingLabels();
        }

        void SetCal(bool throttle, bool rest)
        {
            HidDevice d = FindDev(throttle ? cur.ThrDev : cur.CluDev);
            int ax = d != null ? d.IndexOfAxis(throttle ? cur.ThrAxis : cur.CluAxis) : -1;
            if (ax < 0)
            {
                lblDetect.ForeColor = Theme.Red;
                lblDetect.Text = "Primero asigna el pedal con «Detectar».";
                return;
            }
            double v = d.AxisValues[ax];
            if (throttle) { if (rest) cur.ThrRest = v; else cur.ThrFull = v; }
            else { if (rest) cur.CluRest = v; else cur.CluFull = v; }
            lblDetect.ForeColor = Theme.Green;
            lblDetect.Text = string.Format(CultureInfo.CurrentCulture, "✔ {0}: {1} fijado en {2:0.0} % de la señal",
                throttle ? "Acelerador" : "Embrague", rest ? "reposo" : "a fondo", v * 100);
            Commit();
        }

        void SetBindLabel(Label l, string devKey, string devName, string detail, bool assigned)
        {
            if (!assigned)
            {
                l.Text = "Sin asignar";
                l.ForeColor = Theme.Dim;
                return;
            }
            HidDevice d = FindDev(devKey);
            string name = d != null ? d.Name : (string.IsNullOrEmpty(devName) ? devKey : devName);
            l.Text = name + " · " + detail + (d == null ? "  (desconectado)" : "");
            l.ForeColor = d != null ? Theme.Text : Theme.Red;
        }

        void RefreshBindingLabels()
        {
            SetBindLabel(valUp, cur.UpDev, cur.UpDevName, "botón " + cur.UpBtn, cur.UpBtn > 0 && cur.UpDev.Length > 0);
            SetBindLabel(valDown, cur.DownDev, cur.DownDevName, "botón " + cur.DownBtn, cur.DownBtn > 0 && cur.DownDev.Length > 0);
            SetBindLabel(valToggle, cur.ToggleDev, cur.ToggleDevName, "botón " + cur.ToggleBtn, cur.ToggleBtn > 0 && cur.ToggleDev.Length > 0);
            SetBindLabel(valThr, cur.ThrDev, cur.ThrDevName, "eje " + cur.ThrAxisName, cur.ThrDev.Length > 0 && cur.ThrAxis.Length > 0);
            SetBindLabel(valClu, cur.CluDev, cur.CluDevName, "eje " + cur.CluAxisName, cur.CluDev.Length > 0 && cur.CluAxis.Length > 0);
        }

        void ToggleAssignMode()
        {
            if (engine.AssignActive)
            {
                engine.AssignUntilTick = 0;
                return;
            }
            if (!engine.VJoyReady)
            {
                MessageBox.Show(this, "vJoy no está conectado todavía:\n\n" + engine.VJoyStatus, "SimBlip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (FindDev(cur.UpDev) == null || FindDev(cur.DownDev) == null)
            {
                MessageBox.Show(this, "Primero asigna tus levas en «Controles».", "SimBlip", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            int t = Environment.TickCount + 180000;
            engine.AssignUntilTick = t == 0 ? 1 : t;
        }

        void UpdateAssignUi()
        {
            bool on = engine.AssignActive;
            if (on != assignShown)
            {
                assignShown = on;
                btnAssign.Text = on ? "SALIR DEL MODO ASIGNACIÓN" : "ACTIVAR MODO ASIGNACIÓN CON LAS LEVAS (3 min)";
                btnAssign.BackColor = on ? Theme.Yellow : Theme.Accent;
                if (!on && engine.AssignUntilTick != 0) engine.AssignUntilTick = 0;
            }
            if (on)
            {
                lampUp.Text = "▲  = GAS vJoy";
                lampDown.Text = "▼  = EMBRAGUE vJoy";
            }
            else if (lampUp.Text != "▲  SUBIR")
            {
                lampUp.Text = "▲  SUBIR";
                lampDown.Text = "▼  BAJAR";
            }
        }

        void StartTest(int kind)
        {
            if (!engine.VJoyReady)
            {
                MessageBox.Show(this, "vJoy no está conectado todavía:\n\n" + engine.VJoyStatus, "SimBlip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            engine.StartTest(kind, Engine.TestDelayMs);
        }

        // ===================== Refresco de pantalla =====================

        static void SetLamp(Label l, bool lit, Color color)
        {
            Color bg = lit ? color : Theme.Panel2;
            if (l.BackColor != bg)
            {
                l.BackColor = bg;
                l.ForeColor = lit ? Color.Black : Theme.Dim;
            }
        }

        void OnUiTick(object sender, EventArgs e)
        {
            tickCount++;
            bool active = engine.ToggledOn;
            if (active != lastActiveShown || firstTick)
            {
                firstTick = false;
                lastActiveShown = active;
                btnAssist.Text = active ? "ASISTENCIA ACTIVADA" : "ASISTENCIA EN PAUSA";
                btnAssist.BackColor = active ? Theme.Green : Theme.Panel2;
                btnAssist.ForeColor = active ? Color.Black : Theme.Yellow;
                btnAssist.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(80, 220, 140) : Theme.Hover;
                sideStatus.Text = active ? "● ACTIVO" : "● EN PAUSA";
                sideStatus.ForeColor = active ? Theme.Green : Theme.Yellow;
                if (tray != null) tray.Text = active ? "SimBlip: activo" : "SimBlip: en pausa";
            }

            if (WindowState == FormWindowState.Minimized || !Visible)
            {
                PollDetect();
                return;
            }

            barPThr.Value = engine.PedThr;
            barOThr.Value = engine.OutThr;
            barPClu.Value = engine.PedClu;
            barOClu.Value = engine.OutClu;
            int now = Environment.TickCount;
            SetLamp(lampUp, engine.PaddleUp || now - engine.UpFlash < 160, Theme.Blue);
            SetLamp(lampDown, engine.PaddleDown || now - engine.DownFlash < 160, Theme.Accent);

            if (pages[3].Visible)
            {
                barThrRaw.Value = RawValue(cur.ThrDev, cur.ThrAxis);
                barThrCal.Value = engine.PedThr;
                barCluRaw.Value = RawValue(cur.CluDev, cur.CluAxis);
                barCluCal.Value = engine.PedClu;
            }

            PollDetect();
            UpdateAssignUi();
            UpdateCountdown();
            if (tickCount % 8 == 1) SlowRefresh();
        }

        float RawValue(string key, string axis)
        {
            HidDevice d = FindDev(key);
            if (d == null) return 0;
            int i = d.IndexOfAxis(axis);
            return i >= 0 ? (float)d.AxisValues[i] : 0f;
        }

        void UpdateCountdown()
        {
            int st = engine.TestState;
            if (st == 0)
            {
                string txt = "";
                if (engine.AssignActive)
                {
                    int secs = Math.Max(0, (engine.AssignUntilTick - Environment.TickCount) / 1000);
                    txt = string.Format("MODO ASIGNACIÓN ({0}:{1:00}): en el asistente del juego, leva SUBIR = mover acelerador, leva BAJAR = mover embrague. No toques los pedales.",
                        secs / 60, secs % 60);
                }
                if (lblCountdown.Text != txt) lblCountdown.Text = txt;
                return;
            }
            string what = st == 1 ? "el acelerador" : st == 2 ? "el embrague" : st == 3 ? "el botón SUBIR" : "el botón BAJAR";
            int left = engine.TestStartTick - Environment.TickCount;
            lblCountdown.Text = left > 0
                ? string.Format("Moviendo {0} en {1} s… cambia ahora a la ventana del juego", what, (left + 999) / 1000)
                : string.Format("Moviendo {0} en vJoy… (no toques los pedales)", what);
        }

        void SlowRefresh()
        {
            CultureInfo ci = CultureInfo.CurrentCulture;
            bool vok = engine.VJoyReady;
            string vs = engine.VJoyStatus ?? "";
            lblVJoy.Text = (vok ? "✔ " : "✖ ") + vs;
            lblVJoy.ForeColor = vok ? Theme.Green : Theme.Red;
            lblVJ2.Text = (vok ? "✔ " : "✖ ") + vs;
            lblVJ2.ForeColor = vok ? Theme.Green : Theme.Red;

            bool upOk = FindDev(cur.UpDev) != null && cur.UpBtn > 0;
            bool downOk = FindDev(cur.DownDev) != null && cur.DownBtn > 0;
            bool thrOk = FindDev(cur.ThrDev) != null && cur.ThrAxis.Length > 0;
            bool cluOk = FindDev(cur.CluDev) != null && cur.CluAxis.Length > 0;
            lblInputs.Text = string.Format("Levas: ▲ {0}  ▼ {1}   ·   Acelerador: {2}   ·   Embrague: {3}",
                upOk ? "OK" : "—", downOk ? "OK" : "—", thrOk ? "OK" : "—", cluOk ? "OK" : "—");
            lblInputs.ForeColor = upOk && downOk && thrOk ? Theme.Text : Theme.Yellow;

            string hint;
            if (engine.InputError != null) hint = engine.InputError;
            else if (!vok) hint = "Instala o configura vJoy (página «vJoy y juego»).";
            else if (!upOk || !downOk) hint = "Asigna tus levas en «Controles».";
            else if (!thrOk) hint = "Asigna el acelerador en «Controles».";
            else if (!cluOk && cur.Mode != 1) hint = "Asigna el embrague (o el modo embrague no tendrá pedal propio).";
            else hint = "Todo listo. En el juego: acelerador y embrague → vJoy.";
            lblHint.Text = hint;
            lblHint.ForeColor = hint.StartsWith("Todo") ? Theme.Dim : Theme.Yellow;

            lblCounts.Text = string.Format("Cambios   ▲ {0}    ▼ {1}", engine.UpCount, engine.DownCount);

            HidDevice rateDev = FindDev(cur.UpDev) ?? FindDev(cur.ThrDev);
            string rate = rateDev != null ? string.Format(ci, "{0} informes/s", rateDev.ReportRate) : "—";
            float lr = engine.LastReactionUs, ar = engine.AvgReactionUs, tl = engine.TimerLateUs;
            lblPerf.Text = string.Format(ci, "Reacción a la leva: {0}  (media {1})   ·   Precisión de tiempos: {2}   ·   Volante: {3}",
                lr < 0 ? "—" : (lr / 1000.0).ToString("0.000", ci) + " ms",
                ar < 0 ? "—" : (ar / 1000.0).ToString("0.000", ci) + " ms",
                tl < 0 ? "—" : "±" + (tl / 1000.0).ToString("0.000", ci) + " ms",
                rate);

            RefreshBindingLabels();
            if (tickCount % 32 == 1 || lstDevices.Items.Count == 0) RefreshDeviceList();
        }

        void RefreshDeviceList()
        {
            HidDevice[] devs = engine.Devices;
            string[] lines = new string[devs.Length];
            for (int i = 0; i < devs.Length; i++)
            {
                HidDevice d = devs[i];
                lines[i] = string.Format("{0}   —   {1} ejes, {2} botones   —   {3} informes/s", d.Name, d.Axes.Length, d.ButtonCount, d.ReportRate);
            }
            bool same = lines.Length == lastDeviceLines.Length;
            for (int i = 0; same && i < lines.Length; i++) same = lines[i] == lastDeviceLines[i];
            if (same) return;
            lastDeviceLines = lines;
            lstDevices.BeginUpdate();
            lstDevices.Items.Clear();
            if (lines.Length == 0) lstDevices.Items.Add("Ningún volante, pedalera o mando detectado.");
            else lstDevices.Items.AddRange(lines);
            lstDevices.EndUpdate();
        }

        // ===================== Ventana =====================

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && cur != null && cur.MinimizeToTray && tray != null)
            {
                Hide();
                tray.Visible = true;
            }
        }

        void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            if (tray != null) tray.Visible = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            FlushSave();
            uiTimer.Stop();
            engine.Stop(); // deja gas y embrague a 0 y libera vJoy
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
            base.OnFormClosing(e);
        }
    }
}
