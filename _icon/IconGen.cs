// 图标生成器（开发工具，不参与正式构建）
// 用法：make-icon.ps1  → 输出 app.ico 到项目根，preview.png 供检查
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using StardewSaveTransfer;

class IconGen
{
    static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    static void Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : ".";
        string ico = args.Length > 1 ? args[1] : Path.Combine(outDir, "app.ico");

        foreach (int s in Sizes)
            using (Bitmap b = Render(s))
                b.Save(Path.Combine(outDir, "icon_" + s.ToString("000") + ".png"), ImageFormat.Png);

        WriteIco(ico, Sizes);
        ComposePreview(Path.Combine(outDir, "preview.png"));
        Console.WriteLine("ICON OK -> " + ico);
    }

    /// <summary>圆角底板 + 金色标识。size 越小细节越少，保证 16px 也认得出。</summary>
    static Bitmap Render(int size)
    {
        Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float pad = Math.Max(0.5f, size * 0.012f);
            RectangleF tile = new RectangleF(pad, pad, size - pad * 2, size - pad * 2);
            float radius = size * 0.235f;

            using (GraphicsPath path = Round(tile, radius))
            {
                // 顶亮底暗的竖向渐变即可，别单独叠高光块（会看出一个内嵌矩形）
                using (LinearGradientBrush lb = new LinearGradientBrush(
                    new RectangleF(tile.X, tile.Y - 1, tile.Width, tile.Height + 2),
                    Color.FromArgb(38, 33, 24), Color.FromArgb(11, 10, 7), 90f))
                    g.FillPath(lb, path);

                float bw = Math.Max(1f, size * 0.011f);
                int ba = size >= 48 ? 150 : 105;
                using (Pen pen = new Pen(Color.FromArgb(ba, Logo.Gold), bw))
                    g.DrawPath(pen, path);
            }

            int detail = size >= 48 ? 2 : (size >= 24 ? 1 : 0);
            float inset = size <= 20 ? size * 0.085f : size * 0.175f;
            Logo.DrawMark(g, new RectangleF(inset, inset, size - inset * 2, size - inset * 2), 1f, detail);
        }
        return bmp;
    }

    static GraphicsPath Round(RectangleF r, float radius)
    {
        GraphicsPath p = new GraphicsPath();
        float d = radius * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---------------------------------------------------------------- ICO

    static void WriteIco(string path, int[] sizes)
    {
        Bitmap[] bmps = new Bitmap[sizes.Length];
        byte[][] data = new byte[sizes.Length][];
        try
        {
            for (int i = 0; i < sizes.Length; i++)
            {
                bmps[i] = Render(sizes[i]);
                data[i] = sizes[i] >= 128 ? ToPng(bmps[i]) : ToBmp(bmps[i]);
            }
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                w.Write((short)0);
                w.Write((short)1);
                w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((short)1);
                    w.Write((short)32);
                    w.Write(data[i].Length);
                    w.Write(offset);
                    offset += data[i].Length;
                }
                for (int i = 0; i < data.Length; i++) w.Write(data[i]);
            }
        }
        finally
        {
            foreach (Bitmap b in bmps) if (b != null) b.Dispose();
        }
    }

    static byte[] ToPng(Bitmap bmp)
    {
        using (MemoryStream ms = new MemoryStream())
        {
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
    }

    /// <summary>32bpp BMP 条目：BITMAPINFOHEADER + 自下而上的 BGRA + 1bpp AND 掩码。</summary>
    static byte[] ToBmp(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        int xorStride = w * 4;
        int andStride = ((w + 31) / 32) * 4;
        int imgSize = xorStride * h + andStride * h;
        byte[] buf = new byte[40 + imgSize];
        using (MemoryStream ms = new MemoryStream(buf))
        using (BinaryWriter bw = new BinaryWriter(ms))
        {
            bw.Write(40);
            bw.Write(w);
            bw.Write(h * 2);
            bw.Write((short)1);
            bw.Write((short)32);
            bw.Write(0);
            bw.Write(imgSize);
            bw.Write(0);
            bw.Write(0);
            bw.Write(0);
            bw.Write(0);

            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    bw.Write(c.B);
                    bw.Write(c.G);
                    bw.Write(c.R);
                    bw.Write(c.A);
                }

            for (int y = h - 1; y >= 0; y--)
            {
                byte[] row = new byte[andStride];
                for (int x = 0; x < w; x++)
                    if (bmp.GetPixel(x, y).A == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                bw.Write(row);
            }
        }
        return buf;
    }

    /// <summary>把 256/64/48/32/24/16 摆在深色底上，方便肉眼检查。</summary>
    static void ComposePreview(string path)
    {
        using (Bitmap canvas = new Bitmap(680, 300, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.FromArgb(14, 13, 10));
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            using (Bitmap big = Render(256))
                g.DrawImage(big, 16, 16, 256, 256);

            int x = 300;
            int[] row = { 64, 48, 32, 24, 16 };
            int y = 16;
            foreach (int s in row)
            {
                using (Bitmap b = Render(s))
                    g.DrawImage(b, x, y, s, s);
                x += s + 18;
            }

            // 深色任务栏底色，看小尺寸在深色上的辨识度
            using (SolidBrush bar = new SolidBrush(Color.FromArgb(32, 32, 32)))
                g.FillRectangle(bar, 0, 288, 680, 12);
            canvas.Save(path, ImageFormat.Png);
        }
    }
}
