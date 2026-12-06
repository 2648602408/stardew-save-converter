using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Runtime.InteropServices;

class Shot
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [STAThread]
    static void Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
        string outp = args.Length > 0 ? args[0] : "screen.png";
        int delay = args.Length > 1 ? int.Parse(args[1]) : 0;
        if (delay > 0) System.Threading.Thread.Sleep(delay);

        // win 模式：直接打印指定标题的窗口，不依赖前台/不被别的窗口遮挡
        if (args.Length >= 3 && args[2] == "win")
        {
            string title = args.Length >= 4 ? args[3] : "星露谷存档转换器";
            IntPtr h = FindWindow(null, title);
            if (h == IntPtr.Zero) { Console.WriteLine("window not found: " + title); Environment.Exit(2); }
            RECT rc; GetWindowRect(h, out rc);
            int w = rc.Right - rc.Left, ht = rc.Bottom - rc.Top;
            using (Bitmap b = new Bitmap(w, ht))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    IntPtr hdc = g.GetHdc();
                    PrintWindow(h, hdc, 2);
                    g.ReleaseHdc(hdc);
                }
                if (args.Length >= 8)
                {
                    Rectangle cr = new Rectangle(int.Parse(args[4]), int.Parse(args[5]), int.Parse(args[6]), int.Parse(args[7]));
                    using (Bitmap c = new Bitmap(cr.Width, cr.Height))
                    {
                        using (Graphics g2 = Graphics.FromImage(c)) g2.DrawImage(b, new Rectangle(0, 0, cr.Width, cr.Height), cr, GraphicsUnit.Pixel);
                        c.Save(outp, ImageFormat.Png);
                    }
                }
                else b.Save(outp, ImageFormat.Png);
            }
            Console.WriteLine("window=" + w + "x" + ht + " rect=" + rc.Left + "," + rc.Top);
            return;
        }

        Rectangle r = SystemInformation.VirtualScreen;
        if (args.Length >= 6)
            r = new Rectangle(int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]));
        Console.WriteLine("screen=" + r);
        using (Bitmap b = new Bitmap(r.Width, r.Height))
        {
            using (Graphics g = Graphics.FromImage(b))
                g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size);
            b.Save(outp, ImageFormat.Png);
        }
    }
}
