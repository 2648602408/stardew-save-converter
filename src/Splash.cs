using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace StardewSaveTransfer
{
    /// <summary>
    /// 启动动画（镜头语言参照 ROG 20 周年 Edition 20 开屏：影曜黑 + ROG红 + 矅金光）：
    /// 黑场（标识种子呼吸）→ 红金光束斜穿 → 标识被逐边勾勒 → 点燃（白闪+横向光斑+红晕）
    /// → 金属高光扫过 → HUD 环从 -90° 逐格上电（刻度跟着亮）→ 电路走线 → 三重能量脉冲
    /// → 标题扫描显现 + 金色分隔线 → 副标题字距收拢 → 进度条 → 整体淡出，约 3.3 秒。
    /// 全部按真实时间推进（Stopwatch），与帧率无关；均为矢量绘制。
    /// </summary>
    class SplashForm : Form
    {
        readonly Timer tmr = new Timer();
        readonly Stopwatch sw = new Stopwatch();
        float s = 1f;
        bool fading;

        // 静态底图缓存：近黑底色+暗角，逐帧只贴一次
        Bitmap bgBase;
        int bgW, bgH;

        // ROG 20 周年的红色能量色：只用在光束、点燃晕和脉冲上，主体仍是程序的金
        static readonly Color EnergyRed = Color.FromArgb(236, 60, 44);
        PointF[] motes;
        const int MoteCount = 46;

        const int IntroMs = 3000;
        int fadeStart = IntroMs;
        int fadeMs = 300;

        Font fTitle, fSub, fStatus, fSmall;

        // 逐帧复用的 GDI 对象：原来每帧新建几十支笔/刷子，GC 偶尔顶一下就是一帧顿
        Pen[] streakPens;
        Pen dashPen1, dashPen2;
        Pen hudTr, hudTk, hudP1, hudP2, hudHalo, hudProg;
        SolidBrush barOff, barOn, barGlow;

        public SplashForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(12, 11, 9);   // ROG 式纯黑开场
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            s = Ui.ScaleFactor <= 0 ? 1f : Ui.ScaleFactor;
            fTitle = new Font("Microsoft YaHei UI", 16f * s, FontStyle.Bold);
            fSub = new Font("Microsoft YaHei UI", 8.5f * s);
            fStatus = new Font("Microsoft YaHei UI", 8.5f * s);
            fSmall = new Font("Microsoft YaHei UI", 8f * s);

            Cursor = Cursors.Hand;
            Click += delegate { Skip(); };
            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs k)
            {
                if (k.KeyCode == Keys.Escape || k.KeyCode == Keys.Enter || k.KeyCode == Keys.Space) Skip();
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            sw.Restart();
            tmr.Interval = 8;
            tmr.Tick += Tick;
            tmr.Start();
        }

        void Skip()
        {
            if (fading) return;
            fadeStart = (int)sw.ElapsedMilliseconds;
            fadeMs = 140;
            Invalidate();
        }

        void Tick(object sender, EventArgs e)
        {
            int t = (int)sw.ElapsedMilliseconds;
            if (t >= fadeStart)
            {
                fading = true;
                double k = Math.Min(1.0, (t - fadeStart) / (double)fadeMs);
                try { Opacity = 1.0 - k; } catch { Opacity = 1.0; }
                if (k >= 1.0)
                {
                    tmr.Stop();
                    Close();
                    return;
                }
            }
            Invalidate();
        }

        // ------------------------------------------------------------------ 绘制

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            int W = ClientSize.Width, H = ClientSize.Height;
            if (W <= 0 || H <= 0) return;
            int t = Math.Min((int)sw.ElapsedMilliseconds, fadeStart);

            float cx = W / 2f;
            float cy = H * 0.47f;
            float boxSize = 150 * s;
            float ringR = 128 * s;
            float prog = Ui.EaseOut(Ui.Clamp01((t - 2100f) / 900f));

            // ---- 静态底图（近黑 + 暗角）
            EnsureBackground(W, H);
            g.DrawImageUnscaled(bgBase, 0, 0);

            // ---- 种子：黑场里中央那粒呼吸的金点
            DrawSeed(g, cx, cy, t);

            // ---- 光束：红金两色斜穿暗场（ROG 开屏的"能量注入"镜头）
            DrawStreaks(g, W, H, t);

            // ---- 尘埃粒子
            DrawMotes(g, W, H, t, Ui.Clamp01(t / 500f));

            // ---- 四角框线
            DrawCorners(g, W, H, t);

            // ---- HUD
            DrawHud(g, cx, cy, t, prog);

            // ---- 电路走线：从标识顶点连到 HUD 环
            DrawTraces(g, cx, cy, boxSize, t, ringR);

            // ---- 能量脉冲（标识组装完成的一刻）
            DrawPulses(g, cx, cy, t);

            // ---- 标识
            float markT = Ui.Clamp01((t - 300f) / 1100f);
            if (markT > 0f)
            {
                // 呼吸辉光：外圈 ROG 红、内圈金，标识点燃后一起呼吸
                float glow = 0.55f + 0.45f * (float)Math.Sin(t / 240.0);
                DrawCoreGlow(g, cx, cy, boxSize * 0.95f, (int)(26 * glow * markT), EnergyRed);
                DrawCoreGlow(g, cx, cy, boxSize * 0.62f, (int)(32 * glow * markT), Ui.Primary);

                Logo.DrawMark(g, new RectangleF(cx - boxSize / 2, cy - boxSize / 2, boxSize, boxSize), markT, 2);
                DrawEdgeFlash(g, cx, cy, boxSize, t);
                DrawIgnite(g, cx, cy, boxSize, t);      // 组装完成一刻的白闪 + 红晕扩散
                DrawMetalSweep(g, cx, cy, boxSize, t);  // 一道金属高光斜扫过标识
            }

            // ---- 金色分隔线 + 标题（从左到右扫描显现）
            DrawDivider(g, cx, cy, t);
            DrawTitle(g, cx, cy, t);

            // ---- 副标题
            float subT = Ui.EaseOut(Ui.Clamp01((t - 1700f) / 340f));
            if (subT > 0f)
            {
                // 字距从松到紧收拢（ROG 品牌字的经典入场），透明度同步升起
                float tk = Ui.EaseOut(Ui.Clamp01((t - 1700f) / 620f));
                float tracking = (2.4f + 3.0f * (1f - tk)) * s;
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(150 * subT), Ui.Primary)))
                    DrawTracked(g, "STARDEW VALLEY  ·  SAVE CONVERTER", fSub, b,
                        cx, cy + 224 * s, tracking);
            }

            // ---- 状态行 + 百分比 + 分段进度条
            float barT = Ui.EaseOut(Ui.Clamp01((t - 2100f) / 300f));
            float barW = 380 * s;
            float barX = cx - barW / 2;
            float barY = cy + 276 * s;
            if (barT > 0f)
            {
                string status = prog < 0.45f ? "初始化内核" : (prog < 0.86f ? "载入界面资源" : "准备就绪");
                Color sc = prog >= 0.86f ? Ui.Success : Ui.Muted;
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(200 * barT), sc)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Near;
                    g.DrawString(status, fStatus, b, new PointF(barX, barY - 34 * s), sf);
                    sf.Alignment = StringAlignment.Far;
                    using (SolidBrush pb = new SolidBrush(Color.FromArgb((int)(220 * barT), Ui.Primary)))
                        g.DrawString(((int)(prog * 100)) + "%", fStatus, pb, new PointF(barX + barW, barY - 34 * s), sf);
                }
                DrawBar(g, barX, barY, barW, prog, barT);
            }

            // ---- 底部版本号 + 跳过提示
            float metaT = Ui.EaseOut(Ui.Clamp01((t - 2350f) / 320f));
            if (metaT > 0f)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(120 * metaT), Ui.Faint)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Near;
                    g.DrawString(Ui.AppVersion, fSmall, b, new PointF(34 * s, H - 48 * s), sf);
                    sf.Alignment = StringAlignment.Far;
                    g.DrawString("点击跳过", fSmall, b, new PointF(W - 34 * s, H - 48 * s), sf);
                }
            }
        }

        // ------------------------------------------------------------------ 图层

        void EnsureBackground(int W, int H)
        {
            if (bgBase != null && bgW == W && bgH == H) return;
            if (bgBase != null) { bgBase.Dispose(); bgBase = null; }

            // 近黑底色 + 暗角（ROG 开屏的黑不是纯黑，四角压到快看不见）
            bgBase = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bgBase))
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new Rectangle(0, 0, W, H), Color.FromArgb(17, 15, 12), Color.FromArgb(5, 5, 4), 90f))
            {
                g.FillRectangle(bg, 0, 0, W, H);
                using (GraphicsPath vp = new GraphicsPath())
                {
                    vp.AddEllipse(new RectangleF(-W * 0.25f, -H * 0.35f, W * 1.5f, H * 1.7f));
                    using (PathGradientBrush vg = new PathGradientBrush(vp))
                    {
                        vg.CenterColor = Color.FromArgb(0, 0, 0, 0);
                        vg.SurroundColors = new Color[] { Color.FromArgb(160, 0, 0, 0) };
                        g.FillPath(vg, vp);
                    }
                }
            }

            // 尘埃粒子：固定种子，每次启动分布一致
            Random rnd = new Random(20261206);
            motes = new PointF[MoteCount];
            for (int i = 0; i < MoteCount; i++)
                motes[i] = new PointF((float)rnd.NextDouble(), (float)rnd.NextDouble());
            bgW = W; bgH = H;
        }

        /// <summary>径向辉光：中心 color 向外透明，柔光不叠硬边。</summary>
        static void DrawCoreGlow(Graphics g, float cx, float cy, float radius, int alpha, Color color)
        {
            if (alpha <= 2 || radius < 4f) return;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f);
                using (PathGradientBrush pg = new PathGradientBrush(gp))
                {
                    pg.CenterColor = Color.FromArgb(alpha, color);
                    pg.SurroundColors = new Color[] { Color.FromArgb(0, color) };
                    g.FillPath(pg, gp);
                }
            }
        }

        /// <summary>
        /// 光束：三道红金光斜穿暗场（ROG 开屏的"能量注入"镜头）。
        /// 头部亮点 + 8 段渐隐拖尾，按真实时间推进。
        /// </summary>
        void DrawStreaks(Graphics g, int W, int H, int t)
        {
            // {起始ms, 结束ms, 斜率(px/px), 纵向相位0~1, 是否右→左, 红=1/金=0}
            float[][] cfg =
            {
                new float[] { 150f, 620f, -0.08f, 0.30f, 0f, 1f },
                new float[] { 350f, 820f,  0.12f, 0.52f, 0f, 0f },
                new float[] { 550f, 980f, -0.05f, 0.68f, 1f, 1f },
            };
            float trail = 240 * s;                       // 拖尾长度
            if (streakPens == null)                      // 8 段拖尾笔复用，不再每帧 new 24 支
            {
                streakPens = new Pen[8];
                for (int i = 0; i < 8; i++)
                {
                    streakPens[i] = new Pen(Color.Black);
                    streakPens[i].StartCap = LineCap.Round;
                    streakPens[i].EndCap = LineCap.Round;
                }
            }
            foreach (float[] c in cfg)
            {
                float t0 = c[0], t1 = c[1], slope = c[2], phase = c[3], rtl = c[4], red = c[5];
                float raw = (t - t0) / (t1 - t0);
                if (raw <= 0f || raw > 1f) continue;
                float exitF = raw >= 0.88f ? (1f - raw) / 0.12f : 1f;   // 出场最后 12% 淡出，不硬切
                float k = Ui.EaseInOut(Ui.Clamp01(raw));

                float span = W + trail * 2;
                float headX = rtl == 1f ? span - span * k - trail : span * k - trail;
                float headY = H * phase + slope * (headX - W / 2f);
                float dx = rtl == 1f ? -1f : 1f;         // 拖尾方向：左移的光束拖尾在右侧
                Color col = red == 1f ? EnergyRed : Color.FromArgb(255, 218, 150);

                // 拖尾：8 段，越靠尾越淡越细
                int segs = 8;
                for (int i = 0; i < segs; i++)
                {
                    float f0 = i / (float)segs, f1 = (i + 1) / (float)segs;
                    float x0 = headX - trail * f0 * dx;
                    float x1 = headX - trail * f1 * dx;
                    float y0 = H * phase + slope * (x0 - W / 2f);
                    float y1 = H * phase + slope * (x1 - W / 2f);
                    int a = (int)(150 * (1f - f0) * exitF);
                    Pen p = streakPens[i];
                    p.Color = Color.FromArgb(a, col);
                    p.Width = (2.4f - 1.8f * f0) * s;
                    g.DrawLine(p, x0, y0, x1, y1);
                }
                // 头部亮点 + 光晕
                DrawCoreGlow(g, headX, headY, 26 * s, (int)(110 * exitF), col);
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(230 * exitF), 255, 244, 224)))
                    g.FillEllipse(b, headX - 2.4f * s, headY - 2.4f * s, 4.8f * s, 4.8f * s);
            }
        }

        /// <summary>种子：黑场阶段中央一粒呼吸的金色光点，是标识即将被画出来的"预兆"。</summary>
        void DrawSeed(Graphics g, float cx, float cy, int t)
        {
            // 520 前点亮，520~600 柔和淡出，不再到点瞬间消失
            if (t > 600f) return;
            float k = Math.Min(1f, t / 520f);
            float outF = t > 520f ? Ui.Clamp01((600f - t) / 80f) : 1f;
            float breath = 0.6f + 0.4f * (float)Math.Sin(t / 90.0);
            DrawCoreGlow(g, cx, cy, (10 + 14 * k) * s, (int)(70 * breath * outF), Ui.Primary);
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(220 * breath * outF), 255, 240, 210)))
            {
                float d = 2.6f * s;
                g.FillEllipse(b, cx - d, cy - d, d * 2, d * 2);
            }
        }

        /// <summary>金色分隔线：标题下方从中心向两边展开的细线，正中一颗菱形节点。</summary>
        void DrawDivider(Graphics g, float cx, float cy, int t)
        {
            float k = Ui.EaseOut(Ui.Clamp01((t - 1560f) / 460f));
            if (k <= 0f) return;
            float y = cy + 202 * s;
            float half = 150 * s * k;
            using (Pen p = new Pen(Color.FromArgb((int)(110 * k), Ui.Primary), 1f * s))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - half, y, cx - 8 * s, y);
                g.DrawLine(p, cx + 8 * s, y, cx + half, y);
            }
            // 中心菱形
            float d = 4.2f * s;
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(210 * k), Ui.Primary)))
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddPolygon(new PointF[]
                {
                    new PointF(cx, y - d), new PointF(cx + d, y),
                    new PointF(cx, y + d), new PointF(cx - d, y)
                });
                g.FillPath(b, gp);
            }
        }

        /// <summary>点燃：标识组装完成一刻，中心白闪 + 一圈红晕扩散。</summary>
        void DrawIgnite(Graphics g, float cx, float cy, float boxSize, int t)
        {
            float it = (t - 1250f) / 450f;
            if (it <= 0f || it >= 1f) return;
            float k = Ui.EaseOut(it);

            // 白闪：快出
            DrawCoreGlow(g, cx, cy, (30 + 90 * k) * s, (int)(200 * (1f - k)), Color.FromArgb(255, 250, 238));
            // 红晕：慢散
            DrawCoreGlow(g, cx, cy, (60 + 220 * k) * s, (int)(80 * (1f - k)), EnergyRed);
            // 横向镜头光斑：一道细光线从中心拉开又熄灭
            float fw = boxSize * (1.0f + 1.8f * k);
            int fa = (int)(140 * (1f - k));
            if (fa > 3)
            {
                using (Pen p = new Pen(Color.FromArgb(fa, 255, 236, 200), 1.5f * s))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    g.DrawLine(p, cx - fw, cy, cx + fw, cy);
                }
                DrawCoreGlow(g, cx, cy, 14 * s, fa / 2, Color.FromArgb(255, 244, 220));
            }
        }

        /// <summary>金属高光：一道亮带在标识六边形内从左扫到右，扫完即消失。</summary>
        void DrawMetalSweep(Graphics g, float cx, float cy, float boxSize, int t)
        {
            float k = Ui.Clamp01((t - 1400f) / 380f);
            if (k <= 0f || k >= 1f) return;

            PointF[] v = Logo.Hex(new PointF(cx, cy), boxSize * 0.46f);
            using (GraphicsPath hex = new GraphicsPath())
            {
                hex.AddPolygon(v);
                g.SetClip(hex);
                float bandW = boxSize * 0.42f;
                float x = cx - boxSize * 0.75f + (boxSize * 1.5f) * Ui.EaseInOut(k);
                RectangleF band = new RectangleF(x - bandW, cy - boxSize, bandW * 2, boxSize * 2);
                using (LinearGradientBrush lb = new LinearGradientBrush(band,
                    Color.FromArgb(0, 255, 240, 210), Color.FromArgb(0, 255, 240, 210), 0f))
                {
                    ColorBlend blend = new ColorBlend();
                    blend.Colors = new Color[]
                    {
                        Color.FromArgb(0, 255, 240, 210),
                        Color.FromArgb(90, 255, 240, 210),
                        Color.FromArgb(0, 255, 240, 210)
                    };
                    blend.Positions = new float[] { 0f, 0.5f, 1f };
                    lb.InterpolationColors = blend;
                    g.FillRectangle(lb, band);
                }
                g.ResetClip();
            }
        }

        void DrawMotes(Graphics g, int W, int H, int t, float alpha)
        {
            if (motes == null || alpha <= 0.01f) return;
            using (SolidBrush b = new SolidBrush(Color.Black))
            {
                for (int i = 0; i < motes.Length; i++)
                {
                    float x = (motes[i].X * W + t * (5 + (i % 5) * 3)) % (W + 80) - 40;
                    float y = motes[i].Y * H + (float)Math.Sin(t * 0.0007 + i * 1.3) * 14 * s;
                    float tw = 0.45f + 0.55f * (float)Math.Sin(t * 0.0022 + i * 1.7);
                    int a = (int)((8 + 26 * tw) * alpha);
                    if (a <= 2) continue;
                    float rad = (i % 9 == 0 ? 1.7f : 0.9f) * s;
                    b.Color = Color.FromArgb(a, 255, 232, 190);
                    g.FillEllipse(b, x, y, rad * 2, rad * 2);
                }
            }
        }

        void DrawCorners(Graphics g, int W, int H, int t)
        {
            float k = Ui.EaseOut(Ui.Clamp01(t / 420f));
            if (k <= 0f) return;
            float inset = 26 * s;
            float len = 26 * s * k;
            int a = (int)(70 * k);
            using (Pen p = new Pen(Color.FromArgb(a, Ui.Primary), 1f))
            {
                g.DrawLine(p, inset, inset, inset + len, inset);
                g.DrawLine(p, inset, inset, inset, inset + len);
                g.DrawLine(p, W - inset, inset, W - inset - len, inset);
                g.DrawLine(p, W - inset, inset, W - inset, inset + len);
                g.DrawLine(p, inset, H - inset, inset + len, H - inset);
                g.DrawLine(p, inset, H - inset, inset, H - inset - len);
                g.DrawLine(p, W - inset, H - inset, W - inset - len, H - inset);
                g.DrawLine(p, W - inset, H - inset, W - inset, H - inset - len);
            }
        }

        void DrawHud(Graphics g, float cx, float cy, int t, float prog)
        {
            float r = 128 * s;

            if (hudTr == null)   // 本层所有笔只建一次，之后只改颜色
            {
                hudTr = new Pen(Color.Black, 1.4f * s);
                hudTr.StartCap = hudTr.EndCap = LineCap.Round;
                hudTk = new Pen(Color.Black, 1f);
                hudP1 = new Pen(Color.Black, 2.2f * s);
                hudP1.StartCap = hudP1.EndCap = LineCap.Round;
                hudP2 = new Pen(Color.Black, 1.6f * s);
                hudP2.StartCap = hudP2.EndCap = LineCap.Round;
                hudHalo = new Pen(Color.Black, 10f * s);
                hudHalo.StartCap = hudHalo.EndCap = LineCap.Round;
                hudProg = new Pen(Color.Black, 2.6f * s);
                hudProg.StartCap = hudProg.EndCap = LineCap.Round;
                dashPen1 = new Pen(Color.Black, 1f);
                dashPen2 = new Pen(Color.Black, 1f);
            }

            // 红色虚线环：点燃前后淡入，慢慢爬行（全场唯一常驻 ROG 红元素）
            float dashT = Ui.EaseOut(Ui.Clamp01((t - 900f) / 500f));
            if (dashT > 0f)
            {
                dashPen1.Color = Color.FromArgb((int)(44 * dashT), EnergyRed);
                DrawDashedRing(g, dashPen1, cx, cy, r + 40 * s, t, 4f, 7f, 0.012f);
            }
            // 内侧一条反向爬的金色细虚线，做层次
            float dash2T = Ui.EaseOut(Ui.Clamp01((t - 1150f) / 500f));
            if (dash2T > 0f)
            {
                dashPen2.Color = Color.FromArgb((int)(20 * dash2T), Ui.Primary);
                DrawDashedRing(g, dashPen2, cx, cy, r + 20 * s, t, 3f, 9f, -0.02f);
            }

            // 底环：从顶部 -90° 扫出一整圈（仪表上电的仪式感）
            float sweep = Ui.EaseOut(Ui.Clamp01((t - 1250f) / 560f));
            if (sweep <= 0f) return;
            hudTr.Color = Color.FromArgb(56, Ui.Primary);
            g.DrawArc(hudTr, cx - r, cy - r, r * 2, r * 2, -90, 359.9f * sweep);

            // 刻度：底环扫到哪格，哪格才亮（扫过 40° 内渐亮）
            int ticks = 72;
            hudTk.Color = Color.FromArgb(74, Ui.Primary);
            for (int i = 0; i < ticks; i++)
            {
                double a = i * (360.0 / ticks) * Math.PI / 180.0;
                float deg = (float)(a * 180.0 / Math.PI);
                float since = ((deg + 90f) % 360f);
                float lit = Ui.Clamp01((sweep * 360f - since) / 40f);
                if (lit <= 0.02f) continue;
                float len = (i % 6 == 0 ? 7f : 3.5f) * s * lit;
                float r0 = r + 16 * s;
                float r1 = r0 + len;
                g.DrawLine(hudTk,
                    cx + (float)Math.Cos(a) * r0, cy + (float)Math.Sin(a) * r0,
                    cx + (float)Math.Cos(a) * r1, cy + (float)Math.Sin(a) * r1);
            }

            // 两段反向旋转的弧：底环扫完一圈后才登场
            float rotT = Ui.Clamp01((t - 1810f) / 350f);
            if (rotT > 0f)
            {
                float rot = t * 0.045f;
                hudP1.Color = Color.FromArgb((int)(70 * rotT), Ui.Primary);
                hudP2.Color = Color.FromArgb((int)(36 * rotT), Ui.Primary);
                g.DrawArc(hudP1, cx - r, cy - r, r * 2, r * 2, rot - 90, 96 * rotT);
                g.DrawArc(hudP2, cx - r, cy - r, r * 2, r * 2, -rot * 0.7f + 40, 52 * rotT);
            }

            // 进度弧 + 弧头光点
            if (prog > 0.001f)
            {
                hudHalo.Color = Color.FromArgb(30, Ui.Primary);
                g.DrawArc(hudHalo, cx - r, cy - r, r * 2, r * 2, -90, 360 * prog);
                hudProg.Color = Ui.Primary;
                g.DrawArc(hudProg, cx - r, cy - r, r * 2, r * 2, -90, 360 * prog);

                double end = (-90 + 360.0 * prog) * Math.PI / 180.0;
                float px = cx + (float)Math.Cos(end) * r;
                float py = cy + (float)Math.Sin(end) * r;
                using (SolidBrush dot = new SolidBrush(Color.FromArgb(230, 255, 246, 226)))
                    g.FillEllipse(dot, px - 3f * s, py - 3f * s, 6f * s, 6f * s);
            }
        }

        static void DrawDashedRing(Graphics g, Pen p, float cx, float cy, float r, int t,
            float dash, float gap, float crawl)
        {
            p.DashPattern = new float[] { dash, gap };
            p.DashOffset = (float)((t * crawl) % (dash + gap));
            g.DrawEllipse(p, cx - r, cy - r, r * 2, r * 2);
        }

        void DrawTraces(Graphics g, float cx, float cy, float boxSize, int t, float ringR)
        {
            float trT = Ui.EaseOut(Ui.Clamp01((t - 1900f) / 520f));
            if (trT <= 0.001f) return;

            float r0 = boxSize * 0.46f + 10 * s;
            float r1 = ringR - 2 * s;
            for (int i = 0; i < 3; i++)
            {
                float local = Ui.Clamp01(trT * 1.5f - i * 0.12f);
                if (local <= 0.01f) continue;
                double a = (-90 + i * 2 * 60) * Math.PI / 180.0;
                float dx = (float)Math.Cos(a), dy = (float)Math.Sin(a);
                PointF p0 = new PointF(cx + dx * r0, cy + dy * r0);
                float rr = r0 + (r1 - r0) * local;
                PointF p1 = new PointF(cx + dx * rr, cy + dy * rr);

                using (Pen p = new Pen(Color.FromArgb((int)(130 * local), Ui.Primary), 1.5f * s))
                    g.DrawLine(p, p0, p1);

                if (local >= 0.999f)
                {
                    float n = 4.2f * s;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(200, 255, 240, 205)))
                        g.FillRectangle(b, p1.X - n / 2, p1.Y - n / 2, n, n);
                }
            }
        }

        void DrawPulses(Graphics g, float cx, float cy, int t)
        {
            for (int k = 0; k < 3; k++)
            {
                float pt = (t - (2150f + k * 130f)) / 520f;
                if (pt <= 0f || pt >= 1f) continue;
                float rr = (96 + 168 * Ui.EaseOut(pt)) * s;
                int a = (int)(62 * (1f - pt));
                if (a <= 2) continue;
                Color pc = k == 1 ? Ui.Primary : EnergyRed;
                using (Pen p = new Pen(Color.FromArgb(a, pc), (1.6f - k * 0.4f) * s))
                    g.DrawEllipse(p, cx - rr, cy - rr, rr * 2, rr * 2);
            }
        }

        void DrawEdgeFlash(Graphics g, float cx, float cy, float boxSize, int t)
        {
            if (t < 300) return;
            float markT = Ui.Clamp01((t - 300f) / 1100f);
            PointF[] v = Logo.Hex(new PointF(cx, cy), boxSize * 0.46f);
            for (int i = 0; i < 6; i++)
            {
                float done = i * 0.08f + 0.46f;      // 该边画完时的 markT
                if (markT < done) continue;
                float dt = (markT - done) * 1100f;   // 距今多少毫秒
                if (dt > 170f) continue;
                int a = (int)(165 * (1f - dt / 170f));
                if (a <= 3) continue;
                using (Pen p = new Pen(Color.FromArgb(a, 255, 246, 226), 2.6f * s))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    g.DrawLine(p, v[i], v[(i + 1) % 6]);
                }
            }
        }

        void DrawTitle(Graphics g, float cx, float cy, int t)
        {
            float titleT = Ui.EaseOut(Ui.Clamp01((t - 1300f) / 380f));
            if (titleT <= 0f) return;

            const string text = "星露谷存档转换器";
            float ty = cy + 180 * s + 8 * s * (1f - titleT);
            SizeF sz = g.MeasureString(text, fTitle);
            RectangleF full = new RectangleF(cx - sz.Width / 2f, ty - sz.Height / 2f, sz.Width, sz.Height);
            bool wiping = titleT < 0.999f;
            if (wiping)
                g.SetClip(new RectangleF(full.X, full.Y, full.Width * titleT, full.Height));

            using (SolidBrush b = new SolidBrush(Ui.Text))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, fTitle, b, new PointF(cx, ty), sf);
            }

            if (wiping)
            {
                g.ResetClip();
                float lx = full.X + full.Width * titleT;
                int a = (int)(110 + 90 * (1f - titleT));
                using (Pen p = new Pen(Color.FromArgb(Math.Min(255, a), 255, 242, 214), 1.6f))
                    g.DrawLine(p, lx, full.Y + 5 * s, lx, full.Bottom - 5 * s);
            }
        }

        void DrawBar(Graphics g, float x, float y, float w, float prog, float alpha)
        {
            if (barOff == null)   // 32 段每帧只改颜色，不再 new 32 个刷子
            {
                barOff = new SolidBrush(Color.Black);
                barOn = new SolidBrush(Color.Black);
                barGlow = new SolidBrush(Color.Black);
            }
            int segs = 32;
            float gap = 4 * s;
            float segW = (w - gap * (segs - 1)) / segs;
            float h = 4 * s;
            int lit = (int)Math.Floor(prog * segs);

            for (int i = 0; i < segs; i++)
            {
                float sx = x + i * (segW + gap);
                float k = i < lit ? 1f : (i == lit ? (prog * segs - lit) : 0f);
                if (k <= 0.02f)
                {
                    barOff.Color = Color.FromArgb((int)(26 * alpha), Ui.Primary);
                    g.FillRectangle(barOff, sx, y, segW, h);
                    continue;
                }
                int a = (int)Math.Min(255, (150 + 105 * k) * alpha);
                barOn.Color = Color.FromArgb(a, Ui.Primary);
                g.FillRectangle(barOn, sx, y, segW, h);
                if (i >= lit - 1)
                {
                    barGlow.Color = Color.FromArgb((int)(40 * alpha), Ui.Primary);
                    g.FillRectangle(barGlow, sx - gap, y - 3 * s, segW + gap * 2, h + 6 * s);
                }
            }
        }

        /// <summary>逐字绘制并手动加字距（GDI+ 没有 letter-spacing）。</summary>
        static void DrawTracked(Graphics g, string text, Font f, Brush b, float centerX, float y, float tracking)
        {
            SizeF[] w = new SizeF[text.Length];
            float total = 0f;
            for (int i = 0; i < text.Length; i++)
            {
                w[i] = g.MeasureString(text[i].ToString(), f, PointF.Empty, StringFormat.GenericTypographic);
                total += w[i].Width;
                if (i < text.Length - 1) total += tracking;
            }
            float x = centerX - total / 2f;
            for (int i = 0; i < text.Length; i++)
            {
                g.DrawString(text[i].ToString(), f, b, x, y, StringFormat.GenericTypographic);
                x += w[i].Width + tracking;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (tmr != null) tmr.Dispose();
                if (fTitle != null) fTitle.Dispose();
                if (fSub != null) fSub.Dispose();
                if (fStatus != null) fStatus.Dispose();
                if (fSmall != null) fSmall.Dispose();
                if (bgBase != null) { bgBase.Dispose(); bgBase = null; }
                if (streakPens != null) { foreach (Pen p in streakPens) p.Dispose(); streakPens = null; }
                Pen[] pens = { dashPen1, dashPen2, hudTr, hudTk, hudP1, hudP2, hudHalo, hudProg };
                foreach (Pen p in pens) if (p != null) p.Dispose();
                SolidBrush[] brushes = { barOff, barOn, barGlow };
                foreach (SolidBrush b in brushes) if (b != null) b.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
