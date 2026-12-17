using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace YouTubeMini
{
    // Two modes. Browse: the normal YouTube site under the toolbar. Mini: only the video,
    // done by styling YouTube's player to cover the whole page (see PageScript).
    class PlayerForm : Form
    {
        // YouTube's own fullscreen is no use here: it only lays out properly at full monitor size.
        const string PageScript = @"addEventListener('DOMContentLoaded',function(){
            if(top!==window) return;
            var s=document.createElement('style');
            s.textContent='html.ytmini,html.ytmini body{overflow:hidden!important}'+
              'html.ytmini ytd-masthead,html.ytmini #masthead-container,html.ytmini #below,html.ytmini #secondary,html.ytmini tp-yt-app-drawer{display:none!important}'+
              'html.ytmini #movie_player{position:fixed!important;inset:0!important;width:100vw!important;height:100vh!important;z-index:99999!important;background:#000;border-radius:0!important}';
            document.head.appendChild(s);
        });";

        const int HkPlay = 1, HkBack = 2, HkForward = 3, HkHide = 4, HkGhost = 5;

        readonly Settings settings = Settings.Load();
        readonly WebView2 web = new WebView2();
        readonly Toolbar bar = new Toolbar();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly Timer hoverTimer = new Timer();
        readonly Timer topTimer = new Timer();
        readonly HashSet<int> activeHotkeys = new HashSet<int>();
        readonly BarButton modeButton, pinButton;

        string startUrl;
        string currentVideo;
        bool mini, ghost, barShown = true;
        bool wantMini;          // go to mini once the page being loaded has a video
        int miniTicket;         // increasing this cancels a pending EnterMini
        Rectangle normalBounds; // last real size and place, for restoring after a minimize
        bool restoring;
        bool hiddenStart;       // started with Windows: stay in the tray until asked for
        bool loaded;
        Point lastMouse;
        DateTime lastMouseMove = DateTime.UtcNow, lastMouseOver = DateTime.UtcNow;

        public PlayerForm(string link, bool startInTray)
        {
            hiddenStart = startInTray;
            startUrl = link;
            if (startUrl == null && settings.ReopenLast) startUrl = Links.Parse(settings.LastVideo);
            if (startUrl == null) startUrl = Links.Home;

            Text = "YouTube Miniplayer";
            Icon = LoadIcon(SystemInformation.IconSize);
            ShowInTaskbar = false;          // lives in the tray instead
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(15, 15, 15);
            MaximizeBox = false;            // also stops Windows snapping it to half the screen
            StartPosition = FormStartPosition.Manual;

            modeButton = AddButton("\uE8A7", "Mini view (video only)", false, ToggleMini);
            AddButton("\uE72B", "Back", false, delegate { if (Ready && web.CanGoBack) web.GoBack(); });
            AddButton("\uE77F", "Open copied YouTube link", false, OpenCopiedLink);
            pinButton = AddButton("\uE718", "Always on top", true, TogglePin);
            AddButton("\uE712", "Options", true, delegate { menu.Show(bar, new Point(bar.Width, bar.Height), ToolStripDropDownDirection.BelowLeft); });
            AddButton("\uE921", "Hide to tray", true, HideToTray);
            AddButton("\uE8BB", "Quit", true, Close).Danger = true;

            web.DefaultBackgroundColor = BackColor;
            Controls.Add(web);
            Controls.Add(bar);
            bar.BringToFront();

            menu.Renderer = new DarkRenderer();
            menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { BuildMenu(); e.Cancel = false; };
            bar.ContextMenuStrip = menu;
            tray.Icon = LoadIcon(SystemInformation.SmallIconSize);
            tray.Text = Text;
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ToggleVisible(); };
            tray.Visible = true;

            hoverTimer.Interval = 100;
            hoverTimer.Tick += delegate { UpdateHover(); };
            topTimer.Interval = 1000;
            topTimer.Tick += delegate
            {
                if (settings.Pinned && settings.ForceTop && Visible && !menu.Visible)
                    Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            };
        }

        static Icon LoadIcon(Size size)
        {
            using (Stream s = typeof(PlayerForm).Assembly.GetManifestResourceStream("app.ico")) return new Icon(s, size);
        }

        bool Ready { get { return web.CoreWebView2 != null; } }
        float DpiScale { get { return IsHandleCreated ? Native.GetDpiForWindow(Handle) / 96f : 1f; } }
        int S(int px) { return (int)Math.Round(px * DpiScale); }

        BarButton AddButton(string glyph, string tip, bool right, Action click)
        {
            var b = new BarButton { Glyph = glyph, Tip = tip, Right = right, Click = click };
            bar.Buttons.Add(b);
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            Native.DwmSetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
            Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE |
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED);
        }

        protected override void SetVisibleCore(bool value)
        {
            if (hiddenStart && value)
            {
                hiddenStart = false;
                CreateHandle();
                ApplyHotkeys();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            loaded = true;
            ApplyDpi();
            Bounds = SavedBounds(false);
            ApplyPin();
            ApplyOpacity();
            ApplyHotkeys();
            DoLayout();
            hoverTimer.Start();
            topTimer.Start();
            StartBrowser();
        }

        async void StartBrowser()
        {
            try
            {
                var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Folder, "Browser"), options);
                await web.EnsureCoreWebView2Async(env);
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                MessageBox.Show(this, "The Microsoft Edge WebView2 engine could not start.\n\n" + ex.Message +
                    "\n\nIt is normally part of Windows 11. You can reinstall it from Microsoft: search for \"WebView2 Runtime\".",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
                return;
            }

            var core = web.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.ContainsFullScreenElementChanged += delegate { OnFullscreenChanged(); };
            core.SourceChanged += delegate { OnSourceChanged(); };
            core.DocumentTitleChanged += delegate { bar.SetTitle(CleanTitle(core.DocumentTitle)); };
            core.NewWindowRequested += OnNewWindow;
            core.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs a)
            {
                if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) core.Reload();
            };
            core.DOMContentLoaded += delegate { if (mini) StylePage(); };
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScript);
            core.Navigate(startUrl);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            StoreBounds();
            settings.Save();
            hoverTimer.Stop();
            topTimer.Stop();
            tray.Visible = false;
        }

        static string CleanTitle(string t)
        {
            t = Regex.Replace(t ?? "", @"^\(\d+\)\s*", "");
            t = Regex.Replace(t, @"\s+-\s+YouTube$", "");
            return t.Length == 0 ? "YouTube" : t;
        }

        void OnNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            Uri u;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out u)) return;
            if (u.Scheme != "https" && u.Scheme != "http") return;
            bool stay = (Links.IsYouTubeHost(u.Host) && u.AbsolutePath != "/redirect") || u.Host == "accounts.google.com";
            if (stay) web.CoreWebView2.Navigate(e.Uri);
            else Process.Start(u.AbsoluteUri);      // outside links go to the normal browser
        }

        void OnSourceChanged()
        {
            string id = Links.VideoId(web.Source);
            if (id == currentVideo) return;
            bool opened = currentVideo == null;     // false when a playlist or autoplay moves on
            currentVideo = id;
            miniTicket++;
            if (id == null) { ShowBrowse(); return; }
            settings.LastVideo = Links.Home + "watch?v=" + id;
            if (mini || wantMini || (opened && settings.AutoMini)) EnterMini();
            wantMini = false;
        }

        void Open(string url)
        {
            if (!Ready) { startUrl = url; return; }
            wantMini = mini;
            currentVideo = null;
            web.CoreWebView2.Navigate(url);
            if (!url.Contains("/watch?")) ShowBrowse();
        }

        void OpenCopiedLink()
        {
            string text = null;
            try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); }
            catch (ExternalException) { }           // clipboard busy in another app
            string url = Links.Parse(text);
            if (url == null) bar.Flash("Copy a YouTube link first");
            else Open(url);
        }

        async Task<string> Eval(string script)
        {
            if (!Ready) return null;
            try
            {
                var json = new JavaScriptSerializer();
                string reply = await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                    json.Serialize(new { expression = script, returnByValue = true }));
                var result = (Dictionary<string, object>)json.Deserialize<Dictionary<string, object>>(reply)["result"];
                object value;
                return result.TryGetValue("value", out value) ? value as string : null;
            }
            catch (Exception) { return null; }      // page is mid-navigation or closing
        }

        async void RunOnVideo(string action)
        {
            await Eval("(function(){var v=document.querySelector('#movie_player video')||document.querySelector('video');if(v){" + action + "}})()");
        }

        void PlayPause() { RunOnVideo("v.paused?v.play():v.pause()"); }
        void Seek(int seconds) { RunOnVideo("v.currentTime+=" + seconds); }

        // Waits for the player to load, then switches. Gives up after about 12 seconds.
        async void EnterMini()
        {
            const string script = "(function(){var v=document.querySelector('#movie_player video');return v&&v.readyState>0?'ready':'wait'})()";
            int ticket = ++miniTicket;
            for (int i = 0; i < 40; i++)
            {
                string state = await Eval(script);
                if (ticket != miniTicket || IsDisposed) return;
                if (state == "ready") { SetMode(true); return; }
                await Task.Delay(300);
                if (ticket != miniTicket || IsDisposed) return;
            }
            ShowBrowse();
            bar.Flash("This video isn't playable here");
        }

        void ToggleMini()
        {
            if (!Ready) return;
            miniTicket++;
            if (mini) { ShowBrowse(); return; }
            if (currentVideo != null) { EnterMini(); return; }
            string url = Links.Parse(web.Source.ToString());
            if (url != null && web.Source.AbsolutePath.StartsWith("/shorts/"))
            {
                wantMini = true;
                web.CoreWebView2.Navigate(url);
            }
            else bar.Flash("Open a video first");
        }

        // YouTube's fullscreen button, the F key and double-click all switch mini view instead.
        async void OnFullscreenChanged()
        {
            if (!web.CoreWebView2.ContainsFullScreenElement) return;
            await Eval("document.exitFullscreen();''");
            ToggleMini();
        }

        void ShowBrowse() { if (mini) SetMode(false); }

        async void StylePage()
        {
            await Eval("document.documentElement.classList.toggle('ytmini'," + (mini ? "true" : "false") + ");dispatchEvent(new Event('resize'));''");
        }

        void SetMode(bool toMini)
        {
            if (toMini == mini) { StylePage(); return; }
            StoreBounds();
            mini = toMini;
            modeButton.Glyph = mini ? "\uE740" : "\uE8A7";
            modeButton.Tip = mini ? "Back to browsing" : "Mini view (video only)";
            if (WindowState == FormWindowState.Normal) Bounds = SavedBounds(mini);
            lastMouseOver = lastMouseMove = DateTime.UtcNow;
            DoLayout();
            StylePage();
        }

        void StoreBounds()
        {
            if (!loaded || WindowState != FormWindowState.Normal) return;
            var b = new int[] { Left, Top, Width, Height };
            if (mini) settings.MiniBounds = b; else settings.BrowseBounds = b;
        }

        Rectangle SavedBounds(bool forMini)
        {
            int[] b = forMini ? settings.MiniBounds : settings.BrowseBounds;
            if (b != null && b.Length == 4)
            {
                var r = new Rectangle(b[0], b[1], b[2], b[3]);
                foreach (Screen s in Screen.AllScreens)
                {
                    Rectangle seen = Rectangle.Intersect(s.WorkingArea, r);
                    if (seen.Width >= 120 && seen.Height >= 80 && r.Width >= 200 && r.Height >= 120) return r;
                }
            }
            Rectangle area = Screen.FromControl(this).WorkingArea;
            if (forMini)
            {
                Size size = MiniSize(480);
                return new Rectangle(CornerSpot(area, size, true, true), size);
            }
            int w = Math.Min(S(1060), area.Width - S(40)), h = Math.Min(S(720), area.Height - S(40));
            return new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }

        // Window size whose video area is 16:9 at the given width.
        Size MiniSize(int width)
        {
            int w = S(width);
            return new Size(w + Width - ClientSize.Width, w * 9 / 16 + Height - ClientSize.Height);
        }

        // Windows keeps invisible resize borders around the window; measure from the visible edge.
        Point CornerSpot(Rectangle area, Size size, bool right, bool bottom)
        {
            int gap = S(12), l = 0, t = 0, r = 0, b = 0;
            Native.RECT f;
            if (Visible && Native.DwmGetWindowAttribute(Handle, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out f, 16) == 0)
            {
                l = f.Left - Left; t = f.Top - Top; r = Right - f.Right; b = Bottom - f.Bottom;
            }
            return new Point(right ? area.Right - gap - size.Width + r : area.Left + gap - l,
                             bottom ? area.Bottom - gap - size.Height + b : area.Top + gap - t);
        }

        void MoveToCorner(bool right, bool bottom)
        {
            Location = CornerSpot(Screen.FromControl(this).WorkingArea, Size, right, bottom);
        }

        void SetMiniWidth(int width)
        {
            // Grow or shrink towards the nearest corner so it stays tucked in place.
            Rectangle area = Screen.FromControl(this).WorkingArea;
            bool right = Left + Width / 2 > area.Left + area.Width / 2, bottom = Top + Height / 2 > area.Top + area.Height / 2;
            Size size = MiniSize(width);
            Bounds = new Rectangle(right ? Right - size.Width : Left, bottom ? Bottom - size.Height : Top, size.Width, size.Height);
        }

        void ApplyDpi()
        {
            MinimumSize = new Size(S(300), S(165));
            bar.SetScale(DpiScale);
        }

        void DoLayout()
        {
            if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
            int h = S(34), w = ClientSize.Width;
            bar.SetBounds(0, 0, w, h);
            if (mini) web.SetBounds(0, 0, w, ClientSize.Height);
            else web.SetBounds(0, h, w, Math.Max(1, ClientSize.Height - h));
            if (!mini) barShown = true;
            bar.Visible = barShown;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) { restoring = true; return; }
            if (restoring && IsHandleCreated)
                // Windows Forms adds a title bar's height on restore, because it assumes we have one.
                BeginInvoke(new Action(delegate
                {
                    if (WindowState != FormWindowState.Normal) return;
                    Bounds = normalBounds;
                    restoring = false;
                }));
            NoteBounds();
            DoLayout();
        }

        protected override void OnMove(EventArgs e) { base.OnMove(e); NoteBounds(); }

        void NoteBounds()
        {
            if (!restoring && WindowState == FormWindowState.Normal && Left > -30000) normalBounds = Bounds;
        }

        // In mini view the bar appears while the mouse is moving over the player.
        void UpdateHover()
        {
            if (!mini || !Visible) return;
            DateTime now = DateTime.UtcNow;
            Point p = Cursor.Position;
            if (p != lastMouse) { lastMouse = p; lastMouseMove = now; }
            bool over = !ghost && Bounds.Contains(p) && Native.GetAncestor(Native.WindowFromPoint(p), 2) == Handle;
            bool onBar = over && bar.Visible && bar.RectangleToScreen(bar.ClientRectangle).Contains(p);
            if (over && (onBar || (now - lastMouseMove).TotalSeconds < 2.5)) lastMouseOver = now;
            bool show = !ghost && ((now - lastMouseOver).TotalSeconds < 0.6 || menu.Visible || bar.ShowingMessage);
            if (show != barShown) { barShown = show; bar.Visible = show; if (show) bar.BringToFront(); }
        }

        void TogglePin() { settings.Pinned = !settings.Pinned; ApplyPin(); bar.Flash(settings.Pinned ? "Always on top: on" : "Always on top: off"); }

        void ApplyPin()
        {
            TopMost = settings.Pinned;
            pinButton.On = settings.Pinned;
            pinButton.Glyph = settings.Pinned ? "\uE840" : "\uE718";
            bar.Invalidate();
        }

        void ApplyOpacity()
        {
            // Click-through needs a layered window, which Windows Forms only makes below 100%.
            double o = settings.Opacity / 100.0;
            Opacity = ghost ? Math.Min(o, 0.99) : o;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (ghost) cp.ExStyle |= Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED;
                return cp;
            }
        }

        void ToggleGhost()
        {
            ghost = !ghost;
            ApplyOpacity();
            UpdateStyles();
            ApplyOpacity();
            if (ghost)
                tray.ShowBalloonTip(4000, "Click-through is on", "Clicks now pass through the player. " +
                    (activeHotkeys.Contains(HkGhost) ? "Press Ctrl+Alt+G" : "Right-click the tray icon") + " to turn it off.", ToolTipIcon.None);
        }

        void HideToTray()
        {
            Hide();
            if (settings.TrayHintShown) return;
            settings.TrayHintShown = true;
            tray.ShowBalloonTip(4000, "Still running in the tray", "Click this icon to bring the player back.", ToolTipIcon.None);
        }

        void ToggleVisible()
        {
            if (Visible && WindowState != FormWindowState.Minimized) HideToTray();
            else BringBack(null);
        }

        public void BringBack(string url)
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            if (url != null) Open(url);
        }

        void ApplyHotkeys()
        {
            foreach (int id in activeHotkeys) Native.UnregisterHotKey(Handle, id);
            activeHotkeys.Clear();
            if (!settings.Hotkeys) return;
            AddHotkey(HkPlay, Keys.P);
            AddHotkey(HkBack, Keys.Left);
            AddHotkey(HkForward, Keys.Right);
            AddHotkey(HkHide, Keys.H);
            AddHotkey(HkGhost, Keys.G);
        }

        void AddHotkey(int id, Keys key)
        {
            uint mods = Native.MOD_CONTROL | Native.MOD_ALT | (id == HkBack || id == HkForward ? 0 : Native.MOD_NOREPEAT);
            if (Native.RegisterHotKey(Handle, id, mods, (uint)key)) activeHotkeys.Add(id);
        }

        void OnHotkey(int id)
        {
            if (id == HkPlay) PlayPause();
            else if (id == HkBack) Seek(-10);
            else if (id == HkForward) Seek(10);
            else if (id == HkHide) ToggleVisible();
            else if (id == HkGhost) ToggleGhost();
        }

        void BuildMenu()
        {
            menu.Items.Clear();
            Item(menu.Items, "Play / pause", false, PlayPause, HkPlay, "Ctrl+Alt+P");
            Item(menu.Items, "Back 10 seconds", false, delegate { Seek(-10); }, HkBack, "Ctrl+Alt+Left");
            Item(menu.Items, "Forward 10 seconds", false, delegate { Seek(10); }, HkForward, "Ctrl+Alt+Right");
            Item(menu.Items, "Open copied YouTube link", false, OpenCopiedLink);
            Item(menu.Items, "YouTube home", false, delegate { Open(Links.Home); });
            menu.Items.Add(new ToolStripSeparator());

            Item(menu.Items, "Always on top", settings.Pinned, TogglePin);
            Item(menu.Items, "Stay above other always-on-top windows", settings.ForceTop, delegate
            {
                settings.ForceTop = !settings.ForceTop;
                if (settings.ForceTop && !settings.Pinned) TogglePin();
            });
            Item(menu.Items, "Click-through", ghost, ToggleGhost, HkGhost, "Ctrl+Alt+G");
            Item(menu.Items, Visible ? "Hide player" : "Show player", false, ToggleVisible, HkHide, "Ctrl+Alt+H");
            var see = Sub("See-through");
            foreach (int o in new int[] { 100, 85, 70, 50, 30 })
            {
                int value = o;
                Item(see.DropDownItems, value == 100 ? "Off (solid)" : value + "% visible", settings.Opacity == value,
                    delegate { settings.Opacity = value; ApplyOpacity(); });
            }
            menu.Items.Add(new ToolStripSeparator());

            var size = Sub("Mini size");
            size.Enabled = mini;
            string[] names = { "Small", "Medium", "Large", "Extra large" };
            int[] widths = { 360, 480, 640, 854 };
            for (int i = 0; i < names.Length; i++)
            {
                int w = widths[i];
                Item(size.DropDownItems, names[i], ClientSize.Width == S(w), delegate { SetMiniWidth(w); });
            }
            var move = Sub("Move to corner");
            Item(move.DropDownItems, "Top left", false, delegate { MoveToCorner(false, false); });
            Item(move.DropDownItems, "Top right", false, delegate { MoveToCorner(true, false); });
            Item(move.DropDownItems, "Bottom left", false, delegate { MoveToCorner(false, true); });
            Item(move.DropDownItems, "Bottom right", false, delegate { MoveToCorner(true, true); });
            Item(menu.Items, "Keep 16:9 shape in mini view", settings.LockAspect, delegate { settings.LockAspect = !settings.LockAspect; });
            menu.Items.Add(new ToolStripSeparator());

            Item(menu.Items, "Go to mini view when a video opens", settings.AutoMini, delegate { settings.AutoMini = !settings.AutoMini; });
            Item(menu.Items, "Reopen last video at startup", settings.ReopenLast, delegate { settings.ReopenLast = !settings.ReopenLast; });
            Item(menu.Items, "Start with Windows (in the tray)", Startup.On, delegate { Startup.On = !Startup.On; });
            Item(menu.Items, "Keyboard shortcuts work everywhere", settings.Hotkeys, delegate { settings.Hotkeys = !settings.Hotkeys; ApplyHotkeys(); });
            menu.Items.Add(new ToolStripSeparator());
            Item(menu.Items, "Quit", false, Close);
        }

        ToolStripMenuItem Sub(string text)
        {
            var item = new ToolStripMenuItem(text);
            menu.Items.Add(item);
            return item;
        }

        void Item(ToolStripItemCollection items, string text, bool on, Action click, int hotkey = 0, string keys = null)
        {
            var item = new ToolStripMenuItem(text) { Checked = on };
            item.Click += delegate { click(); settings.Save(); };
            if (hotkey != 0 && settings.Hotkeys)
                item.ShortcutKeyDisplayString = activeHotkeys.Contains(hotkey) ? keys : "(used by another app)";
            items.Add(item);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_NCCALCSIZE:
                    // Drop the title bar but keep the normal side and bottom resize borders.
                    int top = ((Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT))).Top;
                    base.WndProc(ref m);
                    if (WindowState == FormWindowState.Minimized) return;
                    var r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                    r.Top = top;
                    Marshal.StructureToPtr(r, m.LParam, false);
                    m.Result = IntPtr.Zero;
                    return;

                case Native.WM_SIZING:
                    if (mini && settings.LockAspect) { KeepShape(ref m); return; }
                    break;

                case Native.WM_DPICHANGED:
                    Rectangle to = ((Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT))).ToRectangle();
                    ApplyDpi();
                    Native.SetWindowPos(Handle, IntPtr.Zero, to.X, to.Y, to.Width, to.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                    DoLayout();
                    m.Result = IntPtr.Zero;
                    return;

                case Native.WM_SYSCOMMAND:
                    // Without a taskbar button, a minimized window would be lost.
                    if ((m.WParam.ToInt64() & 0xFFF0) == Native.SC_MINIMIZE) { HideToTray(); return; }
                    break;

                case Native.WM_HOTKEY:
                    OnHotkey(m.WParam.ToInt32());
                    return;
            }
            base.WndProc(ref m);
        }

        void KeepShape(ref Message m)
        {
            var r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
            int edge = m.WParam.ToInt32();          // 1 left, 2 right, 3 top, 4 top-left, 5 top-right, 6 bottom, 7/8 bottom corners
            int extraW = Width - ClientSize.Width, extraH = Height - ClientSize.Height;
            int w = r.Right - r.Left - extraW, h = r.Bottom - r.Top - extraH;
            if (edge == 3 || edge == 6) w = h * 16 / 9;
            w = Math.Max(w, MinimumSize.Width - extraW);
            h = w * 9 / 16;
            if (edge == 1 || edge == 4 || edge == 7) r.Left = r.Right - w - extraW; else r.Right = r.Left + w + extraW;
            if (edge == 3 || edge == 4 || edge == 5) r.Top = r.Bottom - h - extraH; else r.Bottom = r.Top + h + extraH;
            Marshal.StructureToPtr(r, m.LParam, false);
            m.Result = new IntPtr(1);
        }
    }
}
