using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Text;
using System.Windows.Forms;

namespace HourglassMulti
{
    class CardPanel : FlowLayoutPanel
    {
        public CardPanel() { DoubleBuffered = true; }
    }

    public class MainForm : Form
    {
        const string AppName = "Hourglass";

        readonly CardPanel flow;
        readonly Panel bottomBar;
        readonly Timer ticker;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip optionsMenu;
        readonly ToolStripMenuItem miTopMost, miSound, miLoop, miNotify;
        readonly CheckBox chkTop;
        int tickCount;
        readonly SoundPlayer player;
        bool looping;
        bool loading;

        /// <summary>Pasta dos dados. A variável de ambiente HOURGLASS_DATA permite outra pasta (testes / modo portátil).</summary>
        public static string DataDir
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("HOURGLASS_DATA");
                if (!string.IsNullOrEmpty(env)) return Path.GetFullPath(env);
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HourglassMulti");
            }
        }
        static string DataFile { get { return Path.Combine(DataDir, "timers.txt"); } }

        public MainForm()
        {
            Text = AppName;
            Icon = Ui.AppIcon;
            BackColor = Color.FromArgb(240, 240, 240);
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Ui.Px(390), Ui.Px(3 * 106 + 40));
            MinimumSize = new Size(Ui.Px(300), Ui.Px(180));
            KeyPreview = true;

            flow = new CardPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(0, 0, 0, Ui.Px(6))
            };
            flow.Resize += delegate { FitCards(); };
            flow.Click += delegate { flow.Focus(); };

            bottomBar = new Panel { Dock = DockStyle.Bottom, Height = Ui.Px(32), BackColor = Color.FromArgb(230, 230, 230) };
            var lnkAdd = BarLink("+ New",delegate { AddCard(null, true); });
            var lnkStartAll = BarLink("Start all", delegate { foreach (var c in Cards) { if (c.State == TimerState.Idle) c.Start(); else if (c.State == TimerState.Paused) c.Resume(); } });
            var lnkPauseAll = BarLink("Pause all", delegate { foreach (var c in Cards) c.Pause(); });
            var lnkStopAll = BarLink("Stop all", delegate { foreach (var c in Cards) c.Stop(); });
            var lnkMenu = BarLink("⋯", null);
            lnkMenu.Font = new Font("Segoe UI", 11f, FontStyle.Bold);

            var left = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(Ui.Px(6), Ui.Px(7), 0, 0), BackColor = Color.Transparent };
            left.Controls.AddRange(new Control[] { lnkAdd, lnkStartAll, lnkPauseAll, lnkStopAll });
            chkTop = new CheckBox { Text = "On top", AutoSize = true, Margin = new Padding(0, Ui.Px(5), Ui.Px(6), 0), BackColor = Color.Transparent, Cursor = Cursors.Hand };
            chkTop.CheckedChanged += delegate { SetTopMost(chkTop.Checked); };
            new ToolTip().SetToolTip(chkTop, "Manter esta janela sempre por cima de todos os outros aplicativos");
            var right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Padding = new Padding(0, Ui.Px(2), Ui.Px(4), 0), BackColor = Color.Transparent };
            right.Controls.Add(chkTop);
            right.Controls.Add(lnkMenu);
            bottomBar.Controls.Add(left);
            bottomBar.Controls.Add(right);

            optionsMenu = new ContextMenuStrip();
            miTopMost = new ToolStripMenuItem("Always on top") { CheckOnClick = true };
            miTopMost.CheckedChanged += delegate { SetTopMost(miTopMost.Checked); };
            miSound = new ToolStripMenuItem("Play sound when expired") { CheckOnClick = true, Checked = true };
            miSound.CheckedChanged += delegate { if (!miSound.Checked) StopSound(); Save(); };
            miLoop = new ToolStripMenuItem("Loop sound until dismissed") { CheckOnClick = true, Checked = true };
            miLoop.CheckedChanged += delegate { Save(); };
            miNotify = new ToolStripMenuItem("Show notification when expired") { CheckOnClick = true, Checked = true };
            miNotify.CheckedChanged += delegate { Save(); };
            optionsMenu.Items.AddRange(new ToolStripItem[] {
                new ToolStripMenuItem("New timer\tCtrl+N", null, delegate { AddCard(null, true); }),
                new ToolStripSeparator(),
                miTopMost, miSound, miLoop, miNotify,
                new ToolStripSeparator(),
                new ToolStripMenuItem("Remove all stopped timers", null, delegate { RemoveIdle(); }),
                new ToolStripMenuItem("About time formats...", null, delegate { ShowHelp(); })
            });
            lnkMenu.LinkClicked += delegate { optionsMenu.Show(lnkMenu, new Point(0, -optionsMenu.Height)); };

            Controls.Add(flow);
            Controls.Add(bottomBar);

            player = new SoundPlayer(Chime.CreateWav());
            player.Load();

            tray = new NotifyIcon { Icon = Ui.AppIcon, Text = AppName, Visible = true };
            tray.Click += delegate { BringToFront(); Activate(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; };
            tray.BalloonTipClicked += delegate { Activate(); };

            ticker = new Timer { Interval = 100 };
            ticker.Tick += Ticker_Tick;

            Load += delegate { LoadState(); ticker.Start(); };
            FormClosing += delegate { Save(); ticker.Stop(); StopSound(); tray.Visible = false; tray.Dispose(); };
        }

        LinkLabel BarLink(string text, LinkLabelLinkClickedEventHandler onClick)
        {
            var l = new LinkLabel
            {
                Text = text,
                AutoSize = true,
                LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Color.FromArgb(0, 102, 204),
                Margin = new Padding(0, 0, Ui.Px(12), 0)
            };
            if (onClick != null) l.LinkClicked += onClick;
            return l;
        }

        IEnumerable<TimerCard> Cards { get { return flow.Controls.OfType<TimerCard>().ToList(); } }

        // ------------------------------------------------------------------ cards

        TimerCard AddCard(TimerCard card, bool focus)
        {
            if (card == null) card = new TimerCard();
            card.RemoveRequested += delegate { RemoveCard(card); };
            card.TimerExpired += Card_Expired;
            card.Changed += delegate { Save(); };
            card.DragMoved += Card_DragMoved;
            card.DragEnded += delegate { Save(); };
            flow.Controls.Add(card);
            FitCards();
            if (focus)
            {
                flow.ScrollControlIntoView(card);
                card.Controls.OfType<TextBox>().First(t => t.Visible).Focus();
                Save();
            }
            return card;
        }

        void RemoveCard(TimerCard card)
        {
            flow.Controls.Remove(card);
            card.Dispose();
            FitCards();
            Save();
        }

        void Card_DragMoved(object sender, EventArgs e)
        {
            var card = (TimerCard)sender;
            Point screen = card.DragScreenPoint;
            Point p = flow.PointToClient(screen);

            // rola a lista quando o mouse encosta em cima/embaixo
            int edge = Ui.Px(24), step = Ui.Px(12);
            int scrollY = -flow.AutoScrollPosition.Y;
            if (p.Y < edge) flow.AutoScrollPosition = new Point(0, Math.Max(0, scrollY - step));
            else if (p.Y > flow.ClientSize.Height - edge) flow.AutoScrollPosition = new Point(0, scrollY + step);
            p = flow.PointToClient(screen);

            // nova posição = quantos outros cards têm o meio acima do mouse
            int idx = Cards.Where(c => c != card).Count(c => c.Top + c.Height / 2 < p.Y);
            if (flow.Controls.GetChildIndex(card) != idx) flow.Controls.SetChildIndex(card, idx);
        }

        void RemoveIdle()
        {
            foreach (var c in Cards.Where(c => c.State == TimerState.Idle).ToList())
                RemoveCard(c);
        }

        void FitCards()
        {
            int w = flow.ClientSize.Width;
            flow.SuspendLayout();
            foreach (Control c in flow.Controls)
            {
                int cw = Math.Max(Ui.Px(100), w - c.Margin.Horizontal);
                if (c.Width != cw) c.Width = cw;
            }
            flow.ResumeLayout();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.N)) { AddCard(null, true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ------------------------------------------------------------------ tick / alarmes

        void Ticker_Tick(object sender, EventArgs e)
        {
            var cards = Cards.ToList();
            foreach (var c in cards) c.Tick();

            // "On top": a cada 2 s reafirma a posição, caso outro app tenha se colocado por cima
            if (TopMost && ++tickCount % 20 == 0) Ui.KeepOnTop(this);

            if (looping && !cards.Any(c => c.IsRinging)) StopSound();

            // título da janela: contador mais próximo de terminar
            var running = cards.Where(c => c.State == TimerState.Running).OrderBy(c => c.Remaining).FirstOrDefault();
            string t;
            if (cards.Any(c => c.IsRinging)) t = "Expired - " + AppName;
            else if (running != null)
            {
                string name = string.IsNullOrEmpty(running.Title) ? "" : " " + running.Title;
                int others = cards.Count(c => c.State == TimerState.Running) - 1;
                t = TimeParser.FormatShort(running.Remaining) + name + (others > 0 ? " (+" + others + ")" : "") + " - " + AppName;
            }
            else t = AppName;
            if (Text != t) Text = t;
            string tt = t.Length > 63 ? t.Substring(0, 63) : t;
            if (tray.Text != tt) tray.Text = tt;
        }

        void Card_Expired(object sender, EventArgs e)
        {
            var card = (TimerCard)sender;
            string name = string.IsNullOrEmpty(card.Title) ? "Timer" : card.Title;
            if (card.LastExpiryWasLoop)
            {
                // contador em loop: toca uma vez só (sem atrapalhar um alarme que já está tocando)
                if (miSound.Checked && !looping) player.Play();
                Ui.FlashWindow(this, 3);
                if (miNotify.Checked && !loading)
                    tray.ShowBalloonTip(4000, name + " - loop " + card.LoopCount, card.Input + " (restarted)", ToolTipIcon.Info);
                return;
            }
            if (miSound.Checked)
            {
                if (miLoop.Checked) { player.PlayLooping(); looping = true; }
                else player.Play();
            }
            Ui.FlashWindow(this, 0);
            if (miNotify.Checked && !loading)
                tray.ShowBalloonTip(5000, name + " expired", card.Input, ToolTipIcon.Info);
        }

        void SetTopMost(bool on)
        {
            if (TopMost != on) TopMost = on;
            if (miTopMost.Checked != on) miTopMost.Checked = on;
            if (chkTop.Checked != on) chkTop.Checked = on;
            Save();
        }

        void StopSound()
        {
            player.Stop();
            looping = false;
        }

        // ------------------------------------------------------------------ persistência

        void LoadState()
        {
            loading = true;
            try
            {
                flow.SuspendLayout();
                if (File.Exists(DataFile))
                {
                    foreach (var line in File.ReadAllLines(DataFile, Encoding.UTF8))
                    {
                        if (line.StartsWith("#opt "))
                        {
                            string[] kv = line.Substring(5).Split('=');
                            if (kv.Length != 2) continue;
                            bool v = kv[1] == "1";
                            switch (kv[0])
                            {
                                case "topmost": miTopMost.Checked = v; break;
                                case "sound": miSound.Checked = v; break;
                                case "loop": miLoop.Checked = v; break;
                                case "notify": miNotify.Checked = v; break;
                            }
                        }
                        else if (line.StartsWith("#win "))
                        {
                            string[] p = line.Substring(5).Split(',');
                            int x, y, w, h;
                            if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
                            {
                                var r = new Rectangle(x, y, w, h);
                                if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)))
                                {
                                    StartPosition = FormStartPosition.Manual;
                                    Bounds = r;
                                }
                            }
                        }
                        else
                        {
                            var c = TimerCard.Deserialize(line);
                            if (c != null) AddCard(c, false);
                        }
                    }
                }
                if (!Cards.Any()) AddCard(null, false);
                flow.ResumeLayout();
                FitCards();
            }
            catch (Exception)
            {
                if (!Cards.Any()) AddCard(null, false);
            }
            finally
            {
                loading = false;
            }
        }

        void Save()
        {
            if (loading) return;
            try
            {
                Directory.CreateDirectory(DataDir);
                var sb = new StringBuilder();
                sb.AppendLine("#opt topmost=" + (miTopMost.Checked ? "1" : "0"));
                sb.AppendLine("#opt sound=" + (miSound.Checked ? "1" : "0"));
                sb.AppendLine("#opt loop=" + (miLoop.Checked ? "1" : "0"));
                sb.AppendLine("#opt notify=" + (miNotify.Checked ? "1" : "0"));
                var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                sb.AppendLine(string.Format("#win {0},{1},{2},{3}", b.X, b.Y, b.Width, b.Height));
                foreach (var c in Cards) sb.AppendLine(c.Serialize());
                File.WriteAllText(DataFile, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception) { /* não deixa erro de disco derrubar o app */ }
        }

        void ShowHelp()
        {
            MessageBox.Show(this,
                "Digite o tempo no campo grande e pressione Enter (ou clique em Start).\r\n\r\n" +
                "Exemplos:\r\n" +
                "  90 seconds      5 min      1h30m      2 hours 15 minutes\r\n" +
                "  25              (número sozinho = minutos)\r\n" +
                "  1:30            (1 min 30 s)     1:00:00  (1 hora)\r\n" +
                "  until 17:30     até 5pm     at 9:15am\r\n" +
                "  Português também: 10 minutos, 2 horas e 5 min, 30 seg\r\n\r\n" +
                "Clique no título para renomear. Ctrl+N cria um novo contador.\r\n" +
                "Clique no contador que está piscando para silenciá-lo.",
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
