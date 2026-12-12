using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HutchNetBoostPC
{
    public enum EngineStatus
    {
        Stopped,
        Connecting,
        Fast,
        Slow,
        Kick,
        Drop,
        Paused
    }

    public class ProbeResult
    {
        public int Code;
        public long ElapsedMs;
        public ProbeResult(int code, long elapsedMs)
        {
            Code = code;
            ElapsedMs = elapsedMs;
        }
    }

    public class MainForm : Form
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HT_CAPTION = 0x2;
        private const int WATCHDOG_TIMEOUT_MS = 5800;
        private const int PREEMPTIVE_PING_MS = 600;

        // Hutch Neon Dark Palette
        private readonly Color BgObsidian = Color.FromArgb(9, 10, 15);
        private readonly Color BgCard = Color.FromArgb(19, 21, 32);
        private readonly Color BgCardDark = Color.FromArgb(13, 15, 23);
        private readonly Color BorderSubtle = Color.FromArgb(40, 44, 66);
        private readonly Color NeonOrange = Color.FromArgb(255, 106, 0);
        private readonly Color NeonOrangeBright = Color.FromArgb(255, 149, 0);
        private readonly Color NeonGreen = Color.FromArgb(0, 255, 157);
        private readonly Color NeonAmber = Color.FromArgb(255, 208, 0);
        private readonly Color NeonRed = Color.FromArgb(255, 46, 99);
        private readonly Color NeonCyan = Color.FromArgb(0, 229, 255);
        private readonly Color TextPrimary = Color.FromArgb(245, 247, 255);
        private readonly Color TextSecondary = Color.FromArgb(155, 163, 186);
        private readonly Color TextMuted = Color.FromArgb(100, 110, 138);

        // Tray
        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private ToolStripMenuItem menuKickNow;
        private ToolStripMenuItem menuToggle;
        private ToolStripMenuItem menuShowHide;
        private ToolStripMenuItem menuStartup;
        private Icon iconIdle;
        private Icon iconFast;
        private Icon iconSlow;
        private Icon iconKick;
        private Icon iconDrop;
        private Icon iconPaused;

        // UI Controls
        private Label lblNetSignal;
        private Button btnPower;
        private Button btnKickNow;
        private Label lblStatus;
        private Label lblEndpoint;
        private Label lblPing;
        private Label lblAvg;
        private Label lblOk;
        private Label lblKicks;
        private Label lblDropsSub;
        private Label lblUptime;
        private RichTextBox rtbLog;
        private TextBox txtCustomUrl;
        private CheckBox chkPreEmptive;
        private CheckBox chkAutoPause;
        private CheckBox chkStartup;
        private Button btnFlushDns;
        private Button btnRouterUi;

        private Dictionary<string, Button> targetButtons = new Dictionary<string, Button>();
        private Dictionary<int, Button> intervalButtons = new Dictionary<int, Button>();

        private readonly Dictionary<string, string> presets = new Dictionary<string, string>()
        {
            { "Hutch", "https://oneapp.hutch.lk" },
            { "Mobitel", "https://selfcare.mobitel.lk" },
            { "Dialog", "https://www.dialog.lk" },
            { "Airtel", "https://www.airtel.lk" },
            { "Custom", "https://oneapp.hutch.lk" }
        };

        // Settings & Runtime State
        private string selectedTarget = "Hutch";
        private string customUrl = "https://oneapp.hutch.lk";
        private int intervalSec = 10;
        private bool preEmptiveKick = true;
        private bool autoPause = true;
        private volatile bool isRunning = false;
        private volatile bool isExiting = false;

        private Thread workerThread;
        private Thread netMonitorThread;
        private ManualResetEvent stopEvent = new ManualResetEvent(false);
        private ManualResetEvent exitEvent = new ManualResetEvent(false);
        private AutoResetEvent wakeEvent = new AutoResetEvent(false);
        private readonly object wakeLock = new object();
        private string pendingWakeReason = "";
        private long lastNetSwitchTicks = 0;

        private System.Windows.Forms.Timer uptimeTimer;
        private int okCount = 0;
        private int kickCount = 0;
        private int dropCount = 0;
        private long totalNetMs = 0;
        private long uptimeSec = 0;
        private string vbsPath;
        private string configPath;

        public MainForm(string launcherVbsPath)
        {
            vbsPath = launcherVbsPath;
            string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HutchNetBoostPC");
            if (!Directory.Exists(appDir)) Directory.CreateDirectory(appDir);
            configPath = Path.Combine(appDir, "config_v2.ini");

            ConfigureTls();
            LoadConfig();
            CreateIcons();
            InitUI();
            InitTray();
            PositionNearTray();

            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;

            uptimeTimer = new System.Windows.Forms.Timer();
            uptimeTimer.Interval = 1000;
            uptimeTimer.Tick += delegate(object s, EventArgs e)
            {
                if (isRunning)
                {
                    uptimeSec++;
                    lblUptime.Text = FormatUptime(uptimeSec);
                }
            };
            uptimeTimer.Start();

            netMonitorThread = new Thread(NetSignalLoop);
            netMonitorThread.IsBackground = true;
            netMonitorThread.Start();

            StartBoost();
        }

        private void ConfigureTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
                catch { }
            }
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.DefaultConnectionLimit = 16;
        }

        private void CreateIcons()
        {
            iconIdle = MakeNeonBoltIcon(NeonOrange);
            iconFast = MakeNeonBoltIcon(NeonGreen);
            iconSlow = MakeNeonBoltIcon(NeonAmber);
            iconKick = MakeNeonBoltIcon(NeonOrangeBright);
            iconDrop = MakeNeonBoltIcon(NeonRed);
            iconPaused = MakeNeonBoltIcon(NeonCyan);
        }

        private Icon MakeNeonBoltIcon(Color ringColor)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(BgObsidian))
                {
                    g.FillEllipse(bg, 1, 1, 30, 30);
                }
                using (Pen ring = new Pen(ringColor, 3.0f))
                {
                    g.DrawEllipse(ring, 3, 3, 26, 26);
                }

                PointF[] bolt = new PointF[]
                {
                    new PointF(17.5f, 6.5f),
                    new PointF(10.0f, 17.5f),
                    new PointF(15.2f, 17.5f),
                    new PointF(13.8f, 25.5f),
                    new PointF(22.0f, 14.5f),
                    new PointF(16.8f, 14.5f)
                };
                using (SolidBrush boltBrush = new SolidBrush(NeonOrange))
                {
                    g.FillPolygon(boltBrush, bolt);
                }
                PointF[] inner = new PointF[]
                {
                    new PointF(17.0f, 9.0f),
                    new PointF(12.2f, 16.5f),
                    new PointF(15.8f, 16.5f),
                    new PointF(14.8f, 22.5f),
                    new PointF(19.8f, 15.5f),
                    new PointF(16.2f, 15.5f)
                };
                using (SolidBrush innerBrush = new SolidBrush(NeonAmber))
                {
                    g.FillPolygon(innerBrush, inner);
                }

                IntPtr hIcon = bmp.GetHicon();
                Icon clone = (Icon)Icon.FromHandle(hIcon).Clone();
                DestroyIcon(hIcon);
                return clone;
            }
        }

        private void InitUI()
        {
            this.Text = "HutchNetBoost PC v2.0 PRO";
            this.Icon = iconIdle;
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.ClientSize = new Size(376, 634);
            this.BackColor = BgObsidian;
            this.ForeColor = TextPrimary;
            this.ShowInTaskbar = false;
            this.TopMost = false;
            this.DoubleBuffered = true;

            this.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(145, 255, 106, 0), 2))
                {
                    e.Graphics.DrawRectangle(p, 1, 1, this.ClientSize.Width - 2, this.ClientSize.Height - 2);
                }
            };

            // Header (Draggable)
            Panel header = new Panel();
            header.SetBounds(2, 2, 372, 50);
            header.BackColor = BgCardDark;
            header.MouseDown += DragForm_MouseDown;
            this.Controls.Add(header);

            Label lblTitle = new Label();
            lblTitle.Text = "HUTCHNETBOOST";
            lblTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblTitle.ForeColor = NeonOrange;
            lblTitle.SetBounds(14, 6, 155, 21);
            lblTitle.MouseDown += DragForm_MouseDown;
            header.Controls.Add(lblTitle);

            Label lblVer = new Label();
            lblVer.Text = "v2.0 PRO";
            lblVer.Font = new Font("Segoe UI", 7.3f, FontStyle.Bold);
            lblVer.ForeColor = NeonOrangeBright;
            lblVer.BackColor = Color.FromArgb(28, 31, 46);
            lblVer.TextAlign = ContentAlignment.MiddleCenter;
            lblVer.SetBounds(172, 9, 58, 17);
            lblVer.MouseDown += DragForm_MouseDown;
            header.Controls.Add(lblVer);

            lblNetSignal = new Label();
            lblNetSignal.Text = "NET: CHECKING...";
            lblNetSignal.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            lblNetSignal.ForeColor = NeonCyan;
            lblNetSignal.SetBounds(15, 29, 275, 15);
            lblNetSignal.MouseDown += DragForm_MouseDown;
            header.Controls.Add(lblNetSignal);

            Button btnMin = MakeHeaderBtn("—", 302, TextSecondary);
            btnMin.Click += delegate { HideToTray(); };
            header.Controls.Add(btnMin);

            Button btnClose = MakeHeaderBtn("×", 336, NeonRed);
            btnClose.Click += delegate { ExitApp(); };
            header.Controls.Add(btnClose);

            // Power Button + Instant Kick Button Row
            btnPower = new Button();
            btnPower.SetBounds(16, 62, 224, 44);
            btnPower.FlatStyle = FlatStyle.Flat;
            btnPower.FlatAppearance.BorderSize = 2;
            btnPower.FlatAppearance.BorderColor = NeonOrange;
            btnPower.BackColor = Color.FromArgb(26, 16, 12);
            btnPower.ForeColor = TextPrimary;
            btnPower.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            btnPower.Text = "START BOOST";
            btnPower.Cursor = Cursors.Hand;
            btnPower.Click += delegate { ToggleBoost(); };
            this.Controls.Add(btnPower);

            btnKickNow = new Button();
            btnKickNow.SetBounds(248, 62, 112, 44);
            btnKickNow.FlatStyle = FlatStyle.Flat;
            btnKickNow.FlatAppearance.BorderSize = 2;
            btnKickNow.FlatAppearance.BorderColor = NeonOrangeBright;
            btnKickNow.BackColor = Color.FromArgb(40, 22, 8);
            btnKickNow.ForeColor = NeonOrangeBright;
            btnKickNow.Font = new Font("Segoe UI", 9.2f, FontStyle.Bold);
            btnKickNow.Text = "⚡ KICK NOW";
            btnKickNow.Cursor = Cursors.Hand;
            btnKickNow.Click += delegate { TriggerManualKick(); };
            this.Controls.Add(btnKickNow);

            lblStatus = new Label();
            lblStatus.SetBounds(16, 112, 344, 19);
            lblStatus.TextAlign = ContentAlignment.MiddleCenter;
            lblStatus.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            lblStatus.ForeColor = TextSecondary;
            lblStatus.Text = "● IDLE / READY";
            this.Controls.Add(lblStatus);

            lblEndpoint = new Label();
            lblEndpoint.SetBounds(16, 131, 344, 15);
            lblEndpoint.TextAlign = ContentAlignment.MiddleCenter;
            lblEndpoint.Font = new Font("Segoe UI", 7.6f);
            lblEndpoint.ForeColor = TextMuted;
            this.Controls.Add(lblEndpoint);

            // 4 Stat Cards
            int cardY = 152;
            lblPing = AddStatCard("PING", "-- ms", NeonOrangeBright, 16, cardY, 84, out lblAvg);
            lblAvg.Text = "AVG --";

            Label dummy1;
            lblOk = AddStatCard("OK", "0", NeonGreen, 105, cardY, 74, out dummy1);
            dummy1.Text = "HITS";

            lblKicks = AddStatCard("KICKS", "0", NeonRed, 184, cardY, 74, out lblDropsSub);
            lblDropsSub.Text = "0 DRP";

            Label dummy3;
            lblUptime = AddStatCard("UPTIME", "00:00:00", NeonCyan, 263, cardY, 97, out dummy3);
            lblUptime.Font = new Font("Consolas", 10.5f, FontStyle.Bold);
            dummy3.Text = "ACTIVE";

            // Network Target Card
            Panel targetCard = MakeCard(16, 220, 344, 90);
            this.Controls.Add(targetCard);

            Label lblTargetHead = new Label();
            lblTargetHead.Text = "NETWORK TARGET";
            lblTargetHead.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            lblTargetHead.ForeColor = NeonOrange;
            lblTargetHead.SetBounds(10, 6, 160, 15);
            targetCard.Controls.Add(lblTargetHead);

            string[] names = new string[] { "Hutch", "Mobitel", "Dialog", "Airtel", "Custom" };
            int bx = 10;
            for (int i = 0; i < names.Length; i++)
            {
                string tName = names[i];
                Button b = new Button();
                b.Text = tName;
                b.SetBounds(bx, 25, 62, 26);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;
                b.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
                b.Cursor = Cursors.Hand;
                b.Click += delegate
                {
                    selectedTarget = tName;
                    RefreshTargetUI();
                    SaveConfig();
                };
                targetButtons[tName] = b;
                targetCard.Controls.Add(b);
                bx += 65;
            }

            txtCustomUrl = new TextBox();
            txtCustomUrl.SetBounds(10, 57, 324, 22);
            txtCustomUrl.BackColor = BgCardDark;
            txtCustomUrl.ForeColor = TextPrimary;
            txtCustomUrl.BorderStyle = BorderStyle.FixedSingle;
            txtCustomUrl.Font = new Font("Consolas", 8.5f);
            txtCustomUrl.Text = customUrl;
            txtCustomUrl.TextChanged += delegate
            {
                customUrl = txtCustomUrl.Text.Trim();
                UpdateEndpointLabel();
                SaveConfig();
            };
            targetCard.Controls.Add(txtCustomUrl);

            // Engine Interval & Pro Controls Card
            Panel intCard = MakeCard(16, 318, 344, 152);
            this.Controls.Add(intCard);

            Label lblIntHead = new Label();
            lblIntHead.Text = "ENGINE INTERVAL & PRO CONTROLS";
            lblIntHead.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            lblIntHead.ForeColor = NeonOrange;
            lblIntHead.SetBounds(10, 6, 240, 15);
            intCard.Controls.Add(lblIntHead);

            int[] ints = new int[] { 5, 10, 15, 25 };
            string[] intLabels = new string[] { "5s (Max)", "10s ★", "15s", "25s (Eco)" };
            int ix = 10;
            for (int i = 0; i < ints.Length; i++)
            {
                int secVal = ints[i];
                Button b = new Button();
                b.Text = intLabels[i];
                b.SetBounds(ix, 25, 78, 26);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;
                b.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
                b.Cursor = Cursors.Hand;
                b.Click += delegate
                {
                    intervalSec = secVal;
                    RefreshIntervalUI();
                    SaveConfig();
                };
                intervalButtons[secVal] = b;
                intCard.Controls.Add(b);
                ix += 82;
            }

            chkPreEmptive = new CheckBox();
            chkPreEmptive.Text = "Pre-Emptive Anti-Lag Kick (Ping > 600ms)";
            chkPreEmptive.ForeColor = TextPrimary;
            chkPreEmptive.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            chkPreEmptive.SetBounds(10, 57, 320, 20);
            chkPreEmptive.Checked = preEmptiveKick;
            chkPreEmptive.CheckedChanged += delegate
            {
                preEmptiveKick = chkPreEmptive.Checked;
                SaveConfig();
            };
            intCard.Controls.Add(chkPreEmptive);

            chkAutoPause = new CheckBox();
            chkAutoPause.Text = "Smart Auto-Pause";
            chkAutoPause.ForeColor = TextSecondary;
            chkAutoPause.Font = new Font("Segoe UI", 8f);
            chkAutoPause.SetBounds(10, 81, 152, 20);
            chkAutoPause.Checked = autoPause;
            chkAutoPause.CheckedChanged += delegate
            {
                autoPause = chkAutoPause.Checked;
                SaveConfig();
            };
            intCard.Controls.Add(chkAutoPause);

            chkStartup = new CheckBox();
            chkStartup.Text = "Start with Windows";
            chkStartup.ForeColor = TextSecondary;
            chkStartup.Font = new Font("Segoe UI", 8f);
            chkStartup.SetBounds(172, 81, 160, 20);
            chkStartup.Checked = IsStartupEnabled();
            chkStartup.CheckedChanged += delegate
            {
                SetStartupEnabled(chkStartup.Checked);
                if (menuStartup != null) menuStartup.Checked = chkStartup.Checked;
            };
            intCard.Controls.Add(chkStartup);

            // Pro Shortcut Buttons
            btnFlushDns = new Button();
            btnFlushDns.Text = "↻ Flush DNS Cache";
            btnFlushDns.SetBounds(10, 110, 158, 30);
            btnFlushDns.FlatStyle = FlatStyle.Flat;
            btnFlushDns.FlatAppearance.BorderSize = 1;
            btnFlushDns.FlatAppearance.BorderColor = BorderSubtle;
            btnFlushDns.BackColor = Color.FromArgb(26, 29, 43);
            btnFlushDns.ForeColor = NeonOrangeBright;
            btnFlushDns.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            btnFlushDns.Cursor = Cursors.Hand;
            btnFlushDns.Click += delegate { FlushDnsCache(); };
            intCard.Controls.Add(btnFlushDns);

            btnRouterUi = new Button();
            btnRouterUi.Text = "● Open Router UI";
            btnRouterUi.SetBounds(176, 110, 158, 30);
            btnRouterUi.FlatStyle = FlatStyle.Flat;
            btnRouterUi.FlatAppearance.BorderSize = 1;
            btnRouterUi.FlatAppearance.BorderColor = BorderSubtle;
            btnRouterUi.BackColor = Color.FromArgb(26, 29, 43);
            btnRouterUi.ForeColor = NeonCyan;
            btnRouterUi.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            btnRouterUi.Cursor = Cursors.Hand;
            btnRouterUi.Click += delegate { OpenRouterGateway(); };
            intCard.Controls.Add(btnRouterUi);

            // Live Telemetry Log Card
            Panel logCard = MakeCard(16, 478, 344, 142);
            logCard.BackColor = BgCardDark;
            this.Controls.Add(logCard);

            Label lblLogHead = new Label();
            lblLogHead.Text = "LIVE TELEMETRY LOG";
            lblLogHead.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            lblLogHead.ForeColor = NeonOrange;
            lblLogHead.SetBounds(10, 6, 180, 15);
            logCard.Controls.Add(lblLogHead);

            Label lblClear = new Label();
            lblClear.Text = "CLEAR";
            lblClear.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            lblClear.ForeColor = TextSecondary;
            lblClear.SetBounds(286, 6, 48, 15);
            lblClear.TextAlign = ContentAlignment.MiddleRight;
            lblClear.Cursor = Cursors.Hand;
            lblClear.Click += delegate { rtbLog.Clear(); };
            logCard.Controls.Add(lblClear);

            rtbLog = new RichTextBox();
            rtbLog.SetBounds(8, 24, 328, 110);
            rtbLog.BackColor = BgCardDark;
            rtbLog.ForeColor = TextMuted;
            rtbLog.BorderStyle = BorderStyle.None;
            rtbLog.Font = new Font("Consolas", 7.8f);
            rtbLog.ReadOnly = true;
            rtbLog.WordWrap = false;
            rtbLog.ScrollBars = RichTextBoxScrollBars.Vertical;
            logCard.Controls.Add(rtbLog);

            RefreshTargetUI();
            RefreshIntervalUI();
        }

        private Button MakeHeaderBtn(string text, int x, Color fg)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, 10, 28, 28);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = Color.FromArgb(24, 27, 40);
            b.ForeColor = fg;
            b.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private Panel MakeCard(int x, int y, int w, int h)
        {
            Panel p = new Panel();
            p.SetBounds(x, y, w, h);
            p.BackColor = BgCard;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Color.FromArgb(65, 255, 106, 0), 1))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
                }
            };
            return p;
        }

        private Label AddStatCard(string title, string val, Color valColor, int x, int y, int w, out Label subLbl)
        {
            Panel card = MakeCard(x, y, w, 60);
            this.Controls.Add(card);

            Label t = new Label();
            t.Text = title;
            t.Font = new Font("Segoe UI", 7f, FontStyle.Bold);
            t.ForeColor = TextMuted;
            t.SetBounds(8, 5, w - 12, 13);
            card.Controls.Add(t);

            Label v = new Label();
            v.Text = val;
            v.Font = new Font("Segoe UI", 11.8f, FontStyle.Bold);
            v.ForeColor = valColor;
            v.SetBounds(8, 19, w - 12, 22);
            card.Controls.Add(v);

            subLbl = new Label();
            subLbl.Font = new Font("Segoe UI", 6.8f);
            subLbl.ForeColor = TextSecondary;
            subLbl.SetBounds(8, 42, w - 12, 13);
            card.Controls.Add(subLbl);

            return v;
        }

        private void InitTray()
        {
            trayMenu = new ContextMenuStrip();
            trayMenu.BackColor = BgCard;
            trayMenu.ForeColor = TextPrimary;

            menuKickNow = new ToolStripMenuItem("⚡ Kick Now (Instant Burst)", null, delegate { TriggerManualKick(); });
            menuShowHide = new ToolStripMenuItem("Show / Hide Dashboard", null, delegate { ToggleVisibility(); });
            menuToggle = new ToolStripMenuItem("Stop Boost", null, delegate { ToggleBoost(); });
            ToolStripMenuItem menuDns = new ToolStripMenuItem("Flush DNS Cache", null, delegate { FlushDnsCache(); });
            ToolStripMenuItem menuRouter = new ToolStripMenuItem("Open Router UI", null, delegate { OpenRouterGateway(); });
            menuStartup = new ToolStripMenuItem("Start with Windows", null, delegate
            {
                bool next = !menuStartup.Checked;
                menuStartup.Checked = next;
                chkStartup.Checked = next;
                SetStartupEnabled(next);
            });
            menuStartup.Checked = IsStartupEnabled();

            ToolStripMenuItem menuExit = new ToolStripMenuItem("Exit HutchNetBoost", null, delegate { ExitApp(); });

            trayMenu.Items.Add(menuKickNow);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(menuShowHide);
            trayMenu.Items.Add(menuToggle);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(menuDns);
            trayMenu.Items.Add(menuRouter);
            trayMenu.Items.Add(menuStartup);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(menuExit);

            trayIcon = new NotifyIcon();
            trayIcon.Icon = iconIdle;
            trayIcon.Text = "HutchNetBoost v2.0 PRO • Starting...";
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.Visible = true;
            trayIcon.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleVisibility();
            };
        }

        private void PositionNearTray()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            this.Location = new Point(wa.Right - this.Width - 12, wa.Bottom - this.Height - 12);
        }

        private void DragForm_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(this.Handle, WM_NCLBUTTONDOWN, HT_CAPTION, 0);
            }
        }

        private void ToggleVisibility()
        {
            if (this.Visible)
            {
                HideToTray();
            }
            else
            {
                PositionNearTray();
                this.Show();
                this.WindowState = FormWindowState.Normal;
                this.Activate();
            }
        }

        private void HideToTray()
        {
            this.Hide();
        }

        private void RefreshTargetUI()
        {
            foreach (KeyValuePair<string, Button> kv in targetButtons)
            {
                bool active = kv.Key == selectedTarget;
                kv.Value.BackColor = active ? NeonOrange : Color.FromArgb(26, 29, 43);
                kv.Value.ForeColor = active ? BgObsidian : TextSecondary;
                kv.Value.FlatAppearance.BorderColor = active ? NeonOrangeBright : BorderSubtle;
            }
            txtCustomUrl.Enabled = (selectedTarget == "Custom");
            txtCustomUrl.BackColor = (selectedTarget == "Custom") ? BgCardDark : Color.FromArgb(16, 18, 26);
            txtCustomUrl.ForeColor = (selectedTarget == "Custom") ? TextPrimary : TextMuted;
            UpdateEndpointLabel();
        }

        private void RefreshIntervalUI()
        {
            foreach (KeyValuePair<int, Button> kv in intervalButtons)
            {
                bool active = kv.Key == intervalSec;
                kv.Value.BackColor = active ? NeonOrange : Color.FromArgb(26, 29, 43);
                kv.Value.ForeColor = active ? BgObsidian : TextSecondary;
                kv.Value.FlatAppearance.BorderColor = active ? NeonOrangeBright : BorderSubtle;
            }
        }

        private string GetEffectiveUrl()
        {
            if (selectedTarget == "Custom")
            {
                string raw = customUrl.Trim();
                if (raw.Length == 0) return presets["Hutch"];
                if (!raw.StartsWith("http://") && !raw.StartsWith("https://")) return "https://" + raw;
                return raw;
            }
            return presets.ContainsKey(selectedTarget) ? presets[selectedTarget] : presets["Hutch"];
        }

        private void UpdateEndpointLabel()
        {
            lblEndpoint.Text = "TARGET: " + selectedTarget.ToUpper() + "  •  " + GetEffectiveUrl();
        }

        private void ToggleBoost()
        {
            if (isRunning) StopBoost(); else StartBoost();
        }

        private void TriggerManualKick()
        {
            if (!isRunning)
            {
                StartBoost();
            }
            SignalWake("MANUAL_KICK");
        }

        private void SignalWake(string reason)
        {
            lock (wakeLock)
            {
                if (pendingWakeReason != "MANUAL_KICK" || reason == "MANUAL_KICK")
                {
                    pendingWakeReason = reason;
                }
            }
            wakeEvent.Set();
        }

        private string ConsumeWakeReason()
        {
            lock (wakeLock)
            {
                string r = pendingWakeReason;
                pendingWakeReason = "";
                return r;
            }
        }

        private void OnNetworkChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            TriggerNetSwitchDebounced();
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            TriggerNetSwitchDebounced();
        }

        private void TriggerNetSwitchDebounced()
        {
            if (!isRunning || isExiting) return;
            long nowTicks = DateTime.UtcNow.Ticks;
            if (nowTicks - Interlocked.Read(ref lastNetSwitchTicks) < TimeSpan.FromSeconds(3).Ticks) return;
            Interlocked.Exchange(ref lastNetSwitchTicks, nowTicks);
            SignalWake("NET_SWITCH");
        }

        private void StartBoost()
        {
            if (isRunning) return;
            isRunning = true;
            okCount = 0;
            kickCount = 0;
            dropCount = 0;
            totalNetMs = 0;
            uptimeSec = 0;
            stopEvent.Reset();
            ConsumeWakeReason();

            UpdateUiState(EngineStatus.Connecting, 0, "v2.0 Engine ON -> " + selectedTarget + " | Parallel + Watchdog");

            workerThread = new Thread(EngineLoop);
            workerThread.IsBackground = true;
            workerThread.Start();
        }

        private void StopBoost()
        {
            if (!isRunning) return;
            isRunning = false;
            stopEvent.Set();
            wakeEvent.Set();
            UpdateUiState(EngineStatus.Stopped, 0, "Boost stopped by user.");
        }

        private void EngineLoop()
        {
            bool wasPaused = false;
            WaitHandle[] waitHandles = new WaitHandle[] { stopEvent, wakeEvent };

            while (isRunning && !isExiting)
            {
                string tName = selectedTarget;
                string targetUrl = GetEffectiveUrl();
                int intSec = intervalSec;
                bool pauseOpt = autoPause;
                bool preOpt = preEmptiveKick;

                if (pauseOpt && !NetworkInterface.GetIsNetworkAvailable())
                {
                    if (!wasPaused)
                    {
                        wasPaused = true;
                        SafeUpdate(EngineStatus.Paused, 0, "PAUSED | Waiting for Wi-Fi or Ethernet");
                    }
                    int waitRes = WaitHandle.WaitAny(waitHandles, 5000);
                    if (waitRes == 0 || !isRunning || isExiting) break;
                    ConsumeWakeReason();
                    continue;
                }

                if (wasPaused)
                {
                    wasPaused = false;
                    SafeUpdate(EngineStatus.Connecting, 0, "Network restored -> Instant Wake-Up Burst");
                    FireParallelBurst(targetUrl, true);
                }

                // Parallel dual-probe with Hard Watchdog Timeout (5.8s)
                ProbeResult targetRes;
                ProbeResult netRes;
                RunParallelProbesWithWatchdog(targetUrl, "https://clients3.google.com/generate_204", WATCHDOG_TIMEOUT_MS, out targetRes, out netRes);

                if (!isRunning || isExiting) break;

                string hSec = (targetRes.ElapsedMs / 1000.0).ToString("0.00");
                int netMs = (int)netRes.ElapsedMs;
                int sleepSec;

                if (targetRes.Code == 0 && netRes.Code == 0)
                {
                    dropCount++;
                    kickCount++;
                    sleepSec = 3;
                    SafeUpdate(EngineStatus.Drop, 0, "DROP | " + tName + ": 000 (" + hSec + "s) | Parallel Wake-Up Burst!");
                    FireParallelBurst(targetUrl, true);
                }
                else
                {
                    okCount++;
                    int effPing = (netRes.Code != 0) ? netMs : (int)targetRes.ElapsedMs;
                    totalNetMs += effPing;

                    bool needsPreEmptive = preOpt && (
                        targetRes.Code == 0 ||
                        netRes.Code == 0 ||
                        effPing > PREEMPTIVE_PING_MS ||
                        targetRes.ElapsedMs > 1800
                    );

                    if (needsPreEmptive)
                    {
                        kickCount++;
                        sleepSec = Math.Min(4, intSec);
                        SafeUpdate(EngineStatus.Kick, effPing, "KICK | Ping " + effPing + "ms (" + hSec + "s) -> Anti-Lag Burst! " + sleepSec + "s");
                        FireParallelBurst(targetUrl, false);
                    }
                    else if (effPing > 350)
                    {
                        sleepSec = Math.Min(6, intSec);
                        SafeUpdate(EngineStatus.Slow, effPing, "SLOW | " + tName + ": " + targetRes.Code + " (" + hSec + "s) | Net: " + effPing + "ms | " + sleepSec + "s");
                    }
                    else
                    {
                        sleepSec = intSec;
                        SafeUpdate(EngineStatus.Fast, effPing, "FAST | " + tName + ": " + targetRes.Code + " (" + hSec + "s) | Net: " + effPing + "ms | " + sleepSec + "s");
                    }
                }

                int signaled = WaitHandle.WaitAny(waitHandles, sleepSec * 1000);
                if (signaled == 0 || !isRunning || isExiting) break;

                if (signaled == 1)
                {
                    string reason = ConsumeWakeReason();
                    if (reason == "MANUAL_KICK")
                    {
                        kickCount++;
                        SafeUpdate(EngineStatus.Kick, 0, "⚡ MANUAL KICK -> Firing 2x Parallel Burst!");
                        FireParallelBurst(targetUrl, true);
                    }
                    else if (reason == "NET_SWITCH")
                    {
                        SafeUpdate(EngineStatus.Connecting, 0, "Network switch detected -> Instant re-sync");
                        FireParallelBurst(targetUrl, false);
                    }
                }
            }
        }

        private void RunParallelProbesWithWatchdog(string url1, string url2, int watchdogMs, out ProbeResult res1, out ProbeResult res2)
        {
            ProbeResult r1 = new ProbeResult(0, watchdogMs);
            ProbeResult r2 = new ProbeResult(0, watchdogMs);
            HttpWebRequest req1 = null;
            HttpWebRequest req2 = null;
            ManualResetEvent ev1 = new ManualResetEvent(false);
            ManualResetEvent ev2 = new ManualResetEvent(false);

            ThreadPool.QueueUserWorkItem(delegate
            {
                try { r1 = ProbeUrlTrack(url1, 4500, delegate(HttpWebRequest r) { req1 = r; }); }
                finally { ev1.Set(); }
            });

            ThreadPool.QueueUserWorkItem(delegate
            {
                try { r2 = ProbeUrlTrack(url2, 3800, delegate(HttpWebRequest r) { req2 = r; }); }
                finally { ev2.Set(); }
            });

            Stopwatch sw = Stopwatch.StartNew();
            int rem1 = Math.Max(1, watchdogMs - (int)sw.ElapsedMilliseconds);
            bool done1 = ev1.WaitOne(rem1);
            int rem2 = Math.Max(1, watchdogMs - (int)sw.ElapsedMilliseconds);
            bool done2 = ev2.WaitOne(rem2);

            if (!done1 && req1 != null)
            {
                try { req1.Abort(); } catch { }
            }
            if (!done2 && req2 != null)
            {
                try { req2.Abort(); } catch { }
            }

            ev1.Close();
            ev2.Close();
            res1 = r1;
            res2 = r2;
        }

        private void FireParallelBurst(string targetUrl, bool includeCloudflare)
        {
            int count = includeCloudflare ? 3 : 2;
            HttpWebRequest[] reqs = new HttpWebRequest[count];
            ManualResetEvent[] evs = new ManualResetEvent[count];
            string[] urls = includeCloudflare
                ? new string[] { targetUrl, targetUrl, "https://1.1.1.1" }
                : new string[] { targetUrl, targetUrl };

            for (int i = 0; i < count; i++)
            {
                int idx = i;
                evs[idx] = new ManualResetEvent(false);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { ProbeUrlTrack(urls[idx], 2800, delegate(HttpWebRequest r) { reqs[idx] = r; }); }
                    finally { evs[idx].Set(); }
                });
            }

            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < count; i++)
            {
                int rem = Math.Max(1, 3400 - (int)sw.ElapsedMilliseconds);
                bool done = evs[i].WaitOne(rem);
                if (!done && reqs[i] != null)
                {
                    try { reqs[i].Abort(); } catch { }
                }
                evs[i].Close();
            }
        }

        private ProbeResult ProbeUrlTrack(string url, int timeoutMs, Action<HttpWebRequest> onCreate)
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = false;
                req.KeepAlive = false;
                req.UserAgent = "Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36";
                if (onCreate != null) onCreate(req);

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    sw.Stop();
                    return new ProbeResult((int)resp.StatusCode, Math.Max(1, sw.ElapsedMilliseconds));
                }
            }
            catch (WebException ex)
            {
                sw.Stop();
                HttpWebResponse errResp = ex.Response as HttpWebResponse;
                if (errResp != null)
                {
                    int code = (int)errResp.StatusCode;
                    errResp.Close();
                    return new ProbeResult(code, Math.Max(1, sw.ElapsedMilliseconds));
                }
                return new ProbeResult(0, Math.Max(1, sw.ElapsedMilliseconds));
            }
            catch
            {
                sw.Stop();
                return new ProbeResult(0, Math.Max(1, sw.ElapsedMilliseconds));
            }
        }

        private void NetSignalLoop()
        {
            while (!isExiting)
            {
                string summary = InspectNetworkSummary();
                if (!isExiting && !this.IsDisposed)
                {
                    try
                    {
                        this.BeginInvoke(new Action(delegate
                        {
                            if (lblNetSignal != null) lblNetSignal.Text = "NET: " + summary;
                        }));
                    }
                    catch { }
                }
                if (exitEvent.WaitOne(10000)) break;
            }
        }

        private string InspectNetworkSummary()
        {
            try
            {
                if (!NetworkInterface.GetIsNetworkAvailable()) return "OFFLINE";

                string wifiInfo = TryReadWifiSummary();
                if (!string.IsNullOrEmpty(wifiInfo)) return wifiInfo;

                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in nics)
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (nic.GetIPProperties().GatewayAddresses.Count == 0) continue;

                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                        return "ETHERNET CONNECTED";
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                        return "WI-FI CONNECTED";
                    return nic.Name.ToUpper();
                }
                return "CONNECTED";
            }
            catch
            {
                return "ACTIVE";
            }
        }

        private string TryReadWifiSummary()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("netsh", "wlan show interfaces");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;

                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(2000);

                    if (output.IndexOf("connected", StringComparison.OrdinalIgnoreCase) < 0) return "";
                    if (output.IndexOf("disconnected", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        output.IndexOf(": connected", StringComparison.OrdinalIgnoreCase) < 0) return "";

                    Match mSsid = Regex.Match(output, @"^\s*SSID\s*:\s*([^\r\n]+)", RegexOptions.Multiline);
                    Match mSig = Regex.Match(output, @"^\s*Signal\s*:\s*(\d+%)", RegexOptions.Multiline);
                    if (mSsid.Success)
                    {
                        string ssid = mSsid.Groups[1].Value.Trim();
                        if (ssid.Length > 18) ssid = ssid.Substring(0, 18);
                        string sig = mSig.Success ? (" • " + mSig.Groups[1].Value.Trim()) : "";
                        return "WI-FI: " + ssid + sig;
                    }
                }
            }
            catch { }
            return "";
        }

        private void FlushDnsCache()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("ipconfig", "/flushdns");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    using (Process p = Process.Start(psi))
                    {
                        p.WaitForExit(3000);
                    }
                    SafeLog("↻ Windows DNS Cache flushed successfully!", NeonCyan);
                    if (isRunning) SignalWake("MANUAL_KICK");
                }
                catch
                {
                    SafeLog("DNS Flush failed.", NeonRed);
                }
            });
        }

        private void OpenRouterGateway()
        {
            try
            {
                string gw = FindDefaultGatewayIp();
                if (string.IsNullOrEmpty(gw)) gw = "192.168.8.1";
                string url = "http://" + gw;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                SafeLog("Opened Router Admin UI -> " + url, NeonCyan);
            }
            catch
            {
                SafeLog("Could not open Router UI.", NeonRed);
            }
        }

        private string FindDefaultGatewayIp()
        {
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in nics)
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    GatewayIPAddressInformationCollection gws = nic.GetIPProperties().GatewayAddresses;
                    foreach (GatewayIPAddressInformation g in gws)
                    {
                        if (g.Address != null && g.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string ip = g.Address.ToString();
                            if (ip != "0.0.0.0") return ip;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private void SafeLog(string msg, Color color)
        {
            if (isExiting || this.IsDisposed) return;
            try
            {
                this.BeginInvoke(new Action(delegate
                {
                    AppendLog("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg, color);
                }));
            }
            catch { }
        }

        private void SafeUpdate(EngineStatus st, int pingMs, string logMsg)
        {
            if (isExiting || this.IsDisposed) return;
            try
            {
                this.BeginInvoke(new Action(delegate { UpdateUiState(st, pingMs, logMsg); }));
            }
            catch { }
        }

        private void UpdateUiState(EngineStatus st, int pingMs, string logMsg)
        {
            int avg = (okCount > 0) ? (int)(totalNetMs / okCount) : 0;

            if (pingMs > 0) lblPing.Text = pingMs + " ms";
            else if (st == EngineStatus.Stopped || st == EngineStatus.Drop) lblPing.Text = "-- ms";

            lblAvg.Text = (avg > 0) ? ("AVG " + avg + "ms") : "AVG --";
            lblOk.Text = okCount.ToString();
            lblKicks.Text = kickCount.ToString();
            lblDropsSub.Text = dropCount + " DRP";

            if (isRunning)
            {
                btnPower.Text = "STOP BOOST";
                if (menuToggle != null) menuToggle.Text = "Stop Boost";
            }
            else
            {
                btnPower.Text = "START BOOST";
                if (menuToggle != null) menuToggle.Text = "Start Boost";
            }

            Color logColor = TextSecondary;
            string tipText = "HutchNetBoost v2.0";

            switch (st)
            {
                case EngineStatus.Stopped:
                    btnPower.FlatAppearance.BorderColor = NeonOrange;
                    btnPower.BackColor = Color.FromArgb(26, 16, 12);
                    lblStatus.Text = "● IDLE / READY";
                    lblStatus.ForeColor = TextSecondary;
                    trayIcon.Icon = iconIdle;
                    this.Icon = iconIdle;
                    tipText = "HutchNetBoost v2.0 • STOPPED";
                    logColor = TextSecondary;
                    break;
                case EngineStatus.Connecting:
                    btnPower.FlatAppearance.BorderColor = NeonOrangeBright;
                    lblStatus.Text = "● CONNECTING...";
                    lblStatus.ForeColor = NeonOrangeBright;
                    trayIcon.Icon = iconIdle;
                    this.Icon = iconIdle;
                    tipText = "HutchNetBoost v2.0 • Connecting...";
                    logColor = NeonOrangeBright;
                    break;
                case EngineStatus.Fast:
                    btnPower.FlatAppearance.BorderColor = NeonGreen;
                    btnPower.BackColor = Color.FromArgb(12, 28, 24);
                    lblStatus.Text = "● BOOST ACTIVE • FAST";
                    lblStatus.ForeColor = NeonGreen;
                    trayIcon.Icon = iconFast;
                    this.Icon = iconFast;
                    tipText = "HutchNetBoost • FAST " + pingMs + "ms | OK:" + okCount + " K:" + kickCount;
                    logColor = NeonGreen;
                    break;
                case EngineStatus.Slow:
                    btnPower.FlatAppearance.BorderColor = NeonAmber;
                    btnPower.BackColor = Color.FromArgb(30, 26, 12);
                    lblStatus.Text = "● BOOST ACTIVE • SLOW";
                    lblStatus.ForeColor = NeonAmber;
                    trayIcon.Icon = iconSlow;
                    this.Icon = iconSlow;
                    tipText = "HutchNetBoost • SLOW " + pingMs + "ms | OK:" + okCount;
                    logColor = NeonAmber;
                    break;
                case EngineStatus.Kick:
                    btnPower.FlatAppearance.BorderColor = NeonOrangeBright;
                    btnPower.BackColor = Color.FromArgb(38, 22, 10);
                    lblStatus.Text = "● ANTI-LAG KICK BURST";
                    lblStatus.ForeColor = NeonOrangeBright;
                    trayIcon.Icon = iconKick;
                    this.Icon = iconKick;
                    tipText = "HutchNetBoost • KICK BURST! | K:" + kickCount;
                    logColor = NeonOrangeBright;
                    break;
                case EngineStatus.Drop:
                    btnPower.FlatAppearance.BorderColor = NeonRed;
                    btnPower.BackColor = Color.FromArgb(34, 12, 18);
                    lblStatus.Text = "● DROP DETECTED • WAKE-UP";
                    lblStatus.ForeColor = NeonRed;
                    trayIcon.Icon = iconDrop;
                    this.Icon = iconDrop;
                    tipText = "HutchNetBoost • DROP! Wake-Up | D:" + dropCount;
                    logColor = NeonRed;
                    break;
                case EngineStatus.Paused:
                    btnPower.FlatAppearance.BorderColor = NeonCyan;
                    btnPower.BackColor = Color.FromArgb(12, 26, 32);
                    lblStatus.Text = "● AUTO-PAUSED (OFFLINE)";
                    lblStatus.ForeColor = NeonCyan;
                    trayIcon.Icon = iconPaused;
                    this.Icon = iconPaused;
                    tipText = "HutchNetBoost • PAUSED (Offline)";
                    logColor = NeonCyan;
                    break;
            }

            if (tipText.Length > 63) tipText = tipText.Substring(0, 63);
            trayIcon.Text = tipText;

            if (!string.IsNullOrEmpty(logMsg))
            {
                AppendLog("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + logMsg, logColor);
            }
        }

        private void AppendLog(string line, Color color)
        {
            if (rtbLog.Lines.Length > 100)
            {
                rtbLog.Clear();
            }
            rtbLog.SelectionStart = 0;
            rtbLog.SelectionLength = 0;
            rtbLog.SelectionColor = color;
            rtbLog.SelectedText = line + Environment.NewLine;
            rtbLog.SelectionStart = 0;
            rtbLog.ScrollToCaret();
        }

        private string FormatUptime(long totalSec)
        {
            long h = totalSec / 3600;
            long m = (totalSec % 3600) / 60;
            long s = totalSec % 60;
            return h.ToString("00") + ":" + m.ToString("00") + ":" + s.ToString("00");
        }

        private void LoadConfig()
        {
            try
            {
                if (!File.Exists(configPath)) return;
                string[] lines = File.ReadAllLines(configPath);
                foreach (string line in lines)
                {
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    string k = line.Substring(0, idx).Trim();
                    string v = line.Substring(idx + 1).Trim();
                    if (k == "target" && presets.ContainsKey(v)) selectedTarget = v;
                    else if (k == "custom_url" && v.Length > 0) customUrl = v;
                    else if (k == "interval")
                    {
                        int parsed;
                        if (int.TryParse(v, out parsed) && (parsed == 5 || parsed == 10 || parsed == 15 || parsed == 25))
                            intervalSec = parsed;
                    }
                    else if (k == "preemptive") preEmptiveKick = (v == "1");
                    else if (k == "auto_pause") autoPause = (v == "1");
                }
            }
            catch { }
        }

        private void SaveConfig()
        {
            try
            {
                string[] lines = new string[]
                {
                    "target=" + selectedTarget,
                    "custom_url=" + customUrl,
                    "interval=" + intervalSec,
                    "preemptive=" + (preEmptiveKick ? "1" : "0"),
                    "auto_pause=" + (autoPause ? "1" : "0")
                };
                File.WriteAllLines(configPath, lines);
            }
            catch { }
        }

        private bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (key == null) return false;
                    return key.GetValue("HutchNetBoostPC") != null;
                }
            }
            catch { return false; }
        }

        private void SetStartupEnabled(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enable && !string.IsNullOrEmpty(vbsPath))
                    {
                        key.SetValue("HutchNetBoostPC", "wscript.exe \"" + vbsPath + "\"");
                    }
                    else
                    {
                        key.DeleteValue("HutchNetBoostPC", false);
                    }
                }
            }
            catch { }
        }

        private void ExitApp()
        {
            isExiting = true;
            isRunning = false;
            stopEvent.Set();
            exitEvent.Set();
            wakeEvent.Set();
            try
            {
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
                NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            }
            catch { }
            if (uptimeTimer != null) uptimeTimer.Stop();
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
            }
            Application.Exit();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!isExiting)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
        }
    }

    public static class Program
    {
        private static Mutex appMutex;

        public static void Run(string launcherVbsPath)
        {
            bool createdNew;
            appMutex = new Mutex(true, "Local\\HutchNetBoostPC_TrayApp_Mutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("HutchNetBoost PC is already running in your System Tray (bottom-right taskbar).\nRight-click the tray icon -> Exit first if upgrading to v2.0.",
                    "HutchNetBoost PC v2.0 PRO", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(launcherVbsPath));

            try { appMutex.ReleaseMutex(); } catch { }
            appMutex.Dispose();
        }
    }
}
