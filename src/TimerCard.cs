using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace HourglassMulti
{
    public enum TimerState { Idle, Running, Paused, Expired }

    /// <summary>Um contador (um "Hourglass") dentro da janela.</summary>
    public class TimerCard : UserControl
    {
        public event EventHandler RemoveRequested;
        public event EventHandler TimerExpired;
        public event EventHandler Changed;
        public event EventHandler DragMoved;
        public event EventHandler DragEnded;

        static readonly Color CardBack = Color.White;
        static readonly Color FlashBack = Color.FromArgb(255, 205, 205);
        static readonly Color ExpiredBack = Color.FromArgb(255, 238, 238);
        static readonly Color TitleColor = Color.FromArgb(110, 110, 110);
        static readonly Color PlaceholderColor = Color.FromArgb(185, 185, 185);
        static readonly Color RunColor = Color.FromArgb(0, 120, 215);
        static readonly Color PauseColor = Color.FromArgb(230, 150, 0);
        static readonly Color ExpireColor = Color.FromArgb(215, 40, 40);

        readonly Label lblTitle;
        readonly TextBox txtTitle;
        readonly TextBox txtTime;
        readonly Label btnClose;
        readonly Label grip;
        readonly CheckBox chkLoop;
        readonly LinkLabel lnkStart, lnkPause, lnkResume, lnkStop, lnkRestart;
        readonly List<LinkLabel> allLinks = new List<LinkLabel>();
        readonly ToolTip tip = new ToolTip();

        string title = "";
        string input = "5 minutes";
        TimeSpan total, remaining;
        DateTime endUtc, expiredAtUtc;
        bool acknowledged;
        bool editingTime;
        float progress; // 0..1 (fração restante)
        Color barColor = RunColor;
        bool loop;
        int loopCount;
        DateTime flashUntilUtc = DateTime.MinValue;
        bool dragging;

        public TimerState State { get; private set; }
        /// <summary>true se o último aviso foi de um contador em loop (que já reiniciou sozinho).</summary>
        public bool LastExpiryWasLoop { get; private set; }
        public int LoopCount { get { return loopCount; } }
        public bool IsRinging { get { return State == TimerState.Expired && !acknowledged; } }

        public string Title { get { return title; } set { title = (value ?? "").Trim(); UpdateTitleLabel(); } }
        public string Input { get { return input; } }

        public TimeSpan Remaining
        {
            get
            {
                if (State == TimerState.Running) return endUtc - DateTime.UtcNow;
                if (State == TimerState.Paused) return remaining;
                return TimeSpan.Zero;
            }
        }

        public TimerCard()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            BackColor = CardBack;
            Height = Ui.Px(100);
            Margin = new Padding(Ui.Px(6), Ui.Px(6), Ui.Px(6), 0);

            lblTitle = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9f), Cursor = Cursors.IBeam };
            lblTitle.Click += delegate { BeginEditTitle(); };

            txtTitle = new TextBox { Visible = false, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center, Font = new Font("Segoe UI", 9f) };
            txtTitle.KeyDown += TxtTitle_KeyDown;
            txtTitle.LostFocus += delegate { EndEditTitle(true); };

            txtTime = new TextBox { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center, Font = new Font("Segoe UI Light", 16f), BackColor = CardBack };
            txtTime.KeyDown += TxtTime_KeyDown;
            txtTime.KeyPress += TxtTime_KeyPress;
            txtTime.GotFocus += TxtTime_GotFocus;
            txtTime.LostFocus += TxtTime_LostFocus;
            tip.SetToolTip(txtTime, "Ex.: 90 seconds, 5 min, 1h30m, 1:30, 25 (minutos), until 17:30, até 5pm");

            btnClose = new Label { Text = "×", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 11f), ForeColor = Color.FromArgb(160, 160, 160), Cursor = Cursors.Hand };
            btnClose.Click += delegate { if (RemoveRequested != null) RemoveRequested(this, EventArgs.Empty); };
            btnClose.MouseEnter += delegate { btnClose.ForeColor = ExpireColor; };
            btnClose.MouseLeave += delegate { btnClose.ForeColor = Color.FromArgb(160, 160, 160); };
            tip.SetToolTip(btnClose, "Remover contador");

            grip = new Label { AutoSize = false, Cursor = Cursors.SizeAll };
            grip.Paint += Grip_Paint;
            grip.MouseDown += Drag_MouseDown;
            grip.MouseMove += Drag_MouseMove;
            grip.MouseUp += Drag_MouseUp;
            tip.SetToolTip(grip, "Arraste para mudar a ordem");

            chkLoop = new CheckBox { Text = "Loop", AutoSize = true, Font = new Font("Segoe UI", 8.5f), ForeColor = Color.FromArgb(110, 110, 110), Cursor = Cursors.Hand };
            chkLoop.CheckedChanged += delegate { loop = chkLoop.Checked; RaiseChanged(); };
            tip.SetToolTip(chkLoop, "Quando o tempo acabar, avisa uma vez e recomeça sozinho");

            lnkStart = MakeLink("Start", delegate { Start(); });
            lnkPause = MakeLink("Pause", delegate { Pause(); });
            lnkResume = MakeLink("Resume", delegate { Resume(); });
            lnkStop = MakeLink("Stop", delegate { Stop(); });
            lnkRestart = MakeLink("Restart", delegate { Restart(); });

            Controls.Add(lblTitle);
            Controls.Add(txtTitle);
            Controls.Add(txtTime);
            Controls.Add(btnClose);
            Controls.Add(grip);
            Controls.Add(chkLoop);

            Click += delegate { Acknowledge(); };
            // também dá para arrastar pelo fundo do card
            MouseDown += Drag_MouseDown;
            MouseMove += Drag_MouseMove;
            MouseUp += Drag_MouseUp;
            lblTitle.MouseDown += delegate { Acknowledge(); };

            SetState(TimerState.Idle);
            UpdateTitleLabel();
        }

        LinkLabel MakeLink(string text, EventHandler onClick)
        {
            var l = new LinkLabel
            {
                Text = text,
                AutoSize = true,
                Font = new Font("Segoe UI", 9f),
                LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = RunColor,
                ActiveLinkColor = RunColor,
                Padding = new Padding(0),
                Margin = new Padding(0)
            };
            l.LinkClicked += delegate { Acknowledge(); onClick(l, EventArgs.Empty); };
            Controls.Add(l);
            allLinks.Add(l);
            return l;
        }

        // ------------------------------------------------------------------ layout

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int w = ClientSize.Width;
            if (w <= 0 || btnClose == null || lnkRestart == null) return;
            int closeSize = Ui.Px(22);
            btnClose.SetBounds(w - closeSize - Ui.Px(2), Ui.Px(2), closeSize, closeSize);
            lblTitle.SetBounds(closeSize + Ui.Px(4), Ui.Px(6), w - 2 * (closeSize + Ui.Px(4)), Ui.Px(20));
            txtTitle.SetBounds(closeSize + Ui.Px(4), Ui.Px(5), w - 2 * (closeSize + Ui.Px(4)), Ui.Px(22));
            txtTime.SetBounds(Ui.Px(10), Ui.Px(30), w - Ui.Px(20), txtTime.PreferredHeight);
            grip.SetBounds(Ui.Px(2), Ui.Px(2), Ui.Px(20), Ui.Px(24));
            chkLoop.Location = new Point(Ui.Px(8), Ui.Px(67));
            LayoutLinks();
        }

        // ------------------------------------------------------------------ arrastar

        void Grip_Paint(object sender, PaintEventArgs e)
        {
            using (var b = new SolidBrush(dragging ? RunColor : Color.FromArgb(175, 175, 175)))
            {
                float d = Ui.Px(3), gx = Ui.Px(5), gy = Ui.Px(5);
                for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 2; c++)
                        e.Graphics.FillEllipse(b, Ui.Px(5) + c * gx, Ui.Px(5) + r * gy, d, d);
            }
        }

        void Drag_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            grip.Invalidate();
            Invalidate();
        }

        /// <summary>Posição do mouse (em coordenadas de tela) durante o arraste.</summary>
        public Point DragScreenPoint { get; private set; }

        void Drag_MouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            DragScreenPoint = ((Control)sender).PointToScreen(e.Location);
            if (DragMoved != null) DragMoved(this, EventArgs.Empty);
        }

        void Drag_MouseUp(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            grip.Invalidate();
            Invalidate();
            if (DragEnded != null) DragEnded(this, EventArgs.Empty);
        }

        void LayoutLinks()
        {
            int gap = Ui.Px(14);
            int totalW = 0, count = 0;
            foreach (var l in allLinks) if (l.Visible) { totalW += l.PreferredWidth; count++; }
            if (count == 0) return;
            totalW += gap * (count - 1);
            int x = (ClientSize.Width - totalW) / 2;
            int y = Ui.Px(68);
            foreach (var l in allLinks)
            {
                if (!l.Visible) continue;
                l.Location = new Point(x, y);
                x += l.PreferredWidth + gap;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int h = Ui.Px(4);
            int w = ClientSize.Width;
            using (var bg = new SolidBrush(Color.FromArgb(235, 235, 235)))
                e.Graphics.FillRectangle(bg, 0, ClientSize.Height - h, w, h);
            float frac = Math.Max(0f, Math.Min(1f, progress));
            if (frac > 0)
                using (var b = new SolidBrush(barColor))
                    e.Graphics.FillRectangle(b, 0, ClientSize.Height - h, w * frac, h);
            if (dragging)
                using (var p = new Pen(RunColor, Ui.Px(2)))
                    e.Graphics.DrawRectangle(p, Ui.Px(1), Ui.Px(1), w - Ui.Px(2), ClientSize.Height - Ui.Px(2));
        }

        // ------------------------------------------------------------------ título

        void UpdateTitleLabel()
        {
            if (string.IsNullOrEmpty(title))
            {
                lblTitle.Text = "Click to add title";
                lblTitle.ForeColor = PlaceholderColor;
            }
            else
            {
                lblTitle.Text = title;
                lblTitle.ForeColor = TitleColor;
            }
        }

        void BeginEditTitle()
        {
            txtTitle.Text = title;
            txtTitle.Visible = true;
            lblTitle.Visible = false;
            txtTitle.Focus();
            txtTitle.SelectAll();
        }

        void EndEditTitle(bool commit)
        {
            if (!txtTitle.Visible) return;
            if (commit) title = txtTitle.Text.Trim();
            txtTitle.Visible = false;
            lblTitle.Visible = true;
            UpdateTitleLabel();
            if (commit) RaiseChanged();
        }

        void TxtTitle_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; EndEditTitle(true); txtTime.Focus(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndEditTitle(false); ClearFocus(); }
        }

        /// <summary>Tira o foco do campo (o cursor some e a contagem volta a aparecer normalmente).</summary>
        void ClearFocus()
        {
            Form f = FindForm();
            if (f != null) f.ActiveControl = null;
        }

        // ------------------------------------------------------------------ campo de tempo

        void TxtTime_GotFocus(object sender, EventArgs e)
        {
            Acknowledge();
            if (State == TimerState.Idle)
            {
                // o campo pode ainda mostrar a contagem (ex.: foco caiu aqui ao esconder o link Stop);
                // a edição sempre parte do tempo configurado, nunca do tempo restante
                txtTime.Text = input;
                editingTime = true;
                BeginInvoke(new MethodInvoker(txtTime.SelectAll));
            }
            // contador rodando/pausado: continua mostrando a contagem;
            // só entra em modo de edição quando a pessoa começar a digitar (TxtTime_KeyPress)
        }

        void TxtTime_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (editingTime || State == TimerState.Idle) return;
            if (char.IsControl(e.KeyChar) && e.KeyChar != '\b') return;
            BeginTimeEdit();
        }

        void BeginTimeEdit()
        {
            editingTime = true;
            txtTime.Text = "";   // o que for digitado substitui a contagem
        }

        void TxtTime_LostFocus(object sender, EventArgs e)
        {
            editingTime = false;
            if (State == TimerState.Idle)
            {
                // guarda o texto digitado mesmo sem iniciar
                if (txtTime.Text.Trim().Length > 0 && txtTime.Text.Trim() != input) { input = txtTime.Text.Trim(); RaiseChanged(); }
                txtTime.Text = input;
            }
            RefreshDisplay();
        }

        void TxtTime_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (!editingTime) { ClearFocus(); return; }   // nada digitado: não reinicia
                if (StartFromText(txtTime.Text)) ClearFocus();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                if (State == TimerState.Idle) txtTime.Text = input;
                editingTime = false;
                ClearFocus();
                RefreshDisplay();
            }
            else if (e.KeyCode == Keys.Delete && !editingTime && State != TimerState.Idle)
            {
                BeginTimeEdit();
            }
        }

        // ------------------------------------------------------------------ ações

        public void Start()
        {
            StartFromText(editingTime ? txtTime.Text : input);
        }

        bool StartFromText(string text)
        {
            TimeSpan dur;
            if (!TimeParser.TryParse(text, DateTime.Now, out dur))
            {
                txtTime.ForeColor = ExpireColor;
                tip.Show("Não entendi esse tempo. Ex.: 90 seconds, 5 min, 1h30m, 1:30, until 17:30", txtTime, 0, txtTime.Height + 2, 3000);
                return false;
            }
            txtTime.ForeColor = SystemColors.WindowText;
            input = text.Trim();
            total = dur;
            endUtc = DateTime.UtcNow + dur;
            acknowledged = false;
            loopCount = 0;
            flashUntilUtc = DateTime.MinValue;
            UpdateLoopLabel();
            editingTime = false;
            SetState(TimerState.Running);
            RaiseChanged();
            return true;
        }

        public void Pause()
        {
            if (State != TimerState.Running) return;
            remaining = endUtc - DateTime.UtcNow;
            SetState(TimerState.Paused);
            RaiseChanged();
        }

        public void Resume()
        {
            if (State != TimerState.Paused) return;
            endUtc = DateTime.UtcNow + remaining;
            SetState(TimerState.Running);
            RaiseChanged();
        }

        public void Stop()
        {
            acknowledged = true;
            loopCount = 0;
            flashUntilUtc = DateTime.MinValue;
            UpdateLoopLabel();
            SetState(TimerState.Idle);
            if (ContainsFocus) ClearFocus();   // não deixa o cursor cair no campo de tempo
            RaiseChanged();
        }

        public void Restart()
        {
            StartFromText(input);
        }

        public void Acknowledge()
        {
            flashUntilUtc = DateTime.MinValue;
            if (State == TimerState.Expired && !acknowledged)
            {
                acknowledged = true;
                RefreshDisplay();
                RaiseChanged();
            }
        }

        void SetState(TimerState s)
        {
            State = s;
            lnkStart.Visible = s == TimerState.Idle;
            lnkPause.Visible = s == TimerState.Running;
            lnkResume.Visible = s == TimerState.Paused;
            lnkStop.Visible = s != TimerState.Idle;
            lnkRestart.Visible = s != TimerState.Idle;
            LayoutLinks();
            RefreshDisplay();
        }

        // ------------------------------------------------------------------ tick

        /// <summary>Chamado pela janela a cada ~100 ms.</summary>
        public void Tick()
        {
            DateTime now = DateTime.UtcNow;
            if (State == TimerState.Running && now >= endUtc && loop && total > TimeSpan.Zero)
            {
                // loop: avisa uma vez e já recomeça
                expiredAtUtc = endUtc;
                TimeSpan clock;
                if (TimeParser.IsClockTime(input) && TimeParser.TryParse(input, DateTime.Now.AddSeconds(1), out clock))
                {
                    total = clock;                 // "until 17:30" -> próximo 17:30
                    endUtc = now + clock;
                }
                else
                {
                    long n = (now - endUtc).Ticks / total.Ticks + 1;  // pula ciclos perdidos (ex.: app fechado)
                    endUtc = endUtc + new TimeSpan(total.Ticks * n);
                }
                loopCount++;
                flashUntilUtc = now.AddSeconds(4);
                LastExpiryWasLoop = true;
                UpdateLoopLabel();
                if (TimerExpired != null) TimerExpired(this, EventArgs.Empty);
                RaiseChanged();
                RefreshDisplay();
                return;
            }
            if (State == TimerState.Running && now >= endUtc)
            {
                LastExpiryWasLoop = false;
                expiredAtUtc = endUtc;
                acknowledged = false;
                SetState(TimerState.Expired);
                if (TimerExpired != null) TimerExpired(this, EventArgs.Empty);
                RaiseChanged();
                return;
            }
            RefreshDisplay();
        }

        void RefreshDisplay()
        {
            DateTime now = DateTime.UtcNow;
            string text;
            Color back = CardBack;
            switch (State)
            {
                case TimerState.Running:
                    text = TimeParser.FormatLong(endUtc - now);
                    progress = total.Ticks > 0 ? (float)((endUtc - now).TotalMilliseconds / total.TotalMilliseconds) : 0f;
                    barColor = RunColor;
                    if (now < flashUntilUtc)
                        back = ((long)((flashUntilUtc - now).TotalMilliseconds / 400)) % 2 == 0 ? FlashBack : CardBack;
                    break;
                case TimerState.Paused:
                    text = TimeParser.FormatLong(remaining);
                    progress = total.Ticks > 0 ? (float)(remaining.TotalMilliseconds / total.TotalMilliseconds) : 0f;
                    barColor = PauseColor;
                    break;
                case TimerState.Expired:
                    TimeSpan since = now - expiredAtUtc;
                    text = since.TotalSeconds < 1 ? "Timer expired" : "Expired " + TimeParser.FormatShort(since) + " ago";
                    progress = 1f;
                    barColor = ExpireColor;
                    if (!acknowledged)
                        back = ((long)(since.TotalMilliseconds / 500)) % 2 == 0 ? FlashBack : CardBack;
                    else
                        back = ExpiredBack;
                    break;
                default:
                    text = input;
                    progress = 0f;
                    break;
            }

            if (!editingTime && txtTime.Text != text) txtTime.Text = text;
            if (BackColor != back) { BackColor = back; txtTime.BackColor = back; }
            Invalidate(new Rectangle(0, ClientSize.Height - Ui.Px(4), ClientSize.Width, Ui.Px(4)));
        }

        void UpdateLoopLabel()
        {
            string t = loopCount > 0 ? "Loop (" + loopCount + "x)" : "Loop";
            if (chkLoop.Text != t) chkLoop.Text = t;
        }

        void RaiseChanged()
        {
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        // ------------------------------------------------------------------ persistência

        public string Serialize()
        {
            string t = (title ?? "").Replace('\t', ' ');
            string i = (input ?? "").Replace('\t', ' ');
            long a = 0, b = total.Ticks;
            if (State == TimerState.Running) a = endUtc.Ticks;
            else if (State == TimerState.Paused) a = remaining.Ticks;
            else if (State == TimerState.Expired) a = expiredAtUtc.Ticks;
            return string.Join("\t", new[] { "T", t, i, State.ToString(), a.ToString(CultureInfo.InvariantCulture), b.ToString(CultureInfo.InvariantCulture), acknowledged ? "1" : "0", loop ? "1" : "0" });
        }

        public static TimerCard Deserialize(string line)
        {
            string[] p = line.Split('\t');
            if (p.Length < 7 || p[0] != "T") return null;
            var c = new TimerCard();
            c.title = p[1];
            c.input = p[2].Length > 0 ? p[2] : "5 minutes";
            TimerState st;
            if (!Enum.TryParse(p[3], out st)) st = TimerState.Idle;
            long a, b;
            long.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out a);
            long.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out b);
            c.total = new TimeSpan(b);
            c.acknowledged = p[6] == "1";
            if (p.Length >= 8 && p[7] == "1") c.chkLoop.Checked = true;
            switch (st)
            {
                case TimerState.Running: c.endUtc = new DateTime(a, DateTimeKind.Utc); break;
                case TimerState.Paused: c.remaining = new TimeSpan(a); break;
                case TimerState.Expired: c.expiredAtUtc = new DateTime(a, DateTimeKind.Utc); c.acknowledged = true; break;
            }
            c.SetState(st);
            c.UpdateTitleLabel();
            return c;
        }
    }
}
