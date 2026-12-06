using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace StardewSaveTransfer
{
    /// <summary>
    /// 侧边栏导航项：金色填充只表示「当前选中」，点了才出现，点下一项时上一项退回。
    /// 悬停不再有任何填充动效（只有手型光标），避免鼠标划过就一片金。
    /// </summary>
    class NavItem : Control
    {
        bool active;
        float fillT;                 // 选中态金色填充 0→1（从左往右推进）
        Timer fillTmr;
        Stopwatch fillSw = new Stopwatch();
        float fillFrom;              // 本次过渡起点：快速连点时从这里接上，不跳变
        int fillMs = 220;
        int textRight;               // 文字右边界（像素），用于决定文字何时翻成深色
        bool textBold;
        public event EventHandler Activate;

        public NavItem(string text)
        {
            Text = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Ui.Body;
            Cursor = Cursors.Hand;
            Dock = DockStyle.Top;
            Height = 44;
        }

        /// <summary>是否为当前页；切换时做一次金色填充/退回动画。</summary>
        public bool Active
        {
            get { return active; }
            set
            {
                if (active == value) return;
                active = value;
                if (!IsHandleCreated)
                {
                    fillT = active ? 1f : 0f;   // 句柄还没建，直接给终值，别留半截
                }
                else
                {
                    StartFillAnim();
                }
                Invalidate();
            }
        }

        void StartFillAnim()
        {
            if (fillTmr == null)
            {
                fillTmr = new Timer();
                fillTmr.Interval = 15;
                fillTmr.Tick += delegate
                {
                    float k = Ui.Clamp01(fillSw.ElapsedMilliseconds / (float)fillMs);
                    float target = active ? 1f : 0f;
                    fillT = fillFrom + (target - fillFrom) * Ui.EaseInOut(k);
                    if (k >= 1f) { fillT = target; fillTmr.Stop(); }
                    Invalidate();
                };
            }
            fillFrom = fillT;
            fillMs = active ? 220 : 260;    // 进入略快、退出略慢，切换更柔和
            fillSw.Restart();
            fillTmr.Start();
        }

        protected override void OnClick(EventArgs e)
        {
            if (Activate != null) Activate(this, EventArgs.Empty);
            base.OnClick(e);
        }

        int TextRight()
        {
            if (textRight == 0 || textBold != active)
            {
                Font f = active ? Ui.Bold : Ui.Body;
                textRight = (int)(24 * Ui.ScaleFactor) + TextRenderer.MeasureText(Text, f).Width;
                textBold = active;
            }
            return textRight;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Ui.ScaleFactor;

            // 选中态金色填充：从左往右推进，右边缘取整到像素
            float et = Ui.Clamp01(fillT);
            int w = (int)Math.Round(Width * et);
            if (w > 0)
            {
                using (GraphicsPath bounds = Ui.Round(new Rectangle(0, 0, Width, Height), (int)(8 * s)))
                {
                    g.SetClip(bounds);
                    using (LinearGradientBrush lb = new LinearGradientBrush(
                        new Rectangle(0, 0, Math.Max(w, 1), Height),
                        Ui.PrimaryHover, Ui.Primary, LinearGradientMode.Vertical))
                        g.FillRectangle(lb, 0, 0, w, Height);
                    // 推进中的前缘亮线，填满后自动消失
                    if (w < Width - 1)
                        using (Pen p = new Pen(Ui.Alpha(Color.White, 70), 1))
                            g.DrawLine(p, w - 0.5f, 5 * s, w - 0.5f, Height - 6 * s);
                    g.ResetClip();
                }
            }

            // 金色铺到文字位置时才翻成深色，没铺到之前保持金/灰，避免深色压在暗底上
            bool onGold = w >= TextRight();
            Color c = onGold ? Ui.PrimaryText : (active ? Ui.Primary : Ui.Muted);
            TextRenderer.DrawText(g, Text, active ? Ui.Bold : Ui.Body,
                new Rectangle((int)(24 * s), 0, Width - (int)(28 * s), Height), c,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (fillTmr != null) fillTmr.Stop();
            base.OnHandleDestroyed(e);
        }
    }

    /// <summary>自绘圆角输入框：Panel 画底，里面放无边框 TextBox。</summary>
    class RoundedField : Panel
    {
        public readonly TextBox Box = new TextBox();

        public RoundedField(int width, bool password)
        {
            Width = width;
            Height = 34;
            BackColor = Color.Transparent;

            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = Ui.Card;
            Box.ForeColor = Ui.Text;
            Box.Font = Ui.Body;
            Box.SetBounds(12, 8, width - 24, 20);
            if (password) Box.UseSystemPasswordChar = true;
            Controls.Add(Box);

            Paint += delegate(object o, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath gp = Ui.Round(r, 8))
                using (SolidBrush b = new SolidBrush(Ui.Card))
                    pe.Graphics.FillPath(b, gp);
                using (GraphicsPath gp = Ui.Round(r, 8))
                using (Pen pen = new Pen(Box.Focused ? Ui.Alpha(Ui.Primary, 170) : Ui.Border, 1))
                    pe.Graphics.DrawPath(pen, gp);
            };
            Box.Enter += delegate { Invalidate(); };
            Box.Leave += delegate { Invalidate(); };
            Click += delegate { Box.Focus(); };
        }
    }

    /// <summary>MOD 安装页：浏览器下载 / 本地 zip / 打开 Mods 目录。</summary>
    class InstallPage : PagePanel
    {
        string modsRoot = "";
        Label lblPath, lblStatus;
        RoundButton btnVortex;

        public InstallPage()
        {
            Label title = new Label();
            title.Text = "MOD 安装";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Ui.Text;
            title.BackColor = Color.Transparent;
            title.AutoSize = false;
            title.SetBounds(24, 2, 420, 30);
            Controls.Add(title);

            CardPanel c2 = new CardPanel();
            c2.Title = "安装本地 zip";
            c2.SubTitle = "已经下载好的 mod 压缩包，一个包里套多个 mod 也能识别";
            c2.SetBounds(24, 40, 984, 112);
            RoundButton b2 = PageBtn("选择 zip…", 752, 33, 216, 46, true);
            b2.Click += delegate { InstallZip(); };
            c2.Controls.Add(b2);
            Controls.Add(c2);

            // ---- Vortex 引导（Nexus 官方管理器）----
            CardPanel c4 = new CardPanel();
            c4.Title = "用 Vortex 管理（Nexus 官方管理器）";
            c4.SubTitle = "自动下载与部署 mod；接管后别再用「MOD 管理」页的启用 / 禁用，两者会互相覆盖";
            c4.SetBounds(24, 164, 984, 112);
            btnVortex = PageBtn("检测中…", 752, 33, 216, 46, false);
            c4.Controls.Add(btnVortex);
            Controls.Add(c4);

            // ---- AI 找 mod（原来在 AI 页，挪到安装流程里：先让 AI 给推荐和搜索词，再去 Nexus 下载）----
            CardPanel c5 = new CardPanel();
            c5.Title = "AI 找 mod";
            c5.SubTitle = "描述想要的效果（如「自动浇水、自动收获」），AI 推荐 3-5 个 mod 并给出搜索词";
            c5.SetBounds(24, 288, 984, 112);
            RoundButton b5 = PageBtn("打开 AI 找 mod", 752, 33, 216, 46, false);
            b5.Click += delegate
            {
                using (AiFindDialog d = new AiFindDialog()) d.ShowDialog(FindForm());
            };
            c5.Controls.Add(b5);
            Controls.Add(c5);

            lblPath = new Label();
            lblPath.ForeColor = Ui.Muted;
            lblPath.BackColor = Color.Transparent;
            lblPath.Font = Ui.Small;
            lblPath.AutoSize = false;
            lblPath.SetBounds(24, 414, 984, 20);
            Controls.Add(lblPath);

            lblStatus = new Label();
            lblStatus.ForeColor = Ui.Faint;
            lblStatus.BackColor = Color.Transparent;
            lblStatus.Font = Ui.Small;
            lblStatus.AutoSize = false;
            lblStatus.SetBounds(24, 440, 984, 18);
            Controls.Add(lblStatus);

            SetStatus("选择一种方式安装", Ui.Faint);
        }

        RoundButton PageBtn(string text, int x, int y, int w, int h, bool primary)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            if (primary)
            {
                b.Fill = Ui.Primary;
                b.HoverFill = Ui.PrimaryHover;
                b.DownFill = Ui.PrimaryDown;
                b.TextColor = Ui.PrimaryText;
            }
            else
            {
                b.Fill = Ui.SoftGray;
                b.HoverFill = Ui.ButtonHover;
                b.DownFill = Ui.ButtonDown;
                b.BorderColor = Ui.Border;
                b.TextColor = Ui.Text;
            }
            return b;
        }

        void SetStatus(string text, Color color)
        {
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
        }

        /// <summary>切到本页时刷新 Mods 根目录。</summary>
        public void RefreshPage()
        {
            string gameDir = ModManager.DetectGameDir();
            modsRoot = ModManager.IsGameDir(gameDir) ? ModManager.ModsRoot(gameDir) : "";
            if (modsRoot.Length > 0)
            {
                lblPath.Text = "安装位置：" + modsRoot;
                lblPath.ForeColor = Ui.Muted;
            }
            else
            {
                lblPath.Text = "未找到游戏目录 —— 请先到「设置」页指定游戏根目录";
                lblPath.ForeColor = Ui.Danger;
            }

            UpdateVortexCard();
        }

        /// <summary>检测 Vortex：装过的话 nxm:// 协议一定注册了。</summary>
        static string FindVortexCommand()
        {
            foreach (RegistryKey root in new RegistryKey[] { Registry.ClassesRoot, Registry.CurrentUser })
            {
                try
                {
                    using (RegistryKey k = root.OpenSubKey(@"nxm\shell\open\command"))
                    {
                        if (k != null)
                        {
                            string v = (k.GetValue(null) ?? "") as string;
                            if (!string.IsNullOrEmpty(v)) return v;
                        }
                    }
                }
                catch { }
            }
            string guess = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Vortex", "Vortex.exe");
            return File.Exists(guess) ? "\"" + guess + "\" \"%1\"" : "";
        }

        static void LaunchVortex(string command)
        {
            // 命令形如 "C://...//Vortex.exe" "%1" —— 提取第一个引号内路径或首个空格前 token
            string exe = command.Trim();
            if (exe.StartsWith("\""))
            {
                int e = exe.IndexOf('"', 1);
                exe = e > 0 ? exe.Substring(1, e - 1) : exe.Trim('"');
            }
            else
            {
                int sp = exe.IndexOf(' ');
                if (sp > 0) exe = exe.Substring(0, sp);
            }
            Process.Start(exe);
        }

        void UpdateVortexCard()
        {
            string cmd = FindVortexCommand();

            if (cmd.Length > 0)
            {
                btnVortex.Text = "打开 Vortex";
                btnVortex.Click -= OnVortexOpenPage;
                btnVortex.Click += OnVortexLaunch;
                btnVortex.Tag = cmd;
                SetStatus("已检测到 Vortex，可一键打开", Ui.Success);
            }
            else
            {
                btnVortex.Text = "打开 Vortex 下载页";
                btnVortex.Click -= OnVortexLaunch;
                btnVortex.Click += OnVortexOpenPage;
                SetStatus("未安装 Vortex，可到下载页获取；下载完成会提示运行安装器", Ui.Faint);
            }
        }

        static void OnVortexLaunch(object sender, EventArgs e)
        {
            RoundButton b = sender as RoundButton;
            string cmd = b == null || b.Tag is string == false ? "" : (string)b.Tag;
            if (cmd.Length == 0) return;
            try { LaunchVortex(cmd); } catch (Exception ex) { MessageBox.Show(ex.Message, "启动失败"); }
        }

        void OnVortexOpenPage(object sender, EventArgs e)
        {
            MainForm mf = FindForm() as MainForm;
            if (mf == null) return;
            mf.ShowBrowserPage("https://www.nexusmods.com/vortex");
        }

        void InstallZip()
        {
            if (modsRoot.Length == 0)
            {
                SetStatus("未找到游戏目录，请先到「设置」页指定", Ui.Danger);
                return;
            }
            using (OpenFileDialog of = new OpenFileDialog())
            {
                of.Filter = "mod 压缩包 (*.zip)|*.zip";
                of.Title = "选择要安装的 mod";
                if (of.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    List<string> names = ModManager.InstallFromZip(of.FileName, modsRoot);
                    SetStatus("已安装 " + names.Count + " 个 mod：" + string.Join("、", names.ToArray()), Ui.Success);
                }
                catch (Exception ex)
                {
                    if (Ui.OfferElevatedRestart(FindForm(), ex)) return;
                    SetStatus("安装失败：" + ex.Message
                        + (Ui.IsAccessDenied(ex)
                            ? (Ui.IsElevated ? "（已是管理员仍被拦截：请把本程序加入安全软件信任区）"
                                             : "（被安全软件拦截，点对话框可用管理员重启）")
                            : "（关掉占用该文件夹的程序再试）"),
                        Ui.Danger);
                }
            }
        }
    }

    /// <summary>AI 页：接入用户自己的模型（OpenAI 兼容），用于翻译简介与推荐 mod。</summary>
    class AiPage : PagePanel
    {
        RoundedField fBase, fKey, fModel;
        Label lblStatus;

        public AiPage()
        {
            Label title = new Label();
            title.Text = "AI 助手";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Ui.Text;
            title.BackColor = Color.Transparent;
            title.AutoSize = false;
            title.SetBounds(24, 2, 420, 30);
            Controls.Add(title);

            CardPanel c1 = new CardPanel();
            c1.Title = "模型接入";
            c1.SubTitle = "key 只存本机（DPAPI 加密），请求直连你填的地址";
            c1.SetBounds(24, 40, 984, 286);
            Controls.Add(c1);

            AddLabel(c1, "接口地址", 18, 58);
            fBase = AddField(c1, 140, 54, 600, false);
            AddHint(c1, "例：https://api.deepseek.com/v1（DeepSeek / 通义 / Moonshot 等兼容接口）", 140, 94);

            AddLabel(c1, "API Key", 18, 120);
            fKey = AddField(c1, 140, 116, 600, true);
            AddHint(c1, "sk-…   只写进本机 settings.txt，加密保存", 140, 154);

            AddLabel(c1, "模型名", 18, 182);
            fModel = AddField(c1, 140, 178, 320, false);
            AddHint(c1, "例：deepseek-chat", 476, 184);

            RoundButton btnTest = PageBtn(c1, "测试连接", 140, 220, 130, 40, false);
            btnTest.Click += delegate { OnTest(); };
            RoundButton btnSave = PageBtn(c1, "保存", 282, 220, 110, 40, true);
            btnSave.Click += delegate { OnSave(); };

            lblStatus = new Label();
            lblStatus.ForeColor = Ui.Faint;
            lblStatus.BackColor = Color.Transparent;
            lblStatus.Font = Ui.Small;
            lblStatus.AutoSize = false;
            lblStatus.SetBounds(408, 228, 560, 24);
            c1.Controls.Add(lblStatus);

            // AI 找 mod 已挪到「MOD 安装」页，这里只留一句指路，避免用户在 AI 页找不到
            Label lblMove = new Label();
            lblMove.Text = "「AI 找 mod」已移到「MOD 安装」页 —— 和下载、安装 zip 放在一起。";
            lblMove.ForeColor = Ui.Faint;
            lblMove.BackColor = Color.Transparent;
            lblMove.Font = Ui.Small;
            lblMove.AutoSize = false;
            lblMove.SetBounds(26, 344, 960, 22);
            Controls.Add(lblMove);
        }

        static void AddLabel(Control host, string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Ui.Body;
            l.ForeColor = Ui.Muted;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.SetBounds(x, y + 3, 112, 22);
            host.Controls.Add(l);
        }

        static RoundedField AddField(Control host, int x, int y, int w, bool password)
        {
            RoundedField f = new RoundedField(w, password);
            f.SetBounds(x, y, w, 34);
            host.Controls.Add(f);
            return f;
        }

        static void AddHint(Control host, string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Ui.Small;
            l.ForeColor = Ui.Faint;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.SetBounds(x, y, 460, 20);
            host.Controls.Add(l);
        }

        RoundButton PageBtn(Control host, string text, int x, int y, int w, int h, bool primary)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            if (primary)
            {
                b.Fill = Ui.Primary;
                b.HoverFill = Ui.PrimaryHover;
                b.DownFill = Ui.PrimaryDown;
                b.TextColor = Ui.PrimaryText;
            }
            else
            {
                b.Fill = Ui.SoftGray;
                b.HoverFill = Ui.ButtonHover;
                b.DownFill = Ui.ButtonDown;
                b.BorderColor = Ui.Border;
                b.TextColor = Ui.Text;
            }
            host.Controls.Add(b);
            return b;
        }

        /// <summary>切到本页时回填当前配置。</summary>
        public void LoadConfig()
        {
            fBase.Box.Text = AiConfig.BaseUrl;
            fKey.Box.Text = AiConfig.ApiKey;
            fModel.Box.Text = AiConfig.Model;
            SetStatus(AiConfig.Configured
                ? "已配置：模型 " + AiConfig.Model + "   ·   mod 简介会优先用你的模型翻译"
                : "还没配置。填好后先「保存」，再「测试连接」", Ui.Faint);
        }

        void SetStatus(string text, Color color)
        {
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
        }

        void OnSave()
        {
            AiConfig.BaseUrl = fBase.Box.Text.Trim();
            AiConfig.ApiKey = fKey.Box.Text.Trim();
            AiConfig.Model = fModel.Box.Text.Trim();
            if (!AiConfig.Configured)
            {
                SetStatus("接口地址和模型名不能为空", Ui.Danger);
                return;
            }
            SetStatus("已保存   ·   已配置：模型 " + AiConfig.Model, Ui.Success);
        }

        void OnTest()
        {
            // 先落盘再测，测的就是保存后的配置
            AiConfig.BaseUrl = fBase.Box.Text.Trim();
            AiConfig.ApiKey = fKey.Box.Text.Trim();
            AiConfig.Model = fModel.Box.Text.Trim();
            if (!AiConfig.Configured)
            {
                SetStatus("接口地址和模型名不能为空", Ui.Danger);
                return;
            }

            SetStatus("正在连接…", Ui.Faint);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string r = AiClient.Chat("你是一个测试助手。", "只回复两个字：可用");
                string err = AiClient.LastError;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed) return;
                        if (r == null) SetStatus("失败：" + err, Ui.Danger);
                        else SetStatus("连接正常，模型回复：" + (r.Length > 40 ? r.Substring(0, 40) : r), Ui.Success);
                    }));
                }
                catch { }
            });
        }
    }

    /// <summary>设置页：游戏目录、缓存管理、关于。</summary>
    class SettingsPage : PagePanel
    {
        Label lblDir, lblMeta, lblCacheTr, lblCacheWv;

        public SettingsPage()
        {
            Label title = new Label();
            title.Text = "设置";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Ui.Text;
            title.BackColor = Color.Transparent;
            title.AutoSize = false;
            title.SetBounds(24, 2, 420, 30);
            Controls.Add(title);

            // ---- 游戏目录 ----
            CardPanel c1 = new CardPanel();
            c1.Title = "游戏目录";
            c1.SubTitle = "转换存档与 mod 管理都依赖它；找不到时可以手动指定";
            c1.SetBounds(24, 40, 984, 140);
            lblDir = MakeLabel(c1, "", Ui.Body, Ui.Text, 18, 56, 620, 22);
            lblMeta = MakeLabel(c1, "", Ui.Small, Ui.Muted, 18, 86, 620, 20);
            RoundButton bDetect = PageBtn(c1, "重新探测", 646, 52, 150, 40, false);
            bDetect.Click += delegate { Settings.SaveGameDir(""); RefreshPage(); };
            RoundButton bChange = PageBtn(c1, "更改目录…", 806, 52, 160, 40, false);
            bChange.Click += delegate { OnChangeDir(); };
            Controls.Add(c1);

            // ---- 缓存 ----
            CardPanel c2 = new CardPanel();
            c2.Title = "缓存";
            c2.SetBounds(24, 196, 984, 160);
            lblCacheTr = MakeLabel(c2, "", Ui.Small, Ui.Muted, 18, 48, 700, 22);
            RoundButton bTr = PageBtn(c2, "清空翻译缓存", 780, 44, 192, 36, false);
            bTr.Click += delegate { ClearTranslateCache(); };
            lblCacheWv = MakeLabel(c2, "", Ui.Small, Ui.Muted, 18, 96, 700, 22);
            RoundButton bWv = PageBtn(c2, "清除浏览器数据", 780, 92, 192, 36, false);
            bWv.Click += delegate { ClearBrowserData(); };
            Controls.Add(c2);

            // ---- 关于 ----
            CardPanel c3 = new CardPanel();
            c3.Title = "关于";
            c3.SetBounds(24, 372, 984, 160);
            MakeLabel(c3, "星露谷存档转换器   " + Ui.AppVersion + "   ·   构建 " + BuildInfo.Short,
                Ui.Body, Ui.Text, 18, 52, 700, 22);
            MakeLabel(c3, "原档只读 · 纯本地运算 · 转换前自动备份旧档 · 转换输出带 5 项自检",
                Ui.Small, Ui.Muted, 18, 82, 700, 20);
            MakeLabel(c3, "mod 管理基于 SMAPI 官方机制：禁用 = 文件夹名前加一个点，随时可逆",
                Ui.Small, Ui.Muted, 18, 108, 700, 20);
            RoundButton bDir = PageBtn(c3, "打开程序目录", 780, 60, 192, 40, false);
            bDir.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + AppDomain.CurrentDomain.BaseDirectory + "\""); }
                catch { }
            };
            Controls.Add(c3);
        }

        static Label MakeLabel(Control host, string text, Font font, Color color, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.SetBounds(x, y, w, h);
            host.Controls.Add(l);
            return l;
        }

        RoundButton PageBtn(Control host, string text, int x, int y, int w, int h, bool primary)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            if (primary)
            {
                b.Fill = Ui.Primary;
                b.HoverFill = Ui.PrimaryHover;
                b.DownFill = Ui.PrimaryDown;
                b.TextColor = Ui.PrimaryText;
            }
            else
            {
                b.Fill = Ui.SoftGray;
                b.HoverFill = Ui.ButtonHover;
                b.DownFill = Ui.ButtonDown;
                b.BorderColor = Ui.Border;
                b.TextColor = Ui.Text;
            }
            host.Controls.Add(b);
            return b;
        }

        static string TranslateCachePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mod_desc_zh.txt"); }
        }

        static string BrowserDataDir
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    AppDomain.CurrentDomain.FriendlyName + ".WebView2");
            }
        }

        /// <summary>切到本页时刷新显示。</summary>
        public void RefreshPage()
        {
            string gameDir = ModManager.DetectGameDir();
            if (ModManager.IsGameDir(gameDir))
            {
                lblDir.Text = gameDir;
                lblDir.ForeColor = Ui.Text;
                bool smapi = ModManager.HasSmapi(gameDir);
                lblMeta.Text = (smapi ? "SMAPI 已安装" : "未检测到 StardewModdingAPI.exe（mod 不会生效）")
                    + "   ·   Mods 目录：" + ModManager.ModsRoot(gameDir);
                lblMeta.ForeColor = smapi ? Ui.Muted : Ui.Danger;
            }
            else
            {
                lblDir.Text = "未找到游戏目录";
                lblDir.ForeColor = Ui.Danger;
                lblMeta.Text = "点「更改目录…」指向游戏根目录（里面有 Stardew Valley.exe 的那个文件夹）";
                lblMeta.ForeColor = Ui.Muted;
            }

            try
            {
                FileInfo fi = new FileInfo(TranslateCachePath);
                int n = 0;
                if (fi.Exists)
                {
                    foreach (string line in File.ReadAllLines(TranslateCachePath, Encoding.UTF8))
                        if (line.Trim().Length > 0) n++;
                }
                lblCacheTr.Text = "mod 简介翻译缓存   mod_desc_zh.txt   ·   " + n + " 条   ·   " +
                    (fi.Exists ? Math.Round(fi.Length / 1024.0, 1) + " KB" : "空");
            }
            catch { lblCacheTr.Text = "mod 简介翻译缓存读取失败"; }

            try
            {
                DirectoryInfo di = new DirectoryInfo(BrowserDataDir);
                if (di.Exists)
                {
                    long size = 0;
                    foreach (FileInfo f in di.GetFiles("*", SearchOption.AllDirectories)) size += f.Length;
                    lblCacheWv.Text = "内嵌浏览器数据（登录态、缓存）   " +
                        Math.Round(size / 1024.0 / 1024.0, 1) + " MB";
                }
                else
                {
                    lblCacheWv.Text = "内嵌浏览器数据   还没有（没在程序里开过网页）";
                }
            }
            catch { lblCacheWv.Text = "内嵌浏览器数据读取失败"; }
        }

        void OnChangeDir()
        {
            using (FolderBrowserDialog fb = new FolderBrowserDialog())
            {
                fb.Description = "选择星露谷物语游戏根目录（里面有 Stardew Valley.exe）";
                if (fb.ShowDialog(FindForm()) != DialogResult.OK) return;
                if (!ModManager.IsGameDir(fb.SelectedPath))
                {
                    MessageBox.Show(FindForm(),
                        "这个文件夹里没有找到 Stardew Valley.exe 或 StardewModdingAPI.exe。\n请选游戏根目录，不是 Mods 目录。",
                        "设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Settings.SaveGameDir(fb.SelectedPath);
                RefreshPage();
            }
        }

        void ClearTranslateCache()
        {
            try
            {
                if (File.Exists(TranslateCachePath)) File.WriteAllText(TranslateCachePath, "", new UTF8Encoding(false));
                // 让内存缓存也失效，下次扫描会重新走网络
                ModTranslator.ResetCache();
                RefreshPage();
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), ex.Message, "清空失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ClearBrowserData()
        {
            if (MessageBox.Show(FindForm(),
                "清除内嵌浏览器的登录态与缓存？\n清除后需要重新登录 Nexus。",
                "清除浏览器数据", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                DirectoryInfo di = new DirectoryInfo(BrowserDataDir);
                if (di.Exists) di.Delete(true);
                RefreshPage();
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(),
                    "清除失败（浏览器窗口可能还开着）：\n" + ex.Message,
                    "清除失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
    /// <summary>
    /// 攻略速查页:星露谷中文 Wiki(社区维护)的常用入口 + 关键词搜索,
    /// 点击分类后在内嵌浏览器里打开对应页面。
    /// </summary>
    class WikiPage : PagePanel
    {
        RoundedField searchField;
        Label searchHolder;

        /// <summary>常用攻略主题(标题 + Wiki 搜索词)。</summary>
        static readonly string[][] Topics = new string[][]
        {
            new string[] { "新手入门", "新手入门", "从零开始的前几个小时" },
            new string[] { "作物与季节", "作物", "什么季节种什么最赚" },
            new string[] { "钓鱼", "钓鱼", "渔场、鱼王与完美钓法" },
            new string[] { "矿洞探险", "矿井", "层数、怪物与电梯机制" },
            new string[] { "送礼与友谊", "友谊", "村民喜好,送对东西好感翻倍" },
            new string[] { "恋爱与婚姻", "婚姻", "可攻略对象与婚后生活" },
            new string[] { "动物饲养", "动物", "鸡牛羊猪的产出与好感" },
            new string[] { "技能升级", "技能", "五项技能与专精选择" },
            new string[] { "节日活动", "节日", "全年节日时间与玩法" },
            new string[] { "烹饪食谱", "烹饪", "菜谱来源与增益效果" },
            new string[] { "姜岛", "姜岛", "1.5 新内容:火山与金核桃" },
            new string[] { "联机玩法", "多人游戏", "联机开档、小屋与分离收益" },
        };

        public WikiPage()
        {
            Label title = new Label();
            title.Text = "攻略速查";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Ui.Text;
            title.BackColor = Color.Transparent;
            title.AutoSize = false;
            title.SetBounds(24, 2, 420, 30);
            Controls.Add(title);

            Label hint = new Label();
            hint.Text = "攻略来自星露谷中文 Wiki(社区维护),点击分类直接打开;也可以输入关键词搜索。";
            hint.Font = Ui.Small;
            hint.ForeColor = Ui.Muted;
            hint.BackColor = Color.Transparent;
            hint.AutoSize = false;
            hint.SetBounds(24, 38, 984, 20);
            Controls.Add(hint);

            // 搜索框 + 搜索按钮
            searchField = new RoundedField(752, false);
            searchField.SetBounds(24, 66, 752, 34);
            searchField.Box.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = e.SuppressKeyPress = true;
                    SearchNow();
                }
            };
            Controls.Add(searchField);

            searchHolder = new Label();
            searchHolder.Text = "输入想查的内容,比如:彩虹贝壳、祝尼魔、啤酒……";
            searchHolder.ForeColor = Ui.Faint;
            searchHolder.BackColor = Ui.Card;
            searchHolder.Font = Ui.Body;
            searchHolder.SetBounds(12, 8, 500, 20);
            searchHolder.Cursor = Cursors.IBeam;
            searchHolder.Click += delegate { searchField.Box.Focus(); };
            searchField.Controls.Add(searchHolder);
            searchField.Box.GotFocus += delegate { searchHolder.Visible = false; };
            searchField.Box.LostFocus += delegate { searchHolder.Visible = searchField.Box.Text.Length == 0; };

            RoundButton btnSearch = MakeButton("在 Wiki 搜索", 888, 62, 120, 40, true);
            btnSearch.Click += delegate { SearchNow(); };
            Controls.Add(btnSearch);

            // 分类网格:3 列 × 4 行
            for (int i = 0; i < Topics.Length; i++)
            {
                int col = i % 3;
                int row = i / 3;
                int x = 24 + col * 352;
                int y = 118 + row * 116;
                CardPanel card = new CardPanel();
                card.Title = Topics[i][0];
                card.SubTitle = Topics[i][2];
                card.Cursor = Cursors.Hand;
                card.SetBounds(x, y, 328, 100);
                string kw = Topics[i][1];
                card.Click += delegate { OpenWiki(kw); };
                Controls.Add(card);
            }
        }

        RoundButton MakeButton(string text, int x, int y, int w, int h, bool primary)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            if (primary)
            {
                b.Fill = Ui.Primary;
                b.HoverFill = Ui.PrimaryHover;
                b.DownFill = Ui.PrimaryDown;
                b.TextColor = Ui.PrimaryText;
            }
            else
            {
                b.Fill = Ui.SoftGray;
                b.HoverFill = Ui.ButtonHover;
                b.DownFill = Ui.ButtonDown;
                b.BorderColor = Ui.Border;
                b.TextColor = Ui.Text;
            }
            return b;
        }

        void SearchNow()
        {
            string kw = searchField.Box.Text.Trim();
            if (kw.Length == 0) return;
            searchHolder.Visible = false;
            OpenWiki(kw);
        }

        void OpenWiki(string keyword)
        {
            MainForm mf = FindForm() as MainForm;
            if (mf == null) return;
            mf.ShowBrowserPage("https://zh.stardewvalleywiki.com/mediawiki/index.php?search=" +
                Uri.EscapeDataString(keyword));
        }
    }

}
