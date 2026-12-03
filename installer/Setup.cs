using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using HourglassMulti;

[assembly: AssemblyTitle("Hourglass Multi Setup")]
[assembly: AssemblyProduct(AppInfo.Name)]
[assembly: AssemblyVersion(AppInfo.Version + ".0")]
[assembly: AssemblyFileVersion(AppInfo.Version + ".0")]

namespace HourglassSetup
{
    /// <summary>
    /// Instalador por usuário (não precisa de administrador).
    ///   HourglassSetup.exe              -> janela de instalação
    ///   HourglassSetup.exe /silent      -> instala sem perguntar
    ///   uninstall.exe /uninstall        -> desinstala (usado por "Aplicativos instalados")
    /// </summary>
    static class Program
    {
        public const string AppId = "HourglassMulti";
        public const string ExeName = "Hourglass.exe";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Hourglass"); } }
        static string AppPath { get { return Path.Combine(InstallDir, ExeName); } }
        static string UninstallerPath { get { return Path.Combine(InstallDir, "uninstall.exe"); } }
        static string StartMenuLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Hourglass.lnk"); } }
        static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Hourglass.lnk"); } }
        static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HourglassMulti"); } }

        public static bool IsInstalled { get { return File.Exists(AppPath); } }
        public static bool HasDesktopLink { get { return File.Exists(DesktopLink); } }
        public static bool StartsWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(AppId) != null;
            }
        }

        static Icon icon;
        public static Icon SetupIcon
        {
            get
            {
                if (icon == null)
                {
                    var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
                    icon = s != null ? new Icon(s) : SystemIcons.Application;
                }
                return icon;
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
            bool silent = args.Any(a => a.Equals("/silent", StringComparison.OrdinalIgnoreCase) || a.Equals("/S", StringComparison.Ordinal));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if (uninstall) return Uninstall(silent) ? 0 : 1;
                if (silent) { Install(HasDesktopLink, StartsWithWindows, false, true); return 0; }
                Application.Run(new SetupForm());
                return 0;
            }
            catch (Exception ex)
            {
                if (!silent) MessageBox.Show("Error: " + ex.Message, AppInfo.Name + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }

        // ------------------------------------------------------------------ instalar

        public static void Install(bool desktop, bool startup, bool launch, bool silent)
        {
            if (!CloseRunningApp(silent)) throw new Exception("Hourglass is still running. Close it and try again.");

            Directory.CreateDirectory(InstallDir);
            using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream(ExeName))
            {
                if (res == null) throw new Exception("Installer is corrupted (payload missing).");
                using (var f = File.Create(AppPath)) res.CopyTo(f);
            }
            string self = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(UninstallerPath), StringComparison.OrdinalIgnoreCase))
                File.Copy(self, UninstallerPath, true);

            CreateShortcut(StartMenuLink, AppPath);
            if (desktop) CreateShortcut(DesktopLink, AppPath);
            else if (File.Exists(DesktopLink)) File.Delete(DesktopLink);

            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (startup) k.SetValue(AppId, "\"" + AppPath + "\"");
                else if (k.GetValue(AppId) != null) k.DeleteValue(AppId);
            }

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppInfo.Name);
                k.SetValue("DisplayVersion", AppInfo.Version);
                k.SetValue("Publisher", "hourglass-multi");
                k.SetValue("DisplayIcon", AppPath);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + UninstallerPath + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + UninstallerPath + "\" /uninstall /silent");
                k.SetValue("URLInfoAbout", AppInfo.RepoUrl);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)Math.Max(1, (new FileInfo(AppPath).Length + new FileInfo(UninstallerPath).Length) / 1024), RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }

            if (launch) Process.Start(new ProcessStartInfo(AppPath) { WorkingDirectory = InstallDir });
        }

        // ------------------------------------------------------------------ desinstalar

        static bool Uninstall(bool silent)
        {
            if (!silent && MessageBox.Show("Uninstall " + AppInfo.Name + "?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;
            if (!CloseRunningApp(silent))
            {
                if (!silent) MessageBox.Show("Close Hourglass and try again.", AppInfo.Name);
                return false;
            }

            bool removeData = false;
            if (!silent && Directory.Exists(DataDir))
                removeData = MessageBox.Show("Also delete your saved timers and settings?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

            TryDelete(StartMenuLink);
            TryDelete(DesktopLink);
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (k != null && k.GetValue(AppId) != null) k.DeleteValue(AppId);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            TryDelete(AppPath);
            if (removeData) { try { Directory.Delete(DataDir, true); } catch (Exception) { } }

            // o próprio uninstall.exe está rodando dentro da pasta: apaga a pasta depois que ele sair
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + InstallDir + "\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            if (!silent) MessageBox.Show(AppInfo.Name + " was uninstalled.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        // ------------------------------------------------------------------ utilitários

        static bool CloseRunningApp(bool silent)
        {
            var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName))
                .Where(p => IsOurs(p)).ToList();
            if (procs.Count == 0) return true;
            if (!silent && MessageBox.Show("Hourglass is running and needs to be closed. Your timers are saved and will be restored.\n\nClose it now?",
                    AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return false;
            foreach (var p in procs)
            {
                try
                {
                    p.CloseMainWindow();
                    if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch (Exception) { }
            }
            return true;
        }

        static bool IsOurs(Process p)
        {
            try { return string.Equals(Path.GetFullPath(p.MainModule.FileName), Path.GetFullPath(AppPath), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }

        static void CreateShortcut(string lnkPath, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object lnk = null;
            try
            {
                lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Multiple countdown timers in one window" });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            }
            finally
            {
                if (lnk != null) Marshal.FinalReleaseComObject(lnk);
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    class SetupForm : Form
    {
        readonly CheckBox chkDesktop, chkStartup, chkLaunch;
        readonly Button btnInstall, btnCancel;

        public SetupForm()
        {
            bool installed = Program.IsInstalled;
            Text = AppInfo.Name + " " + AppInfo.Version + " Setup";
            Icon = Program.SetupIcon;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(440, 280);
            BackColor = Color.White;

            var pic = new PictureBox { Image = new Icon(Program.SetupIcon, 48, 48).ToBitmap(), SizeMode = PictureBoxSizeMode.CenterImage, Bounds = new Rectangle(20, 20, 48, 48) };
            var lblTitle = new Label { Text = AppInfo.Name + " " + AppInfo.Version, Font = new Font("Segoe UI Semibold", 14f), AutoSize = true, Location = new Point(80, 18) };
            var lblDesc = new Label
            {
                Text = installed
                    ? "A version is already installed. It will be updated.\r\nYour timers and settings are kept."
                    : "Multiple countdown timers in one window.",
                AutoSize = true,
                ForeColor = Color.FromArgb(90, 90, 90),
                Location = new Point(82, 50)
            };
            var lblPath = new Label { Text = "Install folder:\r\n" + Program.InstallDir, AutoSize = true, ForeColor = Color.FromArgb(110, 110, 110), Location = new Point(22, 98) };

            chkDesktop = new CheckBox { Text = "Create a desktop shortcut", AutoSize = true, Location = new Point(24, 145), Checked = !installed || Program.HasDesktopLink };
            chkStartup = new CheckBox { Text = "Start Hourglass when Windows starts", AutoSize = true, Location = new Point(24, 170), Checked = Program.StartsWithWindows };
            chkLaunch = new CheckBox { Text = "Open Hourglass when finished", AutoSize = true, Location = new Point(24, 195), Checked = true };

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 50, BackColor = Color.FromArgb(240, 240, 240) };
            btnInstall = new Button { Text = installed ? "Update" : "Install", Size = new Size(90, 28), Location = new Point(ClientSize.Width - 200, 11) };
            btnCancel = new Button { Text = "Cancel", Size = new Size(90, 28), Location = new Point(ClientSize.Width - 102, 11), DialogResult = DialogResult.Cancel };
            btnInstall.Click += BtnInstall_Click;
            bar.Controls.Add(btnInstall);
            bar.Controls.Add(btnCancel);

            Controls.AddRange(new Control[] { pic, lblTitle, lblDesc, lblPath, chkDesktop, chkStartup, chkLaunch, bar });
            AcceptButton = btnInstall;
            CancelButton = btnCancel;
        }

        void BtnInstall_Click(object sender, EventArgs e)
        {
            btnInstall.Enabled = btnCancel.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                Program.Install(chkDesktop.Checked, chkStartup.Checked, chkLaunch.Checked, false);
                Cursor = Cursors.Default;
                MessageBox.Show(this, AppInfo.Name + " was installed.\r\n\r\nYou can find it in the Start menu, and uninstall it from Settings > Apps.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                btnInstall.Enabled = btnCancel.Enabled = true;
            }
        }
    }
}
