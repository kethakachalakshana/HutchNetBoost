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

    // Floating Always-On-Top Circular Neon Kick Bubble for Windows Desktop
    public class FloatingBubbleForm : Form
    {
        private readonly Color BgObsidian = Color.FromArgb(9, 10, 15);
        private readonly Color NeonOrange = Color.FromArgb(255, 106, 0);
        private readonly Color NeonAmber = Color.FromArgb(255, 208, 0);
        private readonly Color NeonCyan = Color.FromArgb(0, 229, 255);
        private readonly Color TextPrimary = Color.FromArgb(245, 247, 255);

        private Color ringColor = Color.FromArgb(255, 106, 0);
        private string badgeText = "";
        private bool showPing = true;
        private bool lockedPos = false;
        private bool snapToEdge = true;
        private bool autoDim = true;
        private double baseOpacity = 0.88;
        private float flashLevel = 0f;

        private bool mouseIsDown = false;
        private bool isDragging = false;
        private Point dragStartScreen;
        private Point formStartLoc;
        private DateTime lastClickUtc = DateTime.MinValue;

        private System.Windows.Forms.Timer dimTimer;
        private System.Windows.Forms.Timer flashTimer;
        private ContextMenuStrip bubbleMenu;
        private ToolStripMenuItem menuLock;

        public event Action KickRequested;
        public event Action DashboardRequested;
        public event Action<bool> LockChanged;
        public event Action HideBubbleRequested;
        public event Action<Point> PositionSaved;

        public FloatingBubbleForm()
        {
            this.FormBorderStyle = FormBorderStyle.None;
            this.ShowInTaskbar = false;
            this.TopMost = true;
            this.StartPosition = FormStartPosition.Manual;
            this.BackColor = BgObsidian;
            this.DoubleBuffered = true;
            this.Cursor = Cursors.Hand;

            dimTimer = new System.Windows.Forms.Timer();
            dimTimer.Interval = 4000;
            dimTimer.Tick += delegate
            {
                dimTimer.Stop();
                if (autoDim && this.Visible && !mouseIsDown)
                {
                    this.Opacity = Math.Max(0.20, baseOpacity * 0.45);
                }
            };

            flashTimer = new System.Windows.Forms.Timer();
            flashTimer.Interval = 30;
            flashTimer.Tick += delegate
            {
                flashLevel -= 0.12f;
                if (flashLevel <= 0f)
                {
                    flashLevel = 0f;
                    flashTimer.Stop();
                }
                this.Invalidate();
            };

            bubbleMenu = new ContextMenuStrip();
            bubbleMenu.BackColor = Color.FromArgb(19, 21, 32);
            bubbleMenu.ForeColor = TextPrimary;
            bubbleMenu.Items.Add(new ToolStripMenuItem("⚡ Kick Now (Instant Burst)", null, delegate
            {
                TriggerFlash();
                if (KickRequested != null) KickRequested();
            }));
            bubbleMenu.Items.Add(new ToolStripMenuItem("Show / Hide Dashboard", null, delegate
            {
                if (DashboardRequested != null) DashboardRequested();
            }));
            menuLock = new ToolStripMenuItem("Lock Bubble Position", null, delegate
            {
                lockedPos = !lockedPos;
                menuLock.Checked = lockedPos;
                this.Invalidate();
                if (LockChanged != null) LockChanged(lockedPos);
            });
            bubbleMenu.Items.Add(menuLock);
            bubbleMenu.Items.Add(new ToolStripSeparator());
            bubbleMenu.Items.Add(new ToolStripMenuItem("Hide Floating Bubble", null, delegate
            {
                if (HideBubbleRequested != null) HideBubbleRequested();
            }));
            this.ContextMenuStrip = bubbleMenu;

            this.MouseDown += OnBubbleMouseDown;
            this.MouseMove += OnBubbleMouseMove;
            this.MouseUp += OnBubbleMouseUp;
            this.MouseEnter += delegate { Brighten(); };
            this.MouseLeave += delegate { ScheduleDim(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW (hide from Alt+Tab)
                return cp;
            }
        }

        public void ApplySettings(int sizePx, int opacityPct, bool showPingOpt, bool snapOpt, bool dimOpt, bool lockOpt)
        {
            showPing = showPingOpt;
            snapToEdge = snapOpt;
            autoDim = dimOpt;
            lockedPos = lockOpt;
            baseOpacity = Math.Max(0.25, Math.Min(1.0, opacityPct / 100.0));
            if (menuLock != null) menuLock.Checked = lockedPos;

            if (this.Width != sizePx || this.Height != sizePx)
            {
                this.Size = new Size(sizePx, sizePx);
                using (GraphicsPath gp = new GraphicsPath())
                {
                    gp.AddEllipse(0, 0, sizePx, sizePx);
                    this.Region = new Region(gp);
                }
                ClampToScreen();
            }

            Brighten();
            ScheduleDim();
            this.Invalidate();
        }

        public void SetInitialLocation(int x, int y)
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (x < 0 || y < 0)
            {
                this.Location = new Point(wa.Right - this.Width - 18, wa.Top + (int)(wa.Height * 0.35));
            }
            else
            {
                this.Location = new Point(x, y);
            }
            ClampToScreen();
        }

        public void UpdateTelemetry(Color statusColor, string text, bool pulse)
        {
            ringColor = statusColor;
            badgeText = text;
            if (pulse)
            {
                TriggerFlash();
                Brighten();
                ScheduleDim();
            }
            this.Invalidate();
        }

        public void TriggerFlash()
        {
            flashLevel = 1.0f;
            flashTimer.Start();
            this.Invalidate();
        }

        private void Brighten()
        {
            dimTimer.Stop();
            this.Opacity = baseOpacity;
        }

        private void ScheduleDim()
        {
            dimTimer.Stop();
            if (autoDim && this.Visible)
            {
                dimTimer.Start();
            }
        }

        private void OnBubbleMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Brighten();
            mouseIsDown = true;
            isDragging = false;
            dragStartScreen = Cursor.Position;
            formStartLoc = this.Location;
        }

        private void OnBubbleMouseMove(object sender, MouseEventArgs e)
        {
            if (!mouseIsDown) return;
            Point cur = Cursor.Position;
            int dx = cur.X - dragStartScreen.X;
            int dy = cur.Y - dragStartScreen.Y;
            if (!isDragging && (Math.Abs(dx) > 5 || Math.Abs(dy) > 5))
            {
                isDragging = true;
            }
            if (isDragging && !lockedPos)
            {
                this.Location = new Point(formStartLoc.X + dx, formStartLoc.Y + dy);
                ClampToScreen();
            }
        }

        private void OnBubbleMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            mouseIsDown = false;
            if (isDragging)
            {
                if (!lockedPos)
                {
                    if (snapToEdge) SnapNow();
                    if (PositionSaved != null) PositionSaved(this.Location);
                }
            }
            else
            {
                DateTime now = DateTime.UtcNow;
                if ((now - lastClickUtc).TotalMilliseconds <= 300)
                {
                    lastClickUtc = DateTime.MinValue;
                    if (DashboardRequested != null) DashboardRequested();
                }
                else
                {
                    lastClickUtc = now;
                    TriggerFlash();
                    if (KickRequested != null) KickRequested();
                }
            }
            ScheduleDim();
        }

        private void SnapNow()
        {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int margin = 10;
            int centerX = this.Left + this.Width / 2;
            int targetX = (centerX < wa.Left + wa.Width / 2) ? (wa.Left + margin) : (wa.Right - this.Width - margin);
            this.Location = new Point(targetX, this.Top);
            ClampToScreen();
        }

        public void ClampToScreen()
        {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int nx = Math.Max(wa.Left, Math.Min(wa.Right - this.Width, this.Left));
            int ny = Math.Max(wa.Top, Math.Min(wa.Bottom - this.Height, this.Top));
            this.Location = new Point(nx, ny);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BgObsidian);

            int s = Math.Min(this.Width, this.Height);
            float pad = 3.0f;
            float d = s - pad * 2;

            if (flashLevel > 0.01f)
            {
                int alpha = Math.Min(255, Math.Max(0, (int)(135 * flashLevel)));
                using (SolidBrush fb = new SolidBrush(Color.FromArgb(alpha, 255, 149, 0)))
                {
                    g.FillEllipse(fb, pad, pad, d, d);
                }
            }

            using (Pen glow = new Pen(Color.FromArgb(95, ringColor), 5.0f))
            {
                g.DrawEllipse(glow, pad + 1f, pad + 1f, d - 2f, d - 2f);
            }
            using (Pen ring = new Pen(ringColor, 2.8f))
            {
                g.DrawEllipse(ring, pad, pad, d, d);
            }

            bool hasText = showPing && !string.IsNullOrEmpty(badgeText);
            float cx = s * 0.5f;
            float cy = hasText ? s * 0.39f : s * 0.50f;
            float bs = hasText ? s * 0.42f : s * 0.54f;

            PointF[] boltOuter = BuildBolt(cx, cy, bs);
            PointF[] boltInner = BuildBolt(cx, cy, bs * 0.70f);
            using (SolidBrush b1 = new SolidBrush(NeonOrange)) { g.FillPolygon(b1, boltOuter); }
            using (SolidBrush b2 = new SolidBrush(NeonAmber)) { g.FillPolygon(b2, boltInner); }

            if (hasText)
            {
                float fontSize = Math.Max(6.5f, s * 0.145f);
                using (Font f = new Font("Consolas", fontSize, FontStyle.Bold))
                using (SolidBrush tb = new SolidBrush(TextPrimary))
                {
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(badgeText, f, tb, new RectangleF(2, s * 0.62f, s - 4, s * 0.28f), sf);
                }
            }

            if (lockedPos)
            {
                float dotR = Math.Max(3.5f, s * 0.08f);
                float dx = cx + (d * 0.5f) * 0.65f - dotR;
                float dy = (s * 0.5f) - (d * 0.5f) * 0.65f - dotR;
                using (SolidBrush lb = new SolidBrush(NeonCyan))
                {
                    g.FillEllipse(lb, dx, dy, dotR * 2, dotR * 2);
                }
            }
        }

        private PointF[] BuildBolt(float cx, float cy, float s)
        {
            return new PointF[]
            {
                new PointF(cx + s * 0.08f, cy - s * 0.50f),
                new PointF(cx - s * 0.34f, cy + s * 0.06f),
                new PointF(cx - s * 0.03f, cy + s * 0.06f),
                new PointF(cx - s * 0.14f, cy + s * 0.50f),
                new PointF(cx + s * 0.34f, cy - s * 0.08f),
                new PointF(cx + s * 0.03f, cy - s * 0.08f)
            };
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
        private const string HUTCH_TARGET_URL = "https://oneapp.hutch.lk";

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

        // Tray & Floating Bubble
        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private ToolStripMenuItem menuKickNow;
        private ToolStripMenuItem menuFloatToggle;
        private ToolStripMenuItem menuToggle;
        private ToolStripMenuItem menuShowHide;
        private ToolStripMenuItem menuStartup;
        private Icon iconIdle;
        private Icon iconFast;
        private Icon iconSlow;
        private Icon iconKick;
        private Icon iconDrop;
        private Icon iconPaused;
        private FloatingBubbleForm floatingBubble;

        // Tabs & Log Overlay
        private Button btnTabDash;
        private Button btnTabBubble;
        private Panel pnlDashTab;
        private Panel pnlBubbleTab;
        private Panel pnlLogOverlay;

        // Dashboard Controls
        private Label lblNetSignal;
        private Button btnPower;
        private Button btnKickNow;
        private Label lblStatus;
        private Label lblPing;
        private Label lblAvg;
        private Label lblOk;
        private Label lblKicks;
        private Label lblDropsSub;
        private Label lblUptime;
        private Panel pnlSparkline;
        private Button btnQuickBubbleToggle;
        private Button btnOpenLog;
        private RichTextBox rtbLog;
        private int logEntryCount = 0;

        // Floating Bubble & Pro Controls
        private CheckBox chkFloatEnabled;
        private TrackBar trkFloatSize;
        private Label lblFloatSizeVal;
        private TrackBar trkFloatOpacity;
        private Label lblFloatOpacityVal;
        private CheckBox chkFloatShowPing;
        private CheckBox chkFloatSnap;
        private CheckBox chkFloatAutoDim;
        private CheckBox chkFloatLock;
        private CheckBox chkPreEmptive;
        private CheckBox chkAutoPause;
        private CheckBox chkStartup;

        private Dictionary<int, Button> intervalButtons = new Dictionary<int, Button>();

        // Settings & Runtime State
        private int intervalSec = 10;
        private bool preEmptiveKick = true;
        private bool autoPause = true;

        private bool floatEnabled = true;
        private int floatSizePx = 58;
        private int floatOpacityPct = 85;
        private bool floatShowPing = true;
        private bool floatSnapEdge = true;
        private bool floatAutoDim = true;
        private bool floatLocked = false;
        private int floatPosX = -1;
        private int floatPosY = -1;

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
        private List<int> pingHistory = new List<int>();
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
            InitFloatingBubble();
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
                using (SolidBrush boltBrush = new SolidBrush(NeonOrange)) { g.FillPolygon(boltBrush, bolt); }
                PointF[] inner = new PointF[]
                {
                    new PointF(17.0f, 9.0f),
                    new PointF(12.2f, 16.5f),
                    new PointF(15.8f, 16.5f),
                    new PointF(14.8f, 22.5f),
                    new PointF(19.8f, 15.5f),
                    new PointF(16.2f, 15.5f)
                };
                using (SolidBrush innerBrush = new SolidBrush(NeonAmber)) { g.FillPolygon(innerBrush, inner); }

                IntPtr hIcon = bmp.GetHicon();
                Icon clone = (Icon)Icon.FromHandle(hIcon).Clone();
                DestroyIcon(hIcon);
                return clone;
            }
        }

        private void InitUI()
        {
            this.Text = "HutchNetBoost PC v2.1 PRO";
            this.Icon = iconIdle;
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.ClientSize = new Size(382, 534);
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
            header.SetBounds(2, 2, 378, 48);
            header.BackColor = BgCardDark;
            header.MouseDown += DragForm_MouseDown;
            this.Controls.Add(header);

            Label lblTitle = new Label();
            lblTitle.Text = "HUTCHNETBOOST";
            lblTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblTitle.ForeColor = NeonOrange;
            lblTitle.SetBounds(14, 5, 155, 21);
            lblTitle.MouseDown += DragForm_MouseDown;
            header.Controls.Add(lblTitle);

            Label lblVer = new Label();
            lblVer.Text = "v2.1 PRO";
            lblVer.Font = new Font("Segoe UI", 7.3f, FontStyle.Bold);
            lblVer.ForeColor = NeonOrangeBright;
            lblVer.BackColor = Color.FromArgb(28, 31, 46);
            lblVer.TextAlign = ContentAlignment.MiddleCenter;
            lblVer.SetBounds(172, 8, 58, 17);
            lblVer.MouseDown += DragForm_MouseDown;
            header.Controls.Add(lblVer);

            lblNetSignal = new Label();
            lblNetSignal.Text = "NET: CHECKING...";
            lblNetSignal.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            lblNetSignal.ForeColor = NeonCyan;
            lblNetSignal.SetBounds(15, 28, 280, 15);
            lblNetSignal.MouseDown += DragForm_MouseDown;
            header.Controls.Add(lblNetSignal);

            Button btnMin = MakeHeaderBtn("—", 308, TextSecondary);
            btnMin.Click += delegate { HideToTray(); };
            header.Controls.Add(btnMin);

            Button btnClose = MakeHeaderBtn("×", 342, NeonRed);
            btnClose.Click += delegate { ExitApp(); };
            header.Controls.Add(btnClose);

            // Neon 2-Tab Navigation Bar
            btnTabDash = new Button();
            btnTabDash.Text = "⚡ DASHBOARD";
            btnTabDash.SetBounds(14, 56, 174, 28);
            btnTabDash.FlatStyle = FlatStyle.Flat;
            btnTabDash.FlatAppearance.BorderSize = 1;
            btnTabDash.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            btnTabDash.Cursor = Cursors.Hand;
            btnTabDash.Click += delegate { SwitchTab(0); };
            this.Controls.Add(btnTabDash);

            btnTabBubble = new Button();
            btnTabBubble.Text = "◎ FLOATING BUBBLE & PRO";
            btnTabBubble.SetBounds(194, 56, 174, 28);
            btnTabBubble.FlatStyle = FlatStyle.Flat;
            btnTabBubble.FlatAppearance.BorderSize = 1;
            btnTabBubble.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            btnTabBubble.Cursor = Cursors.Hand;
            btnTabBubble.Click += delegate { SwitchTab(1); };
            this.Controls.Add(btnTabBubble);

            // Tab Panels
            pnlDashTab = new Panel();
            pnlDashTab.SetBounds(2, 88, 378, 442);
            pnlDashTab.BackColor = BgObsidian;
            this.Controls.Add(pnlDashTab);

            pnlBubbleTab = new Panel();
            pnlBubbleTab.SetBounds(2, 88, 378, 442);
            pnlBubbleTab.BackColor = BgObsidian;
            pnlBubbleTab.Visible = false;
            this.Controls.Add(pnlBubbleTab);

            // Collapsible Telemetry Log Overlay Drawer (Hidden by Default)
            BuildLogOverlayPanel();
            BuildDashboardTab();
            BuildBubbleAndProTab();
            SwitchTab(0);
            RefreshIntervalUI();
        }

        private void BuildLogOverlayPanel()
        {
            pnlLogOverlay = new Panel();
            pnlLogOverlay.SetBounds(12, 56, 358, 466);
            pnlLogOverlay.BackColor = BgCardDark;
            pnlLogOverlay.Visible = false;
            pnlLogOverlay.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(NeonOrange, 1.5f))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, pnlLogOverlay.Width - 1, pnlLogOverlay.Height - 1);
                }
            };
            this.Controls.Add(pnlLogOverlay);

            Label lblLogTitle = new Label();
            lblLogTitle.Text = ">_ LIVE TELEMETRY LOG";
            lblLogTitle.Font = new Font("Consolas", 9f, FontStyle.Bold);
            lblLogTitle.ForeColor = NeonOrange;
            lblLogTitle.SetBounds(12, 11, 200, 18);
            pnlLogOverlay.Controls.Add(lblLogTitle);

            Button btnClear = new Button();
            btnClear.Text = "CLEAR";
            btnClear.SetBounds(246, 7, 58, 25);
            btnClear.FlatStyle = FlatStyle.Flat;
            btnClear.FlatAppearance.BorderSize = 1;
            btnClear.FlatAppearance.BorderColor = BorderSubtle;
            btnClear.BackColor = Color.FromArgb(26, 29, 43);
            btnClear.ForeColor = TextSecondary;
            btnClear.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            btnClear.Cursor = Cursors.Hand;
            btnClear.Click += delegate
            {
                rtbLog.Clear();
                logEntryCount = 0;
                UpdateLogButtonLabel();
            };
            pnlLogOverlay.Controls.Add(btnClear);

            Button btnCloseLog = new Button();
            btnCloseLog.Text = "×";
            btnCloseLog.SetBounds(310, 7, 36, 25);
            btnCloseLog.FlatStyle = FlatStyle.Flat;
            btnCloseLog.FlatAppearance.BorderSize = 1;
            btnCloseLog.FlatAppearance.BorderColor = BorderSubtle;
            btnCloseLog.BackColor = Color.FromArgb(32, 20, 26);
            btnCloseLog.ForeColor = TextPrimary;
            btnCloseLog.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            btnCloseLog.Cursor = Cursors.Hand;
            btnCloseLog.Click += delegate { pnlLogOverlay.Visible = false; };
            pnlLogOverlay.Controls.Add(btnCloseLog);

            rtbLog = new RichTextBox();
            rtbLog.SetBounds(10, 40, 338, 416);
            rtbLog.BackColor = BgObsidian;
            rtbLog.ForeColor = TextMuted;
            rtbLog.BorderStyle = BorderStyle.FixedSingle;
            rtbLog.Font = new Font("Consolas", 8f);
            rtbLog.ReadOnly = true;
            rtbLog.WordWrap = false;
            rtbLog.ScrollBars = RichTextBoxScrollBars.Vertical;
            pnlLogOverlay.Controls.Add(rtbLog);
        }

        private void BuildDashboardTab()
        {
            // Power + Instant Kick Row
            btnPower = new Button();
            btnPower.SetBounds(12, 4, 232, 44);
            btnPower.FlatStyle = FlatStyle.Flat;
            btnPower.FlatAppearance.BorderSize = 2;
            btnPower.FlatAppearance.BorderColor = NeonOrange;
            btnPower.BackColor = Color.FromArgb(26, 16, 12);
            btnPower.ForeColor = TextPrimary;
            btnPower.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            btnPower.Text = "START BOOST";
            btnPower.Cursor = Cursors.Hand;
            btnPower.Click += delegate { ToggleBoost(); };
            pnlDashTab.Controls.Add(btnPower);

            btnKickNow = new Button();
            btnKickNow.SetBounds(250, 4, 114, 44);
            btnKickNow.FlatStyle = FlatStyle.Flat;
            btnKickNow.FlatAppearance.BorderSize = 2;
            btnKickNow.FlatAppearance.BorderColor = NeonOrangeBright;
            btnKickNow.BackColor = Color.FromArgb(40, 22, 8);
            btnKickNow.ForeColor = NeonOrangeBright;
            btnKickNow.Font = new Font("Segoe UI", 9.2f, FontStyle.Bold);
            btnKickNow.Text = "⚡ KICK NOW";
            btnKickNow.Cursor = Cursors.Hand;
            btnKickNow.Click += delegate { TriggerManualKick(); };
            pnlDashTab.Controls.Add(btnKickNow);

            lblStatus = new Label();
            lblStatus.SetBounds(12, 54, 352, 18);
            lblStatus.TextAlign = ContentAlignment.MiddleCenter;
            lblStatus.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            lblStatus.ForeColor = TextSecondary;
            lblStatus.Text = "● IDLE / READY";
            pnlDashTab.Controls.Add(lblStatus);

            // 4 Stat Cards
            int cardY = 78;
            lblPing = AddStatCard(pnlDashTab, "PING", "-- ms", NeonOrangeBright, 12, cardY, 88, out lblAvg);
            lblAvg.Text = "AVG --";

            Label d1;
            lblOk = AddStatCard(pnlDashTab, "OK", "0", NeonGreen, 105, cardY, 74, out d1);
            d1.Text = "HITS";

            lblKicks = AddStatCard(pnlDashTab, "KICKS", "0", NeonRed, 184, cardY, 74, out lblDropsSub);
            lblDropsSub.Text = "0 DRP";

            Label d3;
            lblUptime = AddStatCard(pnlDashTab, "UPTIME", "00:00:00", NeonCyan, 263, cardY, 101, out d3);
            lblUptime.Font = new Font("Consolas", 10.5f, FontStyle.Bold);
            d3.Text = "ACTIVE";

            // Live Latency Sparkline Card
            Panel sparkCard = MakeCard(12, 148, 352, 96);
            sparkCard.BackColor = BgCardDark;
            pnlDashTab.Controls.Add(sparkCard);

            Label lblSparkHead = new Label();
            lblSparkHead.Text = "LIVE LATENCY WAVEFORM";
            lblSparkHead.Font = new Font("Segoe UI", 7.6f, FontStyle.Bold);
            lblSparkHead.ForeColor = NeonOrange;
            lblSparkHead.SetBounds(10, 6, 200, 15);
            sparkCard.Controls.Add(lblSparkHead);

            pnlSparkline = new Panel();
            pnlSparkline.SetBounds(8, 24, 336, 66);
            pnlSparkline.BackColor = BgCardDark;
            pnlSparkline.Paint += PaintSparkline;
            sparkCard.Controls.Add(pnlSparkline);

            // Interval Card (3s Game, 5s Max, 10s, 20s Eco)
            Panel intCard = MakeCard(12, 254, 352, 58);
            pnlDashTab.Controls.Add(intCard);

            Label lblIntHead = new Label();
            lblIntHead.Text = "PULSE INTERVAL";
            lblIntHead.Font = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            lblIntHead.ForeColor = NeonOrange;
            lblIntHead.SetBounds(10, 6, 160, 14);
            intCard.Controls.Add(lblIntHead);

            int[] ints = new int[] { 3, 5, 10, 20 };
            string[] intLabels = new string[] { "3s (Game)", "5s (Max)", "10s ★", "20s (Eco)" };
            int ix = 10;
            for (int i = 0; i < ints.Length; i++)
            {
                int secVal = ints[i];
                Button b = new Button();
                b.Text = intLabels[i];
                b.SetBounds(ix, 24, 80, 26);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;
                b.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
                b.Cursor = Cursors.Hand;
                b.Click += delegate
                {
                    intervalSec = secVal;
                    RefreshIntervalUI();
                    SaveConfig();
                };
                intervalButtons[secVal] = b;
                intCard.Controls.Add(b);
                ix += 84;
            }

            // Quick Floating Bubble Strip
            Panel bubbleStrip = MakeCard(12, 322, 352, 46);
            pnlDashTab.Controls.Add(bubbleStrip);

            Label lblQuickB = new Label();
            lblQuickB.Text = "FLOATING KICK BUBBLE";
            lblQuickB.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            lblQuickB.ForeColor = TextPrimary;
            lblQuickB.SetBounds(12, 14, 155, 18);
            bubbleStrip.Controls.Add(lblQuickB);

            btnQuickBubbleToggle = new Button();
            btnQuickBubbleToggle.SetBounds(172, 9, 78, 28);
            btnQuickBubbleToggle.FlatStyle = FlatStyle.Flat;
            btnQuickBubbleToggle.FlatAppearance.BorderSize = 1;
            btnQuickBubbleToggle.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
            btnQuickBubbleToggle.Cursor = Cursors.Hand;
            btnQuickBubbleToggle.Click += delegate
            {
                floatEnabled = !floatEnabled;
                if (chkFloatEnabled != null) chkFloatEnabled.Checked = floatEnabled;
                SyncFloatingBubble();
                SaveConfig();
            };
            bubbleStrip.Controls.Add(btnQuickBubbleToggle);

            Button btnCfgBubble = new Button();
            btnCfgBubble.Text = "Customize →";
            btnCfgBubble.SetBounds(256, 9, 86, 28);
            btnCfgBubble.FlatStyle = FlatStyle.Flat;
            btnCfgBubble.FlatAppearance.BorderSize = 1;
            btnCfgBubble.FlatAppearance.BorderColor = BorderSubtle;
            btnCfgBubble.BackColor = Color.FromArgb(26, 29, 43);
            btnCfgBubble.ForeColor = NeonOrangeBright;
            btnCfgBubble.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
            btnCfgBubble.Cursor = Cursors.Hand;
            btnCfgBubble.Click += delegate { SwitchTab(1); };
            bubbleStrip.Controls.Add(btnCfgBubble);

            // Compact Live Telemetry Log Drawer Button (Hidden Log by Default)
            btnOpenLog = new Button();
            btnOpenLog.SetBounds(12, 378, 352, 40);
            btnOpenLog.FlatStyle = FlatStyle.Flat;
            btnOpenLog.FlatAppearance.BorderSize = 1;
            btnOpenLog.FlatAppearance.BorderColor = Color.FromArgb(75, 255, 106, 0);
            btnOpenLog.BackColor = BgCardDark;
            btnOpenLog.ForeColor = TextPrimary;
            btnOpenLog.Font = new Font("Consolas", 8.8f, FontStyle.Bold);
            btnOpenLog.TextAlign = ContentAlignment.MiddleCenter;
            btnOpenLog.Cursor = Cursors.Hand;
            btnOpenLog.Click += delegate
            {
                pnlLogOverlay.BringToFront();
                pnlLogOverlay.Visible = true;
            };
            pnlDashTab.Controls.Add(btnOpenLog);
            UpdateLogButtonLabel();

            Label lblFoot = new Label();
            lblFoot.Text = "Hutch 4G Anti-Lag Engine • Parallel Dual-Probe Watchdog";
            lblFoot.Font = new Font("Segoe UI", 7.1f);
            lblFoot.ForeColor = TextMuted;
            lblFoot.TextAlign = ContentAlignment.MiddleCenter;
            lblFoot.SetBounds(12, 422, 352, 15);
            pnlDashTab.Controls.Add(lblFoot);
        }

        private void BuildBubbleAndProTab()
        {
            // Floating Screen Kick Bubble Card
            Panel bubbleCard = MakeCard(12, 4, 352, 248);
            pnlBubbleTab.Controls.Add(bubbleCard);

            Label lblBHead = new Label();
            lblBHead.Text = "FLOATING ON-SCREEN KICK BUBBLE";
            lblBHead.Font = new Font("Segoe UI", 8.1f, FontStyle.Bold);
            lblBHead.ForeColor = NeonOrange;
            lblBHead.SetBounds(12, 7, 280, 15);
            bubbleCard.Controls.Add(lblBHead);

            chkFloatEnabled = new CheckBox();
            chkFloatEnabled.Text = "Show Floating Kick Bubble Over All Windows";
            chkFloatEnabled.ForeColor = TextPrimary;
            chkFloatEnabled.Font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
            chkFloatEnabled.SetBounds(12, 26, 326, 20);
            chkFloatEnabled.Checked = floatEnabled;
            chkFloatEnabled.CheckedChanged += delegate
            {
                floatEnabled = chkFloatEnabled.Checked;
                SyncFloatingBubble();
                SaveConfig();
            };
            bubbleCard.Controls.Add(chkFloatEnabled);

            Label lblGestures = new Label();
            lblGestures.Text = "Click: Kick  •  Drag: Move  •  Double-Click: Dashboard  •  Right-Click: Menu";
            lblGestures.Font = new Font("Segoe UI", 7.0f);
            lblGestures.ForeColor = TextMuted;
            lblGestures.SetBounds(12, 47, 332, 14);
            bubbleCard.Controls.Add(lblGestures);

            // Size TrackBar
            Label lblSizeTitle = new Label();
            lblSizeTitle.Text = "Bubble Size";
            lblSizeTitle.Font = new Font("Segoe UI", 8.1f, FontStyle.Bold);
            lblSizeTitle.ForeColor = TextPrimary;
            lblSizeTitle.SetBounds(12, 67, 160, 15);
            bubbleCard.Controls.Add(lblSizeTitle);

            lblFloatSizeVal = new Label();
            lblFloatSizeVal.Text = floatSizePx + " px";
            lblFloatSizeVal.Font = new Font("Segoe UI", 8.1f, FontStyle.Bold);
            lblFloatSizeVal.ForeColor = NeonOrangeBright;
            lblFloatSizeVal.TextAlign = ContentAlignment.MiddleRight;
            lblFloatSizeVal.SetBounds(260, 67, 80, 15);
            bubbleCard.Controls.Add(lblFloatSizeVal);

            trkFloatSize = new TrackBar();
            trkFloatSize.Minimum = 44;
            trkFloatSize.Maximum = 84;
            trkFloatSize.Value = Math.Max(44, Math.Min(84, floatSizePx));
            trkFloatSize.TickStyle = TickStyle.None;
            trkFloatSize.BackColor = BgCard;
            trkFloatSize.SetBounds(10, 83, 332, 24);
            trkFloatSize.Scroll += delegate
            {
                floatSizePx = trkFloatSize.Value;
                lblFloatSizeVal.Text = floatSizePx + " px";
                SyncFloatingBubble();
                SaveConfig();
            };
            bubbleCard.Controls.Add(trkFloatSize);

            // Opacity TrackBar
            Label lblOpTitle = new Label();
            lblOpTitle.Text = "Bubble Opacity";
            lblOpTitle.Font = new Font("Segoe UI", 8.1f, FontStyle.Bold);
            lblOpTitle.ForeColor = TextPrimary;
            lblOpTitle.SetBounds(12, 111, 160, 15);
            bubbleCard.Controls.Add(lblOpTitle);

            lblFloatOpacityVal = new Label();
            lblFloatOpacityVal.Text = floatOpacityPct + "%";
            lblFloatOpacityVal.Font = new Font("Segoe UI", 8.1f, FontStyle.Bold);
            lblFloatOpacityVal.ForeColor = NeonOrangeBright;
            lblFloatOpacityVal.TextAlign = ContentAlignment.MiddleRight;
            lblFloatOpacityVal.SetBounds(260, 111, 80, 15);
            bubbleCard.Controls.Add(lblFloatOpacityVal);

            trkFloatOpacity = new TrackBar();
            trkFloatOpacity.Minimum = 25;
            trkFloatOpacity.Maximum = 100;
            trkFloatOpacity.Value = Math.Max(25, Math.Min(100, floatOpacityPct));
            trkFloatOpacity.TickStyle = TickStyle.None;
            trkFloatOpacity.BackColor = BgCard;
            trkFloatOpacity.SetBounds(10, 127, 332, 24);
            trkFloatOpacity.Scroll += delegate
            {
                floatOpacityPct = trkFloatOpacity.Value;
                lblFloatOpacityVal.Text = floatOpacityPct + "%";
                SyncFloatingBubble();
                SaveConfig();
            };
            bubbleCard.Controls.Add(trkFloatOpacity);

            // 2x2 Grid of Bubble Smart Toggles
            chkFloatShowPing = new CheckBox();
            chkFloatShowPing.Text = "Show Live Ping (ms)";
            chkFloatShowPing.ForeColor = TextSecondary;
            chkFloatShowPing.Font = new Font("Segoe UI", 8.0f);
            chkFloatShowPing.SetBounds(12, 157, 162, 20);
            chkFloatShowPing.Checked = floatShowPing;
            chkFloatShowPing.CheckedChanged += delegate { floatShowPing = chkFloatShowPing.Checked; SyncFloatingBubble(); SaveConfig(); };
            bubbleCard.Controls.Add(chkFloatShowPing);

            chkFloatSnap = new CheckBox();
            chkFloatSnap.Text = "Auto-Snap to Edge";
            chkFloatSnap.ForeColor = TextSecondary;
            chkFloatSnap.Font = new Font("Segoe UI", 8.0f);
            chkFloatSnap.SetBounds(178, 157, 162, 20);
            chkFloatSnap.Checked = floatSnapEdge;
            chkFloatSnap.CheckedChanged += delegate { floatSnapEdge = chkFloatSnap.Checked; SyncFloatingBubble(); SaveConfig(); };
            bubbleCard.Controls.Add(chkFloatSnap);

            chkFloatAutoDim = new CheckBox();
            chkFloatAutoDim.Text = "Auto-Dim Stealth";
            chkFloatAutoDim.ForeColor = TextSecondary;
            chkFloatAutoDim.Font = new Font("Segoe UI", 8.0f);
            chkFloatAutoDim.SetBounds(12, 181, 162, 20);
            chkFloatAutoDim.Checked = floatAutoDim;
            chkFloatAutoDim.CheckedChanged += delegate { floatAutoDim = chkFloatAutoDim.Checked; SyncFloatingBubble(); SaveConfig(); };
            bubbleCard.Controls.Add(chkFloatAutoDim);

            chkFloatLock = new CheckBox();
            chkFloatLock.Text = "Lock Position";
            chkFloatLock.ForeColor = TextSecondary;
            chkFloatLock.Font = new Font("Segoe UI", 8.0f);
            chkFloatLock.SetBounds(178, 181, 162, 20);
            chkFloatLock.Checked = floatLocked;
            chkFloatLock.CheckedChanged += delegate { floatLocked = chkFloatLock.Checked; SyncFloatingBubble(); SaveConfig(); };
            bubbleCard.Controls.Add(chkFloatLock);

            Button btnResetPos = new Button();
            btnResetPos.Text = "↺ Reset Bubble Position to Screen Edge";
            btnResetPos.SetBounds(12, 210, 328, 28);
            btnResetPos.FlatStyle = FlatStyle.Flat;
            btnResetPos.FlatAppearance.BorderSize = 1;
            btnResetPos.FlatAppearance.BorderColor = BorderSubtle;
            btnResetPos.BackColor = Color.FromArgb(26, 29, 43);
            btnResetPos.ForeColor = TextSecondary;
            btnResetPos.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            btnResetPos.Cursor = Cursors.Hand;
            btnResetPos.Click += delegate
            {
                floatPosX = -1;
                floatPosY = -1;
                if (floatingBubble != null) floatingBubble.SetInitialLocation(-1, -1);
                SaveConfig();
            };
            bubbleCard.Controls.Add(btnResetPos);

            // Engine & PC Pro Tools Card
            Panel proCard = MakeCard(12, 260, 352, 174);
            pnlBubbleTab.Controls.Add(proCard);

            Label lblProHead = new Label();
            lblProHead.Text = "ENGINE OPTIONS & WINDOWS PRO TOOLS";
            lblProHead.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            lblProHead.ForeColor = NeonOrange;
            lblProHead.SetBounds(12, 8, 280, 15);
            proCard.Controls.Add(lblProHead);

            chkPreEmptive = new CheckBox();
            chkPreEmptive.Text = "Pre-Emptive Anti-Lag Kick (Ping > 600ms)";
            chkPreEmptive.ForeColor = TextPrimary;
            chkPreEmptive.Font = new Font("Segoe UI", 8.3f, FontStyle.Bold);
            chkPreEmptive.SetBounds(12, 30, 326, 21);
            chkPreEmptive.Checked = preEmptiveKick;
            chkPreEmptive.CheckedChanged += delegate { preEmptiveKick = chkPreEmptive.Checked; SaveConfig(); };
            proCard.Controls.Add(chkPreEmptive);

            chkAutoPause = new CheckBox();
            chkAutoPause.Text = "Smart Auto-Pause When Offline";
            chkAutoPause.ForeColor = TextSecondary;
            chkAutoPause.Font = new Font("Segoe UI", 8.2f);
            chkAutoPause.SetBounds(12, 54, 326, 21);
            chkAutoPause.Checked = autoPause;
            chkAutoPause.CheckedChanged += delegate { autoPause = chkAutoPause.Checked; SaveConfig(); };
            proCard.Controls.Add(chkAutoPause);

            chkStartup = new CheckBox();
            chkStartup.Text = "Start Automatically with Windows";
            chkStartup.ForeColor = TextSecondary;
            chkStartup.Font = new Font("Segoe UI", 8.2f);
            chkStartup.SetBounds(12, 78, 326, 21);
            chkStartup.Checked = IsStartupEnabled();
            chkStartup.CheckedChanged += delegate
            {
                SetStartupEnabled(chkStartup.Checked);
                if (menuStartup != null) menuStartup.Checked = chkStartup.Checked;
            };
            proCard.Controls.Add(chkStartup);

            Button btnFlushDns = new Button();
            btnFlushDns.Text = "↻ Flush DNS Cache";
            btnFlushDns.SetBounds(12, 114, 160, 38);
            btnFlushDns.FlatStyle = FlatStyle.Flat;
            btnFlushDns.FlatAppearance.BorderSize = 1;
            btnFlushDns.FlatAppearance.BorderColor = BorderSubtle;
            btnFlushDns.BackColor = Color.FromArgb(26, 29, 43);
            btnFlushDns.ForeColor = NeonOrangeBright;
            btnFlushDns.Font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
            btnFlushDns.Cursor = Cursors.Hand;
            btnFlushDns.Click += delegate { FlushDnsCache(); };
            proCard.Controls.Add(btnFlushDns);

            Button btnRouterUi = new Button();
            btnRouterUi.Text = "● Open Router UI";
            btnRouterUi.SetBounds(180, 114, 160, 38);
            btnRouterUi.FlatStyle = FlatStyle.Flat;
            btnRouterUi.FlatAppearance.BorderSize = 1;
            btnRouterUi.FlatAppearance.BorderColor = BorderSubtle;
            btnRouterUi.BackColor = Color.FromArgb(26, 29, 43);
            btnRouterUi.ForeColor = NeonCyan;
            btnRouterUi.Font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
            btnRouterUi.Cursor = Cursors.Hand;
            btnRouterUi.Click += delegate { OpenRouterGateway(); };
            proCard.Controls.Add(btnRouterUi);
        }

        private void SwitchTab(int idx)
        {
            if (pnlLogOverlay != null) pnlLogOverlay.Visible = false;
            pnlDashTab.Visible = (idx == 0);
            pnlBubbleTab.Visible = (idx == 1);

            btnTabDash.BackColor = (idx == 0) ? NeonOrange : Color.FromArgb(26, 29, 43);
            btnTabDash.ForeColor = (idx == 0) ? BgObsidian : TextSecondary;
            btnTabDash.FlatAppearance.BorderColor = (idx == 0) ? NeonOrangeBright : BorderSubtle;

            btnTabBubble.BackColor = (idx == 1) ? NeonOrange : Color.FromArgb(26, 29, 43);
            btnTabBubble.ForeColor = (idx == 1) ? BgObsidian : TextSecondary;
            btnTabBubble.FlatAppearance.BorderColor = (idx == 1) ? NeonOrangeBright : BorderSubtle;
        }

        private void UpdateLogButtonLabel()
        {
            if (btnOpenLog != null)
            {
                btnOpenLog.Text = ">_  LIVE TELEMETRY LOG  [" + logEntryCount + "]   ▲";
            }
        }

        private void InitFloatingBubble()
        {
            floatingBubble = new FloatingBubbleForm();
            floatingBubble.ApplySettings(floatSizePx, floatOpacityPct, floatShowPing, floatSnapEdge, floatAutoDim, floatLocked);
            floatingBubble.SetInitialLocation(floatPosX, floatPosY);

            floatingBubble.KickRequested += delegate { TriggerManualKick(); };
            floatingBubble.DashboardRequested += delegate { ToggleVisibility(); };
            floatingBubble.LockChanged += delegate(bool locked)
            {
                floatLocked = locked;
                if (chkFloatLock != null) chkFloatLock.Checked = locked;
                SaveConfig();
            };
            floatingBubble.HideBubbleRequested += delegate
            {
                floatEnabled = false;
                if (chkFloatEnabled != null) chkFloatEnabled.Checked = false;
                SyncFloatingBubble();
                SaveConfig();
            };
            floatingBubble.PositionSaved += delegate(Point pt)
            {
                floatPosX = pt.X;
                floatPosY = pt.Y;
                SaveConfig();
            };

            SyncFloatingBubble();
        }

        private void SyncFloatingBubble()
        {
            if (floatingBubble != null)
            {
                floatingBubble.ApplySettings(floatSizePx, floatOpacityPct, floatShowPing, floatSnapEdge, floatAutoDim, floatLocked);
                if (floatEnabled)
                {
                    if (!floatingBubble.Visible) floatingBubble.Show();
                }
                else
                {
                    if (floatingBubble.Visible) floatingBubble.Hide();
                }
            }
            if (menuFloatToggle != null) menuFloatToggle.Checked = floatEnabled;
            if (btnQuickBubbleToggle != null)
            {
                btnQuickBubbleToggle.Text = floatEnabled ? "● ON" : "○ OFF";
                btnQuickBubbleToggle.BackColor = floatEnabled ? Color.FromArgb(14, 38, 28) : Color.FromArgb(26, 29, 43);
                btnQuickBubbleToggle.ForeColor = floatEnabled ? NeonGreen : TextSecondary;
                btnQuickBubbleToggle.FlatAppearance.BorderColor = floatEnabled ? NeonGreen : BorderSubtle;
            }
        }

        private void PaintSparkline(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = pnlSparkline.Width;
            int h = pnlSparkline.Height;
            g.Clear(BgCardDark);

            using (Pen gp = new Pen(Color.FromArgb(34, 38, 58), 1f))
            {
                g.DrawLine(gp, 2, 8, w - 4, 8);
                g.DrawLine(gp, 2, h / 2, w - 4, h / 2);
                g.DrawLine(gp, 2, h - 8, w - 4, h - 8);
            }

            if (pingHistory.Count == 0)
            {
                using (Font f = new Font("Segoe UI", 7.8f))
                using (SolidBrush b = new SolidBrush(TextMuted))
                {
                    g.DrawString("Waiting for live latency telemetry...", f, b, 6, h / 2 - 7);
                }
                return;
            }

            int maxVal = 250;
            int minVal = int.MaxValue;
            for (int i = 0; i < pingHistory.Count; i++)
            {
                if (pingHistory[i] > maxVal) maxVal = pingHistory[i];
                if (pingHistory[i] > 0 && pingHistory[i] < minVal) minVal = pingHistory[i];
            }
            if (minVal == int.MaxValue) minVal = 0;

            int latest = pingHistory[pingHistory.Count - 1];
            Color accent = (latest == 0) ? NeonRed : (latest > 600 ? NeonOrangeBright : (latest > 350 ? NeonAmber : NeonGreen));

            float padL = 4f, padR = 8f, padT = 14f, padB = 8f;
            float cw = Math.Max(1f, w - padL - padR);
            float ch = Math.Max(1f, h - padT - padB);
            int n = pingHistory.Count;
            PointF[] pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float x = (n > 1) ? (padL + i * (cw / (n - 1))) : (padL + cw * 0.5f);
                float v = Math.Min(maxVal, Math.Max(0, pingHistory[i]));
                float y = h - padB - (v / maxVal) * ch;
                pts[i] = new PointF(x, y);
            }

            if (n > 1)
            {
                using (GraphicsPath fill = new GraphicsPath())
                {
                    fill.AddLine(pts[0].X, h - padB, pts[0].X, pts[0].Y);
                    fill.AddLines(pts);
                    fill.AddLine(pts[n - 1].X, pts[n - 1].Y, pts[n - 1].X, h - padB);
                    fill.CloseFigure();
                    using (LinearGradientBrush lgb = new LinearGradientBrush(
                        new RectangleF(0, padT, w, ch + 2),
                        Color.FromArgb(65, accent),
                        Color.FromArgb(0, accent),
                        LinearGradientMode.Vertical))
                    {
                        g.FillPath(lgb, fill);
                    }
                }
                using (Pen lp = new Pen(accent, 2.2f))
                {
                    g.DrawLines(lp, pts);
                }
            }

            PointF last = pts[n - 1];
            using (SolidBrush gb = new SolidBrush(Color.FromArgb(95, accent)))
            {
                g.FillEllipse(gb, last.X - 5, last.Y - 5, 10, 10);
            }
            using (SolidBrush cb = new SolidBrush(accent))
            {
                g.FillEllipse(cb, last.X - 2.5f, last.Y - 2.5f, 5, 5);
            }

            using (Font f = new Font("Consolas", 7.0f))
            using (SolidBrush tb = new SolidBrush(TextMuted))
            {
                g.DrawString("PEAK " + maxVal + "ms • MIN " + minVal + "ms", f, tb, 4, 1);
            }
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

        private Label AddStatCard(Control parent, string title, string val, Color valColor, int x, int y, int w, out Label subLbl)
        {
            Panel card = MakeCard(x, y, w, 62);
            parent.Controls.Add(card);

            Label t = new Label();
            t.Text = title;
            t.Font = new Font("Segoe UI", 7f, FontStyle.Bold);
            t.ForeColor = TextMuted;
            t.SetBounds(8, 5, w - 12, 13);
            card.Controls.Add(t);

            Label v = new Label();
            v.Text = val;
            v.Font = new Font("Segoe UI", 11.6f, FontStyle.Bold);
            v.ForeColor = valColor;
            v.SetBounds(8, 20, w - 12, 22);
            card.Controls.Add(v);

            subLbl = new Label();
            subLbl.Font = new Font("Segoe UI", 6.8f);
            subLbl.ForeColor = TextSecondary;
            subLbl.SetBounds(8, 44, w - 12, 13);
            card.Controls.Add(subLbl);

            return v;
        }

        private void InitTray()
        {
            trayMenu = new ContextMenuStrip();
            trayMenu.BackColor = BgCard;
            trayMenu.ForeColor = TextPrimary;

            menuKickNow = new ToolStripMenuItem("⚡ Kick Now (Instant Burst)", null, delegate { TriggerManualKick(); });
            menuFloatToggle = new ToolStripMenuItem("Show Floating Kick Bubble", null, delegate
            {
                floatEnabled = !floatEnabled;
                if (chkFloatEnabled != null) chkFloatEnabled.Checked = floatEnabled;
                SyncFloatingBubble();
                SaveConfig();
            });
            menuFloatToggle.Checked = floatEnabled;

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
            trayMenu.Items.Add(menuFloatToggle);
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
            trayIcon.Text = "HutchNetBoost v2.1 PRO • Starting...";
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

        private void HideToTray() { this.Hide(); }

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

        private void ToggleBoost() { if (isRunning) StopBoost(); else StartBoost(); }

        private void TriggerManualKick()
        {
            if (!isRunning) StartBoost();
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

        private void OnNetworkChanged(object sender, NetworkAvailabilityEventArgs e) { TriggerNetSwitchDebounced(); }
        private void OnNetworkAddressChanged(object sender, EventArgs e) { TriggerNetSwitchDebounced(); }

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
            pingHistory.Clear();
            pnlSparkline.Invalidate();
            stopEvent.Reset();
            ConsumeWakeReason();

            UpdateUiState(EngineStatus.Connecting, 0, "v2.1 Engine ON | Hutch 4G Keep-Alive + Watchdog", false);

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
            UpdateUiState(EngineStatus.Stopped, 0, "Boost stopped by user.", false);
        }

        private void EngineLoop()
        {
            bool wasPaused = false;
            WaitHandle[] waitHandles = new WaitHandle[] { stopEvent, wakeEvent };

            while (isRunning && !isExiting)
            {
                int intSec = intervalSec;
                bool pauseOpt = autoPause;
                bool preOpt = preEmptiveKick;

                if (pauseOpt && !NetworkInterface.GetIsNetworkAvailable())
                {
                    if (!wasPaused)
                    {
                        wasPaused = true;
                        SafeUpdate(EngineStatus.Paused, 0, "PAUSED | Waiting for Wi-Fi or Ethernet", false);
                    }
                    int waitRes = WaitHandle.WaitAny(waitHandles, 5000);
                    if (waitRes == 0 || !isRunning || isExiting) break;
                    ConsumeWakeReason();
                    continue;
                }

                if (wasPaused)
                {
                    wasPaused = false;
                    SafeUpdate(EngineStatus.Connecting, 0, "Network restored -> Instant Wake-Up Burst", false);
                    FireParallelBurst(HUTCH_TARGET_URL, true);
                }

                ProbeResult targetRes;
                ProbeResult netRes;
                RunParallelProbesWithWatchdog(HUTCH_TARGET_URL, "https://clients3.google.com/generate_204", WATCHDOG_TIMEOUT_MS, out targetRes, out netRes);

                if (!isRunning || isExiting) break;

                string hSec = (targetRes.ElapsedMs / 1000.0).ToString("0.00");
                int netMs = (int)netRes.ElapsedMs;
                int sleepSec;

                if (targetRes.Code == 0 && netRes.Code == 0)
                {
                    dropCount++;
                    kickCount++;
                    sleepSec = Math.Min(3, intSec);
                    SafeUpdate(EngineStatus.Drop, 0, "DROP | Hutch: 000 (" + hSec + "s) | Parallel Wake-Up Burst!", true);
                    FireParallelBurst(HUTCH_TARGET_URL, true);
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
                        SafeUpdate(EngineStatus.Kick, effPing, "KICK | Ping " + effPing + "ms (" + hSec + "s) -> Anti-Lag Burst! " + sleepSec + "s", true);
                        FireParallelBurst(HUTCH_TARGET_URL, false);
                    }
                    else if (effPing > 350)
                    {
                        sleepSec = Math.Min(6, intSec);
                        SafeUpdate(EngineStatus.Slow, effPing, "SLOW | Hutch: " + targetRes.Code + " (" + hSec + "s) | Net: " + effPing + "ms | " + sleepSec + "s", false);
                    }
                    else
                    {
                        sleepSec = intSec;
                        SafeUpdate(EngineStatus.Fast, effPing, "FAST | Hutch: " + targetRes.Code + " (" + hSec + "s) | Net: " + effPing + "ms | " + sleepSec + "s", false);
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
                        SafeUpdate(EngineStatus.Kick, -1, "⚡ MANUAL KICK -> Firing 2x Parallel Burst!", true);
                        FireParallelBurst(HUTCH_TARGET_URL, true);
                    }
                    else if (reason == "NET_SWITCH")
                    {
                        SafeUpdate(EngineStatus.Connecting, -1, "Network switch detected -> Instant re-sync", false);
                        FireParallelBurst(HUTCH_TARGET_URL, false);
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
            bool done1 = ev1.WaitOne(Math.Max(1, watchdogMs - (int)sw.ElapsedMilliseconds));
            bool done2 = ev2.WaitOne(Math.Max(1, watchdogMs - (int)sw.ElapsedMilliseconds));

            if (!done1 && req1 != null) { try { req1.Abort(); } catch { } }
            if (!done2 && req2 != null) { try { req2.Abort(); } catch { } }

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
                bool done = evs[i].WaitOne(Math.Max(1, 3400 - (int)sw.ElapsedMilliseconds));
                if (!done && reqs[i] != null) { try { reqs[i].Abort(); } catch { } }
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
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet) return "ETHERNET CONNECTED";
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) return "WI-FI CONNECTED";
                    return nic.Name.ToUpper();
                }
                return "CONNECTED";
            }
            catch { return "ACTIVE"; }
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
                    using (Process p = Process.Start(psi)) { p.WaitForExit(3000); }
                    SafeLog("↻ Windows DNS Cache flushed successfully!", NeonCyan);
                    if (isRunning) SignalWake("MANUAL_KICK");
                }
                catch { SafeLog("DNS Flush failed.", NeonRed); }
            });
        }

        private void OpenRouterGateway()
        {
            try
            {
                string gw = FindDefaultGatewayIp();
                if (string.IsNullOrEmpty(gw)) gw = "192.168.0.1";
                string url = "http://" + gw;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                SafeLog("Opened Router Admin UI -> " + url, NeonCyan);
            }
            catch { SafeLog("Could not open Router UI.", NeonRed); }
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

        private void SafeUpdate(EngineStatus st, int pingMs, string logMsg, bool pulseBubble)
        {
            if (isExiting || this.IsDisposed) return;
            try
            {
                this.BeginInvoke(new Action(delegate { UpdateUiState(st, pingMs, logMsg, pulseBubble); }));
            }
            catch { }
        }

        private void UpdateUiState(EngineStatus st, int pingMs, string logMsg, bool pulseBubble)
        {
            int avg = (okCount > 0) ? (int)(totalNetMs / okCount) : 0;

            if (pingMs >= 0 && (st == EngineStatus.Fast || st == EngineStatus.Slow || st == EngineStatus.Kick || st == EngineStatus.Drop))
            {
                pingHistory.Add(pingMs);
                if (pingHistory.Count > 28) pingHistory.RemoveAt(0);
                pnlSparkline.Invalidate();
            }

            if (pingMs > 0) lblPing.Text = pingMs + " ms";
            else if (st == EngineStatus.Stopped || st == EngineStatus.Drop) lblPing.Text = "-- ms";

            lblAvg.Text = (avg > 0) ? ("AVG " + avg + "ms") : "AVG --";
            lblOk.Text = okCount.ToString();
            lblKicks.Text = kickCount.ToString();
            lblDropsSub.Text = dropCount + " DRP";

            btnPower.Text = isRunning ? "STOP BOOST" : "START BOOST";
            if (menuToggle != null) menuToggle.Text = isRunning ? "Stop Boost" : "Start Boost";

            Color logColor = TextSecondary;
            Color orbColor = NeonOrange;
            string orbText = (pingMs > 0) ? (pingMs + "ms") : "...";
            string tipText = "HutchNetBoost v2.1";

            switch (st)
            {
                case EngineStatus.Stopped:
                    btnPower.FlatAppearance.BorderColor = NeonOrange;
                    btnPower.BackColor = Color.FromArgb(26, 16, 12);
                    lblStatus.Text = "● IDLE / READY";
                    lblStatus.ForeColor = TextSecondary;
                    trayIcon.Icon = iconIdle;
                    this.Icon = iconIdle;
                    tipText = "HutchNetBoost v2.1 • STOPPED";
                    logColor = TextSecondary;
                    orbColor = NeonOrange;
                    orbText = "OFF";
                    break;
                case EngineStatus.Connecting:
                    btnPower.FlatAppearance.BorderColor = NeonOrangeBright;
                    lblStatus.Text = "● CONNECTING...";
                    lblStatus.ForeColor = NeonOrangeBright;
                    trayIcon.Icon = iconIdle;
                    this.Icon = iconIdle;
                    tipText = "HutchNetBoost v2.1 • Connecting...";
                    logColor = NeonOrangeBright;
                    orbColor = NeonOrange;
                    orbText = "...";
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
                    orbColor = NeonGreen;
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
                    orbColor = NeonAmber;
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
                    orbColor = NeonOrangeBright;
                    orbText = "KICK";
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
                    orbColor = NeonRed;
                    orbText = "DROP";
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
                    orbColor = NeonCyan;
                    orbText = "OFF";
                    break;
            }

            if (tipText.Length > 63) tipText = tipText.Substring(0, 63);
            trayIcon.Text = tipText;

            if (floatingBubble != null)
            {
                floatingBubble.UpdateTelemetry(orbColor, orbText, pulseBubble);
            }

            if (!string.IsNullOrEmpty(logMsg))
            {
                AppendLog("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + logMsg, logColor);
            }
        }

        private void AppendLog(string line, Color color)
        {
            if (rtbLog.Lines.Length > 120) rtbLog.Clear();
            rtbLog.SelectionStart = 0;
            rtbLog.SelectionLength = 0;
            rtbLog.SelectionColor = color;
            rtbLog.SelectedText = line + Environment.NewLine;
            rtbLog.SelectionStart = 0;
            rtbLog.ScrollToCaret();
            logEntryCount = Math.Min(120, logEntryCount + 1);
            UpdateLogButtonLabel();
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
                    int parsed;
                    if (k == "interval" && int.TryParse(v, out parsed) && (parsed == 3 || parsed == 5 || parsed == 10 || parsed == 20)) intervalSec = parsed;
                    else if (k == "preemptive") preEmptiveKick = (v == "1");
                    else if (k == "auto_pause") autoPause = (v == "1");
                    else if (k == "float_enabled") floatEnabled = (v == "1");
                    else if (k == "float_size" && int.TryParse(v, out parsed)) floatSizePx = Math.Max(44, Math.Min(84, parsed));
                    else if (k == "float_opacity" && int.TryParse(v, out parsed)) floatOpacityPct = Math.Max(25, Math.Min(100, parsed));
                    else if (k == "float_show_ping") floatShowPing = (v == "1");
                    else if (k == "float_snap") floatSnapEdge = (v == "1");
                    else if (k == "float_autodim") floatAutoDim = (v == "1");
                    else if (k == "float_locked") floatLocked = (v == "1");
                    else if (k == "float_x" && int.TryParse(v, out parsed)) floatPosX = parsed;
                    else if (k == "float_y" && int.TryParse(v, out parsed)) floatPosY = parsed;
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
                    "interval=" + intervalSec,
                    "preemptive=" + (preEmptiveKick ? "1" : "0"),
                    "auto_pause=" + (autoPause ? "1" : "0"),
                    "float_enabled=" + (floatEnabled ? "1" : "0"),
                    "float_size=" + floatSizePx,
                    "float_opacity=" + floatOpacityPct,
                    "float_show_ping=" + (floatShowPing ? "1" : "0"),
                    "float_snap=" + (floatSnapEdge ? "1" : "0"),
                    "float_autodim=" + (floatAutoDim ? "1" : "0"),
                    "float_locked=" + (floatLocked ? "1" : "0"),
                    "float_x=" + floatPosX,
                    "float_y=" + floatPosY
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
            if (floatingBubble != null)
            {
                try { floatingBubble.Close(); floatingBubble.Dispose(); } catch { }
            }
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
                MessageBox.Show("HutchNetBoost PC is already running in your System Tray (bottom-right taskbar).\nRight-click the tray icon -> Exit first before launching v2.1.",
                    "HutchNetBoost PC v2.1 PRO", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
