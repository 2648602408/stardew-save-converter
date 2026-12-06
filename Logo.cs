using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace StardewSaveTransfer
{
    /// <summary>
    /// 程序标识：金色六边形（晶片/晶圆）× 双向箭头（存档转换）。
    /// 纯矢量绘制，图标和开场动画共用同一套几何，任意尺寸都清晰。
    /// 配色与 Ui.Primary / Ui.Bg 保持一致（这里不引用 Ui，方便图标生成工具单独编译）。
    /// </summary>
    static class Logo
    {
        public static readonly Color Gold = Color.FromArgb(232, 182, 94);
        public static readonly Color GoldHi = Color.FromArgb(246, 209, 145);
        public static readonly Color Ink = Color.FromArgb(20, 17, 12);

        /// <summary>尖顶六边形顶点（-90° 起，每 60° 一个）。</summary>
        public static PointF[] Hex(PointF c, float r)
        {
            PointF[] v = new PointF[6];
            for (int i = 0; i < 6; i++)
            {
                double a = (-90 + i * 60) * Math.PI / 180.0;
                v[i] = new PointF(c.X + (float)(Math.Cos(a) * r), c.Y + (float)(Math.Sin(a) * r));
            }
            return v;
        }

        /// <summary>
        /// 画标识。
        /// </summary>
        /// <param name="box">正方形绘制区域</param>
        /// <param name="p">组装进度 0→1：六边形描边 → 箭头滑入 → 节点亮起（图标传 1）</param>
        /// <param name="detail">2=完整线稿，1=实心六边形+镂空箭头，0=仅实心六边形（16px 用）</param>
        public static void DrawMark(Graphics g, RectangleF box, float p, int detail)
        {
            float size = Math.Min(box.Width, box.Height);
            if (size < 2f) return;
            PointF c = new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f);
            float r = size * 0.46f;
            PointF[] v = Hex(c, r);

            if (detail <= 1)
            {
                if (detail == 0)
                {
                    PointF[] small = Hex(c, r * 0.98f);
                    using (SolidBrush b = new SolidBrush(Gold)) g.FillPolygon(b, small);
                    return;
                }
                using (SolidBrush b = new SolidBrush(Gold))
                    g.FillPolygon(b, v);
                DrawArrows(g, c, r, 1f, Ink, Math.Max(1.2f, size * 0.105f), false, false);
                return;
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;

            // ---- 六边形：六条边依次画出
            float w = Math.Max(1f, size * 0.048f);
            using (Pen glow = new Pen(Color.FromArgb(18, Gold), w * 1.7f))
            using (Pen pen = new Pen(Gold, w))
            {
                glow.StartCap = glow.EndCap = LineCap.Round;
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                for (int i = 0; i < 6; i++)
                {
                    float local = Clamp01((p - i * 0.08f) / 0.46f);
                    if (local <= 0f) continue;
                    PointF a = v[i];
                    PointF b = v[(i + 1) % 6];
                    PointF e = new PointF(a.X + (b.X - a.X) * local, a.Y + (b.Y - a.Y) * local);
                    g.DrawLine(glow, a, e);
                    g.DrawLine(pen, a, e);
                }
            }

            // ---- 双向箭头：六边形画到一半后从两侧滑入
            float swapT = Clamp01((p - 0.48f) / 0.40f);
            if (swapT > 0f)
                DrawArrows(g, c, r, EaseOut(swapT), Gold, Math.Max(1.2f, size * 0.052f), true, true);

            // ---- 三个顶点节点：最后亮起
            float nodeT = Clamp01((p - 0.82f) / 0.18f);
            if (nodeT > 0f)
            {
                float nr = Math.Max(0.9f, size * 0.022f) * EaseOut(nodeT);
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(235 * nodeT), GoldHi)))
                {
                    for (int i = 0; i < 6; i += 2) g.FillEllipse(b, v[i].X - nr, v[i].Y - nr, nr * 2, nr * 2);
                }
            }
        }

        /// <summary>双向箭头（⇄）：上下两条，头部朝相反方向。</summary>
        static void DrawArrows(Graphics g, PointF c, float r, float t, Color color, float w,
            bool glow, bool slide)
        {
            float off = r * 0.30f;          // 两条箭头到中线的距离
            float half = r * 0.56f;         // 箭头半长
            float head = r * 0.28f;         // 箭头头部尺寸
            float dx = slide ? (1f - t) * r * 0.55f : 0f;
            int alpha = slide ? (int)(255 * Clamp01(t * 1.15f)) : 255;
            if (alpha <= 3) return;

            Color col = Color.FromArgb(alpha, color);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            PointF upFrom = new PointF(c.X - half - dx, c.Y - off);
            PointF upTo = new PointF(c.X + half + dx, c.Y - off);
            PointF dnFrom = new PointF(c.X + half + dx, c.Y + off);
            PointF dnTo = new PointF(c.X - half - dx, c.Y + off);

            if (glow)
            {
                using (Pen gp = new Pen(Color.FromArgb(alpha / 6, color), w * 2.6f))
                {
                    gp.StartCap = gp.EndCap = LineCap.Round;
                    gp.LineJoin = LineJoin.Round;
                    g.DrawLine(gp, upFrom, upTo);
                    g.DrawLine(gp, dnFrom, dnTo);
                }
            }

            using (Pen pen = new Pen(col, w))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                // 上箭头 →
                g.DrawLine(pen, upFrom, new PointF(upTo.X - head * 0.55f, upTo.Y));
                g.DrawLines(pen, new PointF[] {
                    new PointF(upTo.X - head, upTo.Y - head * 0.72f),
                    upTo,
                    new PointF(upTo.X - head, upTo.Y + head * 0.72f) });

                // 下箭头 ←
                g.DrawLine(pen, dnFrom, new PointF(dnTo.X + head * 0.55f, dnTo.Y));
                g.DrawLines(pen, new PointF[] {
                    new PointF(dnTo.X + head, dnTo.Y - head * 0.72f),
                    dnTo,
                    new PointF(dnTo.X + head, dnTo.Y + head * 0.72f) });
            }
        }

        static float Clamp01(float t)
        {
            if (t < 0f) return 0f;
            if (t > 1f) return 1f;
            return t;
        }

        static float EaseOut(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float u = 1f - t;
            return 1f - u * u * u;
        }
    }
}
