using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("YouTube Miniplayer Setup")]
[assembly: AssemblyProduct("YouTube Miniplayer")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace YouTubeMiniSetup
{
    // One program, two jobs: run it to install; the copy it leaves behind as Uninstall.exe removes the app.
    // Everything is per user, so no administrator rights are needed.
    // Options: /quiet  /desktop  /startup  /uninstall  /removedata
    static class Program
    {
        public static string[] Args;

        public static bool Has(string option)
        {
            return Array.Exists(Args, delegate(string a) { return a.Equals(option, StringComparison.OrdinalIgnoreCase); });
        }

        [STAThread]
        static int Main(string[] args)
        {
            Args = args;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool removing = Has("/uninstall") ||
                Path.GetFileName(Application.ExecutablePath).Equals("Uninstall.exe", StringComparison.OrdinalIgnoreCase);
            if (Has("/quiet"))
            {
                try
                {
                    if (removing) Installer.Uninstall(Has("/removedata"));
                    else Installer.Install(Has("/desktop"), Has("/startup") || Installer.StartsWithWindows);
                    return 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }
            Application.Run(new SetupForm(removing));
            return 0;
        }
    }

    static class Installer
    {
        public const string AppName = "YouTube Miniplayer";
        const string ExeName = AppName + ".exe";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\YouTubeMiniplayer";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static readonly string[] Files =
        {
            ExeName, "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll",
            "WebView2 License.txt"
        };

        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public static readonly string Folder = Path.Combine(Local, "Programs", AppName);
        static readonly string DataFolder = Path.Combine(Local, "YouTubeMiniplayer");
        public static readonly string Exe = Path.Combine(Folder, ExeName);
        static readonly string Remover = Path.Combine(Folder, "Uninstall.exe");
        static readonly string StartLink = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
        static readonly string DesktopLink = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

        public static bool Installed { get { return File.Exists(Exe); } }
        public static bool HasDesktopLink { get { return File.Exists(DesktopLink); } }

        public static bool StartsWithWindows
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("YouTubeMiniplayer") != null; }
        }

        public static void Install(bool desktop, bool startup)
        {
            CloseApp();
            Directory.CreateDirectory(Folder);
            foreach (string name in Files) Retry(delegate { Extract(name); });
            string self = Application.ExecutablePath;
            if (!self.Equals(Remover, StringComparison.OrdinalIgnoreCase))
                Retry(delegate { File.Copy(self, Remover, true); });

            MakeShortcut(StartLink);
            if (desktop) MakeShortcut(DesktopLink);

            using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (startup) run.SetValue("YouTubeMiniplayer", "\"" + Exe + "\" --tray");
                else run.DeleteValue("YouTubeMiniplayer", false);
            }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Folder);
                k.SetValue("UninstallString", "\"" + Remover + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + Remover + "\" /uninstall /quiet");
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
                k.SetValue("EstimatedSize", (int)FolderKb());
            }
        }

        public static void Uninstall(bool removeData)
        {
            CloseApp();
            foreach (string name in Files) Retry(delegate { File.Delete(Path.Combine(Folder, name)); });
            File.Delete(StartLink);
            File.Delete(DesktopLink);
            using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey)) run.DeleteValue("YouTubeMiniplayer", false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            if (removeData && Directory.Exists(DataFolder)) Retry(delegate { Directory.Delete(DataFolder, true); });

            // A running program can't delete itself, so a hidden prompt does it a moment after we exit.
            if (File.Exists(Remover))
            {
                var cmd = new ProcessStartInfo("cmd.exe",
                    "/c ping -n 4 127.0.0.1 >nul & del \"" + Remover + "\" & rd \"" + Folder + "\"");
                cmd.CreateNoWindow = true;
                cmd.UseShellExecute = false;
                cmd.WorkingDirectory = Path.GetTempPath();
                Process.Start(cmd);
            }
        }

        // Asks a running player to save its settings and quit.
        static void CloseApp()
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", "YouTubeMiniplayer-" + Environment.UserName, PipeDirection.Out))
                {
                    pipe.Connect(300);
                    using (var w = new StreamWriter(pipe)) w.WriteLine("--quit");
                }
                Thread.Sleep(1500);
            }
            catch (TimeoutException) { }        // not running
            catch (IOException) { }
        }

        static void Extract(string name)
        {
            using (Stream from = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (FileStream to = File.Create(Path.Combine(Folder, name)))
                from.CopyTo(to);
        }

        static long FolderKb()
        {
            long total = 0;
            foreach (FileInfo f in new DirectoryInfo(Folder).GetFiles()) total += f.Length;
            return total / 1024;
        }

        // Files can stay locked for a few seconds while the player shuts down.
        static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (DirectoryNotFoundException) { return; }
                catch (IOException) { if (i == 20) throw; }
                catch (UnauthorizedAccessException) { if (i == 20) throw; }
                Thread.Sleep(400);
            }
        }

        static void MakeShortcut(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = Exe;
            link.WorkingDirectory = Folder;
            link.Description = "Watch YouTube in a small window on top of everything";
            link.Save();
            Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    class SetupForm : Form
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        readonly bool removing;
        readonly float scale;
        readonly Label status = new Label();
        readonly CheckBox first = new CheckBox(), second = new CheckBox();
        readonly Button go = new Button();
        bool done;

        public SetupForm(bool uninstall)
        {
            removing = uninstall;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            bool update = !removing && Installer.Installed;

            Text = removing ? "Uninstall YouTube Miniplayer" : "YouTube Miniplayer Setup";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 24, 28);
            ForeColor = Color.FromArgb(235, 235, 235);
            Font = new Font("Segoe UI", 14f * scale, GraphicsUnit.Pixel);
            ClientSize = new Size(S(460), S(250));

            var picture = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Bounds = Box(24, 24, 72, 72) };
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            using (var icon = new Icon(s, 128, 128)) picture.Image = icon.ToBitmap();
            var title = new Label { Text = "YouTube Miniplayer", Bounds = Box(112, 28, 330, 34), Font = new Font("Segoe UI Semibold", 22f * scale, GraphicsUnit.Pixel) };
            status.Bounds = Box(113, 64, 330, 44);
            status.ForeColor = Color.FromArgb(170, 170, 178);
            status.Text = removing ? "Remove the player from this PC?"
                : update ? "Already installed. This will update it." : "YouTube in a small window, on top of everything.";

            first.Bounds = Box(28, 118, 410, 26);
            second.Bounds = Box(28, 148, 410, 26);
            first.Text = removing ? "Also delete my settings and YouTube sign-in" : "Add a desktop shortcut";
            second.Text = "Start in the tray when I sign in to Windows";
            // When updating, start from the choices already in place.
            first.Checked = !removing && (!update || Installer.HasDesktopLink);
            second.Checked = update && Installer.StartsWithWindows;
            second.Visible = !removing;

            go.Bounds = Box(316, 196, 120, 36);
            go.Text = removing ? "Uninstall" : update ? "Update" : "Install";
            go.FlatStyle = FlatStyle.Flat;
            go.FlatAppearance.BorderSize = 0;
            go.BackColor = Color.FromArgb(232, 40, 100);
            go.ForeColor = Color.White;
            go.Click += delegate { Go(); };
            AcceptButton = go;
            Controls.AddRange(new Control[] { picture, title, status, first, second, go });
        }

        int S(int px) { return (int)Math.Round(px * scale); }
        Rectangle Box(int x, int y, int w, int h) { return new Rectangle(S(x), S(y), S(w), S(h)); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        }

        void Go()
        {
            if (done)
            {
                if (!removing) Process.Start(Installer.Exe);
                Close();
                return;
            }
            go.Enabled = first.Enabled = second.Enabled = false;
            status.Text = removing ? "Removing..." : "Installing...";
            Refresh();
            try
            {
                if (removing) Installer.Uninstall(first.Checked);
                else Installer.Install(first.Checked, second.Checked);
                done = true;
                first.Visible = second.Visible = false;
                status.Text = removing ? "The player has been removed." : "Installed. Look for its icon in the tray by the clock.";
                go.Text = removing ? "Close" : "Open player";
            }
            catch (Exception ex)
            {
                first.Enabled = second.Enabled = true;
                status.Text = "That didn't work.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            go.Enabled = true;
        }
    }
}
