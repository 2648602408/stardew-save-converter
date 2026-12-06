using System;
using System.Text;
using System.Runtime.InteropServices;

class ClickTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);
    delegate bool EnumProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    const uint WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;

    static IntPtr found = IntPtr.Zero;
    static string want = "";

    static bool Cb(IntPtr h, IntPtr lp)
    {
        StringBuilder sb = new StringBuilder(256);
        GetWindowText(h, sb, 256);
        if (sb.ToString() == want) { found = h; return false; }
        return true;
    }

    static void Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "at";
        IntPtr main = FindWindow(null, "星露谷存档转换器");
        if (main == IntPtr.Zero) { Console.WriteLine("main window not found"); Environment.Exit(2); }

        if (mode == "at" && args.Length >= 3)
        {
            POINT p = new POINT();
            p.X = int.Parse(args[1]);
            p.Y = int.Parse(args[2]);
            IntPtr target = WindowFromPoint(p);
            if (target == IntPtr.Zero) { Console.WriteLine("no window at " + p.X + "," + p.Y); Environment.Exit(3); }
            POINT cp = p;
            ScreenToClient(target, ref cp);
            IntPtr lp = (IntPtr)((cp.Y << 16) | (cp.X & 0xFFFF));
            PostMessage(target, WM_LBUTTONDOWN, (IntPtr)1, lp);
            PostMessage(target, WM_LBUTTONUP, IntPtr.Zero, lp);
            Console.WriteLine("click at " + p.X + "," + p.Y + " -> hwnd 0x" + target.ToInt64().ToString("X") + " client " + cp.X + "," + cp.Y);
            return;
        }

        want = mode;
        EnumChildWindows(main, Cb, IntPtr.Zero);
        if (found == IntPtr.Zero) { Console.WriteLine("control not found: " + want); Environment.Exit(4); }
        IntPtr l = (IntPtr)((10 << 16) | 10);
        PostMessage(found, WM_LBUTTONDOWN, (IntPtr)1, l);
        PostMessage(found, WM_LBUTTONUP, IntPtr.Zero, l);
        Console.WriteLine("clicked " + want);
    }
}
