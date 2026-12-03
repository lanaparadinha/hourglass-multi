using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle(HourglassMulti.AppInfo.Name)]
[assembly: System.Reflection.AssemblyProduct(HourglassMulti.AppInfo.Name)]
[assembly: System.Reflection.AssemblyVersion(HourglassMulti.AppInfo.Version + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(HourglassMulti.AppInfo.Version + ".0")]

namespace HourglassMulti
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "HourglassMulti_" + MainForm.DataDir.ToLowerInvariant().GetHashCode().ToString("X8"), out created))
            {
                if (!created)
                {
                    MessageBox.Show("Hourglass já está aberto. Use \"+ New timer\" na janela existente.", "Hourglass");
                    return;
                }
                Application.ThreadException += (s, e) => LogError(e.Exception);
                Ui.InitDpi();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }

        static void LogError(Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HourglassMulti");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now + "\r\n" + ex + "\r\n\r\n");
            }
            catch (Exception) { }
        }
    }

    static class Ui
    {
        static float scale = 1f;
        static Icon icon;

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        public static void InitDpi()
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        }

        public static int Px(int v) { return (int)Math.Round(v * scale); }

        public static Icon AppIcon
        {
            get
            {
                if (icon == null)
                {
                    var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
                    icon = s != null ? new Icon(s) : DrawIcon();
                }
                return icon;
            }
        }

        static Icon DrawIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    var frame = Color.FromArgb(70, 50, 30);
                    using (var b = new SolidBrush(frame))
                    {
                        g.FillRectangle(b, 5, 2, 22, 4);
                        g.FillRectangle(b, 5, 26, 22, 4);
                    }
                    var glass = new[] { new PointF(8, 6), new PointF(24, 6), new PointF(17.5f, 16), new PointF(24, 26), new PointF(8, 26), new PointF(14.5f, 16) };
                    using (var b = new SolidBrush(Color.FromArgb(225, 240, 255))) g.FillPolygon(b, glass);
                    using (var b = new SolidBrush(Color.FromArgb(235, 175, 60)))
                    {
                        g.FillPolygon(b, new[] { new PointF(11, 10), new PointF(21, 10), new PointF(16, 15) });
                        g.FillPolygon(b, new[] { new PointF(16, 19), new PointF(22, 25), new PointF(10, 25) });
                        g.FillRectangle(b, 15.4f, 15, 1.2f, 5);
                    }
                    using (var p = new Pen(Color.FromArgb(60, 90, 130), 1.4f)) g.DrawPolygon(p, glass);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        // ---- piscar a barra de tarefas
        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        /// <summary>Recoloca a janela no topo da pilha "sempre visível", sem roubar o foco.</summary>
        public static void KeepOnTop(Form f)
        {
            try { SetWindowPos(f.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); } // HWND_TOPMOST; NOSIZE|NOMOVE|NOACTIVATE
            catch (Exception) { }
        }

        /// <summary>Pisca a barra de tarefas. count = 0: até a janela receber foco.</summary>
        public static void FlashWindow(Form f, uint count)
        {
            try
            {
                var fi = new FLASHWINFO();
                fi.cbSize = (uint)Marshal.SizeOf(fi);
                fi.hwnd = f.Handle;
                fi.dwFlags = count == 0 ? 3u | 12u : 3u; // FLASHW_ALL (| FLASHW_TIMERNOFG)
                fi.uCount = count == 0 ? uint.MaxValue : count;
                FlashWindowEx(ref fi);
            }
            catch (Exception) { }
        }
    }

    /// <summary>Gera em memória um som de "sino" (WAV), sem precisar de arquivo externo.</summary>
    static class Chime
    {
        public static Stream CreateWav()
        {
            const int rate = 22050;
            double seconds = 1.6;
            int n = (int)(rate * seconds);
            var samples = new short[n];
            // dois toques: dó e mi agudos, com decaimento exponencial
            AddTone(samples, rate, 0.00, 1046.5, 0.45);
            AddTone(samples, rate, 0.25, 1318.5, 0.40);
            AddTone(samples, rate, 0.50, 1568.0, 0.35);

            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            int dataLen = n * 2;
            w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + dataLen);
            w.Write(new[] { 'W', 'A', 'V', 'E' });
            w.Write(new[] { 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(dataLen);
            foreach (var s in samples) w.Write(s);
            w.Flush();
            ms.Position = 0;
            return ms;
        }

        static void AddTone(short[] buf, int rate, double startSec, double freq, double amp)
        {
            int start = (int)(startSec * rate);
            for (int i = start; i < buf.Length; i++)
            {
                double t = (i - start) / (double)rate;
                double env = Math.Exp(-t * 4.0) * Math.Min(1.0, t * 200);
                double v = amp * env * (Math.Sin(2 * Math.PI * freq * t) + 0.3 * Math.Sin(4 * Math.PI * freq * t));
                int s = buf[i] + (int)(v * 32767 * 0.6);
                buf[i] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, s));
            }
        }
    }
}
