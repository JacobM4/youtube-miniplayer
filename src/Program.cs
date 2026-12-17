using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("YouTube Miniplayer")]
[assembly: AssemblyProduct("YouTube Miniplayer")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace YouTubeMini
{
    static class Program
    {
        static readonly string PipeName = "YouTubeMiniplayer-" + Environment.UserName;

        [STAThread]
        static void Main(string[] args)
        {
            string link = args.Length > 0 ? args[0] : "";      // a YouTube link, --tray or --quit
            bool first;
            using (new Mutex(true, PipeName, out first))
            {
                if (!first) { SendToRunningCopy(link); return; }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (link == "--quit") return;
                var form = new PlayerForm(Links.Parse(link), link == "--tray");
                var listener = new Thread(delegate() { Listen(form); });
                listener.IsBackground = true;
                form.HandleCreated += delegate { if (!listener.IsAlive) listener.Start(); };
                Application.Run(form);
            }
        }

        // Starting the app twice brings the running player forward (and opens the link, if any).
        static void SendToRunningCopy(string link)
        {
            try
            {
                Native.AllowSetForegroundWindow(-1);
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    pipe.Connect(3000);
                    using (var w = new StreamWriter(pipe)) w.WriteLine(link);
                }
            }
            catch (Exception) { }
        }

        static void Listen(PlayerForm form)
        {
            while (true)
            {
                try
                {
                    string line;
                    using (var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In))
                    {
                        pipe.WaitForConnection();
                        using (var r = new StreamReader(pipe)) line = r.ReadLine();
                    }
                    if (line == "--quit") form.BeginInvoke(new Action(form.Close));     // sent by the installer
                    else form.BeginInvoke(new Action(delegate { form.BringBack(Links.Parse(line)); }));
                }
                catch (InvalidOperationException) { return; }
                catch (IOException) { Thread.Sleep(500); }
            }
        }
    }

    // "Start with Windows" is a per-user entry that Windows also lists under Startup apps.
    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "YouTubeMiniplayer";

        public static bool On
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue(Name) != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    if (value) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue(Name, false);
            }
        }
    }

    static class Links
    {
        public const string Home = "https://www.youtube.com/";

        // Returns a normal youtube.com address, or null when the text is not a YouTube link.
        public static string Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            if (!text.Contains("://")) text = "https://" + text;
            Uri u;
            if (!Uri.TryCreate(text, UriKind.Absolute, out u)) return null;
            if (u.Scheme != "https" && u.Scheme != "http") return null;

            string host = u.Host.ToLowerInvariant();
            bool shortLink = host == "youtu.be";
            if (!shortLink && !IsYouTubeHost(host)) return null;

            string query = u.Query.TrimStart('?');
            string[] parts = u.AbsolutePath.Trim('/').Split('/');
            string id = null;
            if (shortLink) id = parts[0];
            else if (parts.Length > 1 && Regex.IsMatch(parts[0], "^(shorts|live|embed|v)$")) id = parts[1];

            if (id == "videoseries") return Home + "playlist?" + query;
            if (id != null && Regex.IsMatch(id, @"^[A-Za-z0-9_-]{11}$"))
                return Home + "watch?v=" + id + (query.Length > 0 ? "&" + query : "");
            return "https://www.youtube.com" + u.PathAndQuery;
        }

        public static bool IsYouTubeHost(string host)
        {
            return host == "youtube.com" || host.EndsWith(".youtube.com") || host == "www.youtube-nocookie.com";
        }

        public static string VideoId(Uri u)
        {
            if (u == null || !IsYouTubeHost(u.Host) || u.AbsolutePath != "/watch") return null;
            Match m = Regex.Match(u.Query, @"[?&]v=([A-Za-z0-9_-]{11})");
            return m.Success ? m.Groups[1].Value : null;
        }
    }

    class Settings
    {
        public bool Pinned = true;
        public bool ForceTop = false;
        public int Opacity = 100;
        public bool AutoMini = true;
        public bool LockAspect = true;
        public bool ReopenLast = false;
        public bool Hotkeys = true;
        public bool TrayHintShown = false;
        public string LastVideo = null;
        public int[] BrowseBounds = null;
        public int[] MiniBounds = null;

        public static readonly string Folder = Path.Combine(
            Environment.ExpandEnvironmentVariables("%LOCALAPPDATA%"), "YouTubeMiniplayer");
        static readonly string FilePath = Path.Combine(Folder, "settings.json");

        public static Settings Load()
        {
            try
            {
                var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath));
                if (s != null)
                {
                    s.Opacity = Math.Max(20, Math.Min(100, s.Opacity));
                    return s;
                }
            }
            catch (Exception) { } // missing or damaged file: start with defaults
            return new Settings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
