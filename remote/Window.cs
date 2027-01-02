using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DlssRemote
{
    // The look of the QuestShade installer: same colours, fonts and pictures.
    internal static class Look
    {
        public static readonly Color Bg = Color.FromArgb(11, 11, 13), Text = Color.FromArgb(241, 241, 244), Dim = Color.FromArgb(164, 164, 178), Orange = Color.FromArgb(255, 138, 30), Amber = Color.FromArgb(255, 196, 107), Deep = Color.FromArgb(255, 106, 0), Green = Color.FromArgb(80, 220, 130);
        private static readonly PrivateFontCollection Fonts = new PrivateFontCollection(); private static readonly Dictionary<string, Font> Made = new Dictionary<string, Font>();
        public static FontFamily Display, Body, Semi, Mono;
        [DllImport("gdi32.dll")] private static extern IntPtr AddFontMemResourceEx(IntPtr font, uint size, IntPtr a, ref uint many);
        public static byte[] Res(string name) { using (var s = typeof(Look).Assembly.GetManifestResourceStream(name)) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); } }
        public static void Load()
        {
            foreach (var n in new[] { "SpaceGrotesk-Bold", "Inter-Regular", "Inter-SemiBold", "JetBrainsMono-Medium" })
                try { var b = Res("fonts." + n + ".ttf"); var mem = Marshal.AllocCoTaskMem(b.Length); Marshal.Copy(b, 0, mem, b.Length); Fonts.AddMemoryFont(mem, b.Length); uint k = 0; AddFontMemResourceEx(mem, (uint)b.Length, IntPtr.Zero, ref k); } catch { } // (the memory has to stay. The second one is for the text boxes, Windows draws those)
            FontFamily Find(Func<string, bool> is_, string other) => Fonts.Families.FirstOrDefault(f => is_(f.Name)) ?? new FontFamily(other);
            Display = Find(n => n.Contains("Space Grotesk"), "Segoe UI"); Mono = Find(n => n.Contains("JetBrains"), "Consolas"); Semi = Find(n => n.Contains("SemiBold"), "Segoe UI Semibold"); Body = Find(n => n == "Inter", "Segoe UI");
        }
        public static Font F(FontFamily f, float px)
        {
            string k = f.Name + px; if (Made.TryGetValue(k, out var x)) return x;
            var st = new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic }.Where(f.IsStyleAvailable).DefaultIfEmpty(FontStyle.Regular).First(); return Made[k] = new Font(f, px, st, GraphicsUnit.Pixel);
        }
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
        public static void Fill(Graphics g, RectangleF r, float rad, Color c, Color? line = null) { using (var p = Round(r, rad)) { using (var b = new SolidBrush(c)) g.FillPath(b, p); if (line != null) using (var n = new Pen(line.Value, 1.2f)) g.DrawPath(n, p); } }
        public static void Good(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic; }
    }

    internal class Btn : Button
    {
        private readonly float _s; private readonly bool _main; private bool _over;
        public Btn(float s, string text, bool main, int x, int y, int w, int h, Action go)
        {
            _s = s; _main = main; Text = text; AccessibleName = text; Bounds = new Rectangle((int)(x * s), (int)(y * s), (int)(w * s), (int)(h * s)); Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent;
            Click += (a, b) => go(); MouseEnter += (a, b) => { _over = true; Invalidate(); }; MouseLeave += (a, b) => { _over = false; Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            OnPaintBackground(e); var g = e.Graphics; Look.Good(g); g.ScaleTransform(_s, _s); var r = new RectangleF(1, 1, Width / _s - 2.5f, Height / _s - 2.5f);
            using (var p = Look.Round(r, 12))
            {
                if (_main) using (var b = new LinearGradientBrush(r, Look.Amber, Look.Deep, 35f)) g.FillPath(b, p);
                else using (var b = new SolidBrush(Color.FromArgb(_over ? 34 : 18, 255, 255, 255))) g.FillPath(b, p);
                if (_main && _over) using (var b = new SolidBrush(Color.FromArgb(34, 255, 255, 255))) g.FillPath(b, p);
                if (!_main || Focused && ShowFocusCues) using (var n = new Pen(Focused && ShowFocusCues ? Look.Text : Color.FromArgb(56, 255, 255, 255), Focused && ShowFocusCues ? 2f : 1.2f)) g.DrawPath(n, p);
            }
            using (var b = new SolidBrush(_main ? Color.FromArgb(26, 12, 0) : Look.Text)) g.DrawString(Text, Look.F(Look.Semi, _main ? 16 : 14), b, r, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap });
        }
    }

    internal sealed class Check : CheckBox
    {
        private readonly float _s;
        public Check(float s, string text, int x, int y, int w)
        {
            _s = s; Text = text; AutoSize = false; Bounds = new Rectangle((int)(x * s), (int)(y * s), (int)(w * s), (int)(26 * s)); Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            OnPaintBackground(e); var g = e.Graphics; Look.Good(g); g.ScaleTransform(_s, _s); var r = new RectangleF(1, 4, 18, 18);
            Look.Fill(g, r, 5, Checked ? Look.Orange : Color.FromArgb(20, 255, 255, 255), Focused && ShowFocusCues ? Look.Text : Checked ? Look.Orange : Color.FromArgb(90, 255, 255, 255));
            if (Checked) using (var n = new Pen(Color.FromArgb(26, 12, 0), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(n, new[] { new PointF(5.5f, 13), new PointF(8.8f, 16.4f), new PointF(14.5f, 9.6f) });
            using (var b = new SolidBrush(Look.Text)) g.DrawString(Text, Look.F(Look.Body, 14), b, 26, 4);
        }
    }

    internal sealed class Window : Form
    {
        private const int W = 860, H = 628; private const string Page = "https://monkeonyt-glitch.github.io/QuestShade/#dlss5", Repo = "https://api.github.com/repos/MonkeOnYT-glitch/QuestShade/releases/tags/tools";
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevicesW(string a, uint n, ref Display d, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageW(IntPtr w, int msg, IntPtr a, string text);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct Display { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Card; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key; }

        private readonly Kit _kit; private readonly Quest _quest; private readonly float _s; private Bitmap _back; private readonly Image _logo; private readonly string _card; private readonly bool _rtx, _quiet; private string _shown;
        private readonly Btn _install, _again, _pick, _connect, _forget, _folder, _newer, _log; private readonly TextBox _code, _address; private readonly Check _copies; private bool _typing;

        public Window(Kit kit, Quest quest, bool quiet)
        {
            _kit = kit; _quest = quest; _quiet = quiet; Look.Load();
            using (var g = CreateGraphics()) _s = Math.Max(0.75f, Math.Min(g.DpiX / 96f, (Screen.PrimaryScreen.WorkingArea.Height - 60) / (float)H));
            Text = Program.Name; AutoScaleMode = AutoScaleMode.None; ClientSize = new Size((int)(W * _s), (int)(H * _s)); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; BackColor = Look.Bg;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            _logo = Image.FromStream(new MemoryStream(Look.Res("logo.png"))); _card = Card(out _rtx);

            _install = Add(new Btn(_s, "Install DLSS 5 package", true, 566, 146, 236, 52, () => _kit.Install()));
            _again = Add(new Btn(_s, "Get it from NVIDIA", true, 566, 138, 236, 32, () => _kit.GetNvidias())); _pick = Add(new Btn(_s, "Choose the file", false, 566, 176, 236, 32, Pick));
            _code = Field("Code from your Quest", 300, 62, 322, 26, "0000 0000 0000"); _address = Field("Address of your Quest", 302, 500, 384, 16, "or type its address here");
            _connect = Add(new Btn(_s, "Connect", true, 646, 310, 156, 52, Connect)); _forget = Add(new Btn(_s, "Forget this Quest", false, 640, 290, 162, 36, Forget));
            _copies = new Check(_s, "Keep a copy of the finished ones on this PC too", 62, 528, 380) { Checked = quest.KeepCopies }; Controls.Add(_copies); _copies.CheckedChanged += (a, b) => _quest.SetCopies(_copies.Checked);
            _folder = Add(new Btn(_s, "Open the folder", false, 660, 522, 142, 34, () => { try { Directory.CreateDirectory(Quest.Copies); Process.Start("explorer.exe", "\"" + Quest.Copies + "\""); } catch (Exception e) { Log.Write("folder: " + e.Message); } }));
            _log = Add(new Btn(_s, "Log", false, 752, 590, 72, 26, () => { try { Process.Start("notepad.exe", "\"" + Log.At + "\""); } catch { } }));
            _newer = Add(new Btn(_s, "Get the newest version", false, 622, 40, 202, 34, () => { try { Process.Start(Page); } catch { } })); _newer.Visible = false;
            _code.TextChanged += (a, b) => Digits(); _code.KeyDown += Enter_; _address.KeyDown += Enter_;
            var t = new Timer { Interval = 250 }; t.Tick += (a, b) => Refresh_(); t.Start(); Refresh_();
            FormClosing += (a, e) =>
            {
                if (e.CloseReason != CloseReason.UserClosing || _quest.Now == null) return;
                e.Cancel = MessageBox.Show(this, "DLSS 5 is working on a clip right now. Close anyway? It starts again the next time you open this.", Program.Name, MessageBoxButtons.YesNo) != DialogResult.Yes;
            };
            Task.Run((Action)Newer);
        }

        protected override bool ShowWithoutActivation => _quiet;
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { int on = 1; if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4); } catch { } }

        private Btn Add(Btn b) { Controls.Add(b); return b; }
        private readonly Dictionary<TextBox, RectangleF> _boxes = new Dictionary<TextBox, RectangleF>();
        private TextBox Field(string name, int w, int x, int y, int px, string hint)
        {
            var t = new TextBox { AccessibleName = name, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(24, 24, 28), ForeColor = Look.Text, Font = Look.F(Look.Mono, px * _s) };
            t.Location = new Point((int)((x + 14) * _s), (int)(y * _s)); t.Width = (int)((w - 28) * _s); Controls.Add(t);
            _boxes[t] = new RectangleF(x, y - (px > 20 ? 12 : 8), w, px > 20 ? 52 : 36);
            t.HandleCreated += (a, b) => SendMessageW(t.Handle, 0x1501, (IntPtr)1, hint); return t;
        }

        private void Digits()
        {
            if (_typing) return; _typing = true;
            int before = _code.Text.Take(_code.SelectionStart).Count(char.IsDigit); var d = new string(_code.Text.Where(c => c >= '0' && c <= '9').Take(QuestShade.PcWire.Digits).ToArray());
            _code.Text = QuestShade.PcWire.Nice(d); before = Math.Min(before, d.Length); _code.SelectionStart = Math.Min(_code.Text.Length, before + (before > 0 ? (before - 1) / 4 : 0)); _typing = false;
        }
        private void Enter_(object a, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Connect(); } }
        private void Connect()
        {
            var d = new string(_code.Text.Where(char.IsDigit).ToArray());
            if (d.Length != QuestShade.PcWire.Digits) { _quest.Say = "The code has 12 digits. Your Quest shows it on its DLSS 5 page"; Refresh_(); return; }
            _quest.Connect(d, _address.Text.Trim()); Refresh_();
        }
        private void Forget() { if (MessageBox.Show(this, "Forget this Quest? To connect again you need a new code from it.", Program.Name, MessageBoxButtons.YesNo) == DialogResult.Yes) { _code.Text = ""; _quest.Forget(); Refresh_(); } }
        private void Pick() { using (var d = new OpenFileDialog { Title = "Where is " + Kit.Model + "?", Filter = Kit.Model + "|" + Kit.Model }) if (d.ShowDialog(this) == DialogResult.OK) _kit.Use(d.FileName); }

        private static string Card(out bool rtx)
        {
            string other = null; rtx = false;
            try
            {
                var d = new Display { Size = Marshal.SizeOf<Display>() };
                for (uint i = 0; EnumDisplayDevicesW(null, i, ref d, 0); i++) { if (d.Card.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0) { rtx = true; return d.Card.Replace("NVIDIA ", ""); } if (other == null && !string.IsNullOrEmpty(d.Card)) other = d.Card; d.Size = Marshal.SizeOf<Display>(); }
            }
            catch { }
            return other ?? "unknown";
        }

        // Asks GitHub once if there is a newer version of this program. Nothing gets installed by itself.
        private void Newer()
        {
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("DLSS5-PC-Remote-Controller/" + Program.Version); var t = http.GetStringAsync(Repo).GetAwaiter().GetResult();
                    var m = Regex.Match(t, "remote-controller-version[:=]\\s*([0-9.]+)"); if (!m.Success || !Version.TryParse(m.Groups[1].Value, out var there) || there <= Version.Parse(Program.Version)) return;
                    Log.Write("there is a newer version: " + there); BeginInvoke((Action)(() => _newer.Visible = true));
                }
            }
            catch (Exception e) { Log.Write("looking for a newer version: " + e.GetBaseException().Message); }
        }

        // ---------- what it shows ----------

        private string _pack, _packSub, _conn, _clip, _clipSub; private float _packAt = -1, _clipAt = -1; private Color _connColor;
        private void Refresh_()
        {
            bool ready = _kit.Installed && _kit.HasModel, busy = _kit.Busy != null, paired = _quest.Paired;
            _pack = busy ? _kit.Busy : ready ? "Installed" : _kit.Installed ? "One file is missing" : "Not installed yet";
            _packSub = _kit.Wrong ?? (busy ? "" : ready ? (_kit.HasBigger ? "Videos come out in 1080p." : "Videos keep their size.") : _kit.Installed ? "NVIDIA's own DLSS 5 file. Only NVIDIA may hand it out, so this gets it straight from NVIDIA's GitHub (up to " + QuestShade.NvidiaFiles.MB + " MB)." : Kit.MB + " MB from our GitHub, and up to " + QuestShade.NvidiaFiles.MB + " MB from NVIDIA's. Everything runs on this PC.");
            _packAt = busy ? _kit.At / 100f : -1; if (busy && _kit.At < 0) _packAt = -2;
            _install.Visible = !busy && !_kit.Installed; _again.Visible = _pick.Visible = !busy && _kit.Installed && !_kit.HasModel;

            _conn = paired ? (_quest.State == Quest.Is.Here ? "Connected" + (_quest.Model.Length > 0 ? " to your " + _quest.Model : "") : _quest.State == Quest.Is.Searching ? "Looking for your Quest" : "Your Quest isn't there right now. Start BONELAB on it")
                : _quest.State == Quest.Is.Searching ? "Looking for your Quest" : _quest.Say.Length > 0 ? _quest.Say : "";
            _connColor = _quest.State == Quest.Is.Here ? Look.Green : _quest.State == Quest.Is.Searching || paired ? Look.Dim : Look.Amber;
            if (paired && _code.Text.Length > 0) _code.Text = ""; // (it's used up)
            _code.Visible = _connect.Visible = !paired; _forget.Visible = paired; _code.Enabled = _connect.Enabled = _quest.State != Quest.Is.Searching;
            _address.Visible = !paired && (_quest.NotFound || _address.Text.Length > 0); _folder.Visible = _copies.Checked;

            var c = _quest.Now; var w = c ?? _quest.Incoming; _clipAt = -1; string many = _quest.Count == 0 ? "" : _quest.Count + (_quest.Count == 1 ? " is done. " : " are done. ");
            if (c != null) { _clip = "Working on a " + (c.Photo ? "photo" : "video") + ", " + (int)(c.At * 100) + "%"; _clipAt = c.At; _clipSub = c.Name; }
            else if (w != null) { _clip = "Getting a " + (w.Photo ? "photo" : "video") + " from your Quest, " + w.Have * 100 / w.Size + "%"; _clipAt = (float)w.Have / w.Size; _clipSub = w.Name; }
            else { _clip = many + (many.Length > 0 ? "Waiting for the next one" : "Nothing to do yet"); _clipSub = "New videos and photos come by themselves. Leave this open while you play."; }

            string now = string.Join("|", _pack, _packSub, _packAt, _conn, _connColor, _clip, _clipSub, _clipAt, paired, _address.Visible, _newer.Visible) + (_packAt < -1 ? Environment.TickCount / 250 : 0);
            if (now == _shown) return;
            _shown = now; Invalidate(); foreach (Control x in Controls) if (x is Btn || x is Check) x.Invalidate();
        }

        private void Back()
        {
            _back = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(_back)) using (var p = Image.FromStream(new MemoryStream(Look.Res("back.jpg"))))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; float z = Math.Max((float)_back.Width / p.Width, (float)_back.Height / p.Height); g.DrawImage(p, (_back.Width - p.Width * z) / 2, (_back.Height - p.Height * z) / 2, p.Width * z, p.Height * z);
                using (var b = new LinearGradientBrush(new Rectangle(0, 0, _back.Width, _back.Height), Color.FromArgb(196, 11, 11, 13), Color.FromArgb(232, 11, 11, 13), 90f)) g.FillRectangle(b, 0, 0, _back.Width, _back.Height);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_back == null) Back();
            var g = e.Graphics; g.DrawImageUnscaled(_back, 0, 0); Look.Good(g); g.ScaleTransform(_s, _s);
            g.DrawImage(_logo, 36, 28, 52, 52); Say(g, Program.Name, Look.F(Look.Display, 29), Look.Text, 100, 24, 520);
            Say(g, "RTX card required", Look.F(Look.Semi, 14), Look.Amber, 102, 62, 300); Say(g, _rtx ? "This PC has one: " + _card : "No RTX card found in this PC (" + _card + "), so DLSS 5 won't run here", Look.F(Look.Body, 14), _rtx ? Look.Dim : Look.Amber, 236, 62, 590);

            Panel(g, 1, 108, 120, "DLSS 5 package", _kit.Installed && _kit.HasModel);
            Say(g, _pack, Look.F(Look.Semi, 15), _kit.Installed && _kit.HasModel ? Look.Green : Look.Text, 62, 152, 480); Say(g, _packSub, Look.F(Look.Body, 14), _kit.Wrong != null ? Look.Amber : Look.Dim, 62, 174, 484);
            if (_packAt > -1 || _packAt < -1) Bar(g, 566, 168, 236, _packAt);

            bool paired = _quest.Paired; Panel(g, 2, 242, 186, "Your Quest", _quest.State == Quest.Is.Here);
            if (paired)
            {
                using (var b = new SolidBrush(_connColor)) g.FillEllipse(b, 64, 304, 9, 9); Say(g, _conn, Look.F(Look.Semi, 15), _quest.State == Quest.Is.Here ? Look.Green : Look.Text, 80, 298, 540);
                Say(g, "Videos and photos go straight from your Quest to this PC and back. Nothing goes online.", Look.F(Look.Body, 14), Look.Dim, 62, 340, 740);
            }
            else
            {
                Say(g, "On your Quest: BoneMenu, QuestShade, DLSS 5. Turn it on and type the 12 digits in here.", Look.F(Look.Body, 14), Look.Dim, 62, 282, 740);
                foreach (var b in _boxes) if (b.Key.Visible) Look.Fill(g, b.Value, 12, Color.FromArgb(24, 24, 28), b.Key.Focused ? Look.Orange : Color.FromArgb(70, 255, 255, 255));
                Say(g, _conn, Look.F(Look.Body, 14), _connColor, 62, 374, _address.Visible ? 400 : 740);
            }

            Panel(g, 3, 442, 130, "Videos and photos", false);
            Say(g, _clip, Look.F(Look.Semi, 15), Look.Text, 62, 482, 440); Say(g, _clipSub, Look.F(Look.Body, 14), Look.Dim, 62, 503, 560); if (_clipAt >= 0) Bar(g, 566, 490, 236, _clipAt);
            Say(g, "Part of QuestShade for BONELAB. Not made or supported by NVIDIA.   " + Program.Version, Look.F(Look.Body, 12), Look.Dim, 36, 595, 660);
        }

        private static void Say(Graphics g, string s, Font f, Color c, float x, float y, float w) { using (var b = new SolidBrush(c)) g.DrawString(s, f, b, new RectangleF(x - 2, y, w, 60), new StringFormat { Trimming = StringTrimming.EllipsisWord }); }
        private static void Panel(Graphics g, int n, int y, int h, string title, bool done)
        {
            Look.Fill(g, new RectangleF(36, y, W - 72, h), 16, Color.FromArgb(190, 20, 20, 24), Color.FromArgb(40, 255, 255, 255)); var r = new RectangleF(62, y + 14, 22, 22);
            Look.Fill(g, r, 11, done ? Look.Green : Color.FromArgb(34, 255, 255, 255));
            if (done) using (var p = new Pen(Color.FromArgb(8, 30, 16), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(p, new[] { new PointF(67.5f, y + 25.5f), new PointF(71.4f, y + 29.4f), new PointF(78.5f, y + 21) });
            else using (var b = new SolidBrush(Look.Text)) g.DrawString(n.ToString(), Look.F(Look.Semi, 13), b, new RectangleF(62, y + 14.5f, 23, 22), new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            Say(g, title, Look.F(Look.Display, 18), Look.Text, 94, y + 13, 500);
        }
        private static void Bar(Graphics g, float x, float y, float w, float at)
        {
            Look.Fill(g, new RectangleF(x, y, w, 8), 4, Color.FromArgb(34, 255, 255, 255)); var r = new RectangleF(x, y, Math.Max(8, w * Math.Min(1, at)), 8);
            if (at < -1) r = new RectangleF(x + (w - 60) * (0.5f + 0.5f * (float)Math.Sin(Environment.TickCount / 600.0)), y, 60, 8); // (nobody knows how long)
            using (var p = Look.Round(r, 4)) using (var b = new LinearGradientBrush(new RectangleF(x - 1, y, w + 2, 8), Look.Amber, Look.Deep, 0f)) g.FillPath(b, p);
        }
    }
}
