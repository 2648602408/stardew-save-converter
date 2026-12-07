using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace StardewSaveTransfer
{
    /// <summary>精选 mod 清单：内嵌浏览器首页共用一份。</summary>
    static class Featured
    {
        public static List<FeaturedMod> All()
        {
            List<FeaturedMod> r = new List<FeaturedMod>();
            Add(r, "Content Patcher", "Pathoschild", "框架", "几乎所有内容 mod 的前置框架（先装它）", 1915);
            Add(r, "Automate", "Pathoschild", "自动化", "箱子连机器，自动收放产物", 1063);
            Add(r, "Chests Anywhere", "Pathoschild", "工具", "随时打开任意位置的箱子", 518);
            Add(r, "Lookup Anything", "Pathoschild", "工具", "鼠标悬停查看物品/人物信息", 541);
            Add(r, "UI Info Suite 2", "Annosz", "界面", "显示作物、钓鱼、运气等提示", 7098);
            Add(r, "NPC Map Locations", "Bouhm", "地图", "小地图上显示 NPC 实时位置", 239);
            Add(r, "Data Layers", "Pathoschild", "工具", "显示洒水、施肥、树木等图层", 1691);
            Add(r, "Tractor Mod", "Pathoschild", "工具", "开着拖拉机耕地/收割", 1401);
            Add(r, "Better Ranching", "BetterRanch", "动物", "挤奶剪毛提示，不再点空", 859);
            Add(r, "Farm Type Manager", "EnderTedi", "框架", "自定义农场生成采集物/怪物", 3231);
            Add(r, "Stardew Valley Expanded", "FlashShifter", "扩展", "大型剧情与地图扩展（需大量前置）", 3753);
            Add(r, "Happy Birthday", "Alpha_Omegasis", "玩法", "给 NPC 过生日，送礼大成功", 520);
            return r;
        }

        static void Add(List<FeaturedMod> r, string name, string author, string cat, string desc, int nexusId)
        {
            FeaturedMod f = new FeaturedMod();
            f.Name = name;
            f.Author = author;
            f.Category = cat;
            f.Desc = desc;
            f.Url = "https://www.nexusmods.com/stardewvalley/mods/" + nexusId.ToString();
            r.Add(f);
        }
    }

    /// <summary>
    /// 内嵌浏览器页：占据主界面整个页面区域（与各功能页同一套切换方式，不再是弹窗）。
    /// 内核不可用时自动改用系统浏览器打开目标地址，页面留在原地给状态提示。
    /// </summary>
    class BrowserPage : PagePanel
    {
        WebView2 web;
        Label lblStatus;
        RoundButton btnBack, btnHome, btnReload;
        bool webReady;
        bool initFailed;
        bool pendingHome;
        string modsRoot = "";
        string pendingUrl = "";

        /// <summary>是否显示「← 精选」按钮：只有从「MOD 安装」页进来的浏览器才带精选入口，
        /// 攻略页等其它来源打开的浏览器不显示（精选是 mod 下载的东西，跟攻略无关）。</summary>
        public bool ShowFeatured;

        public bool Changed;

        /// <summary>点「关闭」时通知主窗返回来源页。</summary>
        public event EventHandler CloseRequested;

        /// <summary>内核是否可用：DLL 在、且系统装了 WebView2 Runtime。</summary>
        public static bool Available()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!System.IO.File.Exists(System.IO.Path.Combine(baseDir, "Microsoft.Web.WebView2.Core.dll"))) return false;
                if (!System.IO.File.Exists(System.IO.Path.Combine(baseDir, "WebView2Loader.dll"))) return false;
                string v = CoreWebView2Environment.GetAvailableBrowserVersionString();
                return !string.IsNullOrEmpty(v);
            }
            catch
            {
                return false;
            }
        }

        public BrowserPage()
        {
            BackColor = Ui.Bg;
            DoubleBuffered = true;

            // Dock 顺序：先 web(Fill)，再工具栏(Top)、状态(Bottom)，逆序占用
            web = new WebView2();
            web.Dock = DockStyle.Fill;
            web.BackColor = Ui.Bg;
            // 加载完成前不闪白：网页底色默认跟程序同色
            try { web.DefaultBackgroundColor = Ui.Bg; } catch { }
            Controls.Add(web);

            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 48;
            bar.BackColor = Ui.Bg;
            bar.Paint += delegate(object o, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (Pen pen = new Pen(Ui.Border, 1))
                    e.Graphics.DrawLine(pen, 0, bar.Height - 1, bar.Width, bar.Height - 1);
            };
            Controls.Add(bar);

            // 工具栏按钮全部靠左聚成一排：返回 / 精选 / 刷新，不显示网页地址
            btnBack = MakeButton("← 返回", 12, 8, 108, 32, false);
            btnBack.Click += delegate
            {
                if (CloseRequested != null) CloseRequested(this, EventArgs.Empty);
            };
            bar.Controls.Add(btnBack);

            btnHome = MakeButton("← 精选", 128, 8, 86, 32, false);
            btnHome.Click += delegate { NavigateHome(); };
            bar.Controls.Add(btnHome);

            btnReload = MakeButton("刷新", 222, 8, 66, 32, false);
            btnReload.Click += delegate
            {
                if (webReady && web != null && web.CoreWebView2 != null)
                    web.CoreWebView2.Reload();
            };
            bar.Controls.Add(btnReload);

            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Bottom;
            lblStatus.Height = 26;
            lblStatus.BackColor = Ui.Bg;
            lblStatus.ForeColor = Ui.Faint;
            lblStatus.Font = Ui.Small;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Padding = new Padding(12, 0, 12, 0);
            lblStatus.Text = "";
            Controls.Add(lblStatus);

            web.CoreWebView2InitializationCompleted += delegate(object s, CoreWebView2InitializationCompletedEventArgs e)
            {
                // 异步初始化期间窗口可能已关闭，直接访问控件会 ObjectDisposedException
                if (IsDisposed || Disposing) return;
                if (!e.IsSuccess)
                {
                    string msg = e.InitializationException == null ? "未知错误" : e.InitializationException.Message;
                    InitFail(msg);
                    return;
                }
                webReady = true;
                Configure();
            };
        }

        bool preloadStarted;

        /// <summary>主窗启动时后台预初始化内核，用户第一次进浏览器页不用等 1-3 秒。</summary>
        public void Preload()
        {
            if (preloadStarted || initFailed) return;
            preloadStarted = true;
            try { web.EnsureCoreWebView2Async(null); }
            catch (Exception ex) { InitFail(ex.Message); }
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

        // ---------------------------------------------------- 打开

        /// <summary>主窗每次切进本页时调用：定位 Mods、导航到目标地址。</summary>
        public void Open(string modsRoot, string url)
        {
            this.modsRoot = modsRoot == null ? "" : modsRoot;
            // 精选按钮跟随来源上下文;没有精选时刷新按钮左移补位
            btnHome.Visible = ShowFeatured;
            btnReload.Left = (int)((ShowFeatured ? 222 : 128) * Ui.ScaleFactor);

            if (initFailed) { OpenInBackground(url); return; }
            if (!webReady)
            {
                // 内核还在初始化：先记下目标，初始化完成回调里导航
                if (url.Length > 0) pendingUrl = url;
                else pendingHome = true;
                preloadStarted = true;
                try { web.EnsureCoreWebView2Async(null); }
                catch (Exception ex) { InitFail(ex.Message); }
                return;
            }
            if (url.Length > 0) web.CoreWebView2.Navigate(url);
            else NavigateHome();
        }

        void InitFail(string msg)
        {
            initFailed = true;
            SetStatus("内核不可用（" + msg + "），已改用系统浏览器打开", Ui.Danger);
            OpenInBackground(pendingUrl.Length > 0 ? pendingUrl : "https://www.nexusmods.com/stardewvalley");
        }

        /// <summary>后台线程启动系统浏览器，避免 ShellExecute 在 UI 线程被杀软拖住。</summary>
        static void OpenInBackground(string target)
        {
            if (string.IsNullOrEmpty(target)) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { System.Diagnostics.Process.Start(target); }
                catch { }
            });
        }

        // ---------------------------------------------------- 内核

        void Configure()
        {
            CoreWebView2 core = web.CoreWebView2;

            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;

            // 网页滚动条深色化：Nexus/Vortex 自己没写滚动条样式，原生浅色滚动条
            // 在深色界面里非常扎眼。每个文档创建时注入一次覆盖样式。
            try { core.AddScriptToExecuteOnDocumentCreatedAsync(ScrollbarJs); } catch { }

            // 页面里 target=_blank 的链接留在本页里开，不弹新窗口
            core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e)
            {
                e.Handled = true;
                if (IsNxm(e.Uri)) { HandOffToVortex(e.Uri); return; }
                try { core.Navigate(e.Uri); } catch { }
            };

            // Nexus 页面上点「MOD MANAGER DOWNLOAD」会导航到 nxm://（里面带 Nexus 发的临时下载令牌）。
            // WebView2 不认识这个协议，必须先拦下来交给系统，否则点了没反应；
            // 交给 Vortex 后它就是官方的那套「自动下载 + 自动部署」，不用再手动存 zip。
            core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e)
            {
                if (!IsNxm(e.Uri)) return;
                e.Cancel = true;
                HandOffToVortex(e.Uri);
            };

            core.DownloadStarting += OnDownloadStarting;

            if (pendingUrl.Length > 0)
            {
                string u = pendingUrl;
                pendingUrl = "";
                core.Navigate(u);
            }
            else if (pendingHome)
            {
                pendingHome = false;
                NavigateHome();
            }
            else NavigateHome();
        }

        void NavigateHome()
        {
            if (!webReady || web == null || web.CoreWebView2 == null)
            {
                pendingHome = true;
                return;
            }
            try
            {
                web.CoreWebView2.NavigateToString(BuildHomeHtml());
            }
            catch (Exception ex)
            {
                SetStatus("打开精选页失败：" + ex.Message, Ui.Danger);
            }
        }

        void SetStatus(string text, Color color)
        {
            if (lblStatus == null) return;
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
        }

        // ---------------------------------------------------- 交给 Vortex

        static bool IsNxm(string url)
        {
            return url != null && url.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>把 Nexus 生成的 nxm 链接转给系统（Vortex 注册的协议），由它下载并部署。</summary>
        void HandOffToVortex(string nxmUrl)
        {
            SetStatus("已交给 Vortex，稍等它弹出来下载…", Ui.Success);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(nxmUrl)
                    {
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    try
                    {
                        BeginInvoke(new MethodInvoker(delegate
                        {
                            SetStatus("没找到能接管 nxm 的程序（Vortex 没装？）：" + ex.Message, Ui.Danger);
                        }));
                    }
                    catch { }
                }
            });
        }

        // ---------------------------------------------------- 下载

        void OnDownloadStarting(object sender, CoreWebView2DownloadStartingEventArgs e)
        {
            CoreWebView2DownloadOperation op = e.DownloadOperation;
            string path = e.ResultFilePath;

            SetStatus("正在下载：" + System.IO.Path.GetFileName(path), Ui.Muted);

            op.StateChanged += delegate
            {
                try
                {
                    if (IsDisposed || Disposing) return;
                    if (op.State == CoreWebView2DownloadState.Completed)
                    {
                        BeginInvoke(new MethodInvoker(delegate { OnDownloadDone(path); }));
                    }
                    else if (op.State == CoreWebView2DownloadState.Interrupted)
                    {
                        BeginInvoke(new MethodInvoker(delegate
                        {
                            SetStatus("下载中断：" + op.InterruptReason, Ui.Danger);
                        }));
                    }
                }
                catch { }
            };
        }

        void OnDownloadDone(string path)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".exe" || ext == ".msi")
            {
                // 安装器（如 Vortex）：不该往 Mods 里塞，提供直接运行
                SetStatus("下载完成：" + System.IO.Path.GetFileName(path), Ui.Success);
                DialogResult ir = MessageBox.Show(FindForm(),
                    "已下载安装程序：\n" + path + "\n\n现在运行它吗？\n（例如 Vortex 安装器——装完重启本程序即可识别）",
                    "下载完成", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (ir == DialogResult.Yes)
                {
                    SetStatus("正在启动安装器…", Ui.Faint);
                    OpenInBackground(path);
                }
                return;
            }

            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("已下载到：" + path + "（不是 zip，需要手动处理）", Ui.Muted);
                return;
            }

            SetStatus("下载完成：" + System.IO.Path.GetFileName(path), Ui.Success);

            DialogResult r = MessageBox.Show(FindForm(),
                "已下载：\n" + path + "\n\n现在装进 Mods 文件夹吗？",
                "下载完成", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;

            if (string.IsNullOrEmpty(modsRoot))
            {
                SetStatus("没有定位到 Mods 文件夹，请先到「设置」页指定游戏目录", Ui.Danger);
                return;
            }

            try
            {
                List<string> names = ModManager.InstallFromZip(path, modsRoot);
                Changed = true;
                SetStatus("已安装 " + names.Count + " 个 mod：" + string.Join("、", names.ToArray()), Ui.Success);
            }
            catch (Exception ex)
            {
                SetStatus("安装失败：" + ex.Message, Ui.Danger);
                MessageBox.Show(FindForm(), ex.Message, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---------------------------------------------------- 精选页

        /// <summary>注入每个文档：把网页滚动条统一成程序的深色样式。</summary>
        const string ScrollbarJs =
            "(function(){var d=document,s=d.createElement('style');" +
            "s.textContent=" +
            "'::-webkit-scrollbar{width:10px;height:10px}" +
            "::-webkit-scrollbar-track{background:#181613}" +
            "::-webkit-scrollbar-thumb{background:#3a352b;border-radius:5px}" +
            "::-webkit-scrollbar-thumb:hover{background:#4e4738}" +
            "::-webkit-scrollbar-corner{background:#181613}';" +
            "d.head.appendChild(s);})();";

        static string BuildHomeHtml()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><style>");
            sb.Append("html{background:#131211;}");
            sb.Append("body{background:#131211;color:#f0eadd;margin:0;padding:20px 24px 8px;");
            sb.Append("min-height:100vh;font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;}");
            sb.Append("::-webkit-scrollbar{width:10px;height:10px;}");
            sb.Append("::-webkit-scrollbar-track{background:#131211;}");
            sb.Append("::-webkit-scrollbar-thumb{background:#3a352b;border-radius:5px;}");
            sb.Append("::-webkit-scrollbar-thumb:hover{background:#4e4738;}");
            sb.Append("h1{font-size:19px;margin:0 0 6px;color:#fbf6ec;}");
            sb.Append(".sub{color:#8d8574;font-size:12px;margin:0 0 18px;line-height:1.6}");
            sb.Append(".card{display:block;background:#1b1916;border:1px solid #2c281f;border-radius:10px;");
            sb.Append("padding:11px 14px;margin-bottom:8px;text-decoration:none;color:inherit;");
            sb.Append("transition:border-color .15s ease, background-color .15s ease;}");
            sb.Append(".card:hover{border-color:#e8b65e;background:#241f17;}");
            sb.Append(".name{color:#f7f2e7;font-size:13.5px;font-weight:600;}");
            sb.Append(".tag{float:right;color:#8d8574;font-size:11px;}");
            sb.Append(".desc{display:block;color:#8d8574;font-size:11.5px;margin-top:4px;}");
            sb.Append("</style></head><body>");
            sb.Append("<h1>精选 MOD</h1>");
            sb.Append("<div class=\"sub\">下载需要登录（页面右上角 Sign in）。</div>");

            foreach (FeaturedMod f in Featured.All())
            {
                sb.Append("<a class=\"card\" href=\"").Append(f.Url).Append("\">");
                sb.Append("<span class=\"tag\">").Append(f.Category).Append("</span>");
                sb.Append("<span class=\"name\">").Append(f.Name).Append("</span>");
                sb.Append("<span class=\"desc\">").Append(f.Author).Append("   ·   ").Append(f.Desc).Append("</span>");
                sb.Append("</a>");
            }
            sb.Append("</body></html>");
            return sb.ToString();
        }

        // ---------------------------------------------------- 进入动画

        Timer barAnimT;
        readonly Stopwatch barAnimSw = new Stopwatch();

        /// <summary>切进页面时工具栏按钮依次滑入;只动 WinForms 按钮,不碰 WebView2(不会闪)。</summary>
        void StartBarAnim()
        {
            if (barAnimT == null)
            {
                barAnimT = new Timer();
                barAnimT.Interval = 8;
                barAnimT.Tick += BarAnimTick;
            }
            btnBack.Top = 22;
            btnHome.Top = 22;
            btnReload.Top = 22;
            barAnimSw.Restart();
            barAnimT.Start();
        }

        void BarAnimTick(object sender, EventArgs e)
        {
            if (IsDisposed) { barAnimT.Stop(); return; }
            int barAnimMs = (int)barAnimSw.ElapsedMilliseconds;
            SlideIn(btnBack, 0, barAnimMs);
            if (btnHome.Visible) SlideIn(btnHome, 40, barAnimMs);
            SlideIn(btnReload, 80, barAnimMs);
            if (barAnimMs >= 80 + 260)
            {
                btnBack.Top = 8;
                btnHome.Top = 8;
                btnReload.Top = 8;
                barAnimT.Stop();
            }
        }

        static void SlideIn(RoundButton b, int delay, int elapsed)
        {
            float t = Ui.Clamp01((elapsed - delay) / 260f);
            if (t > 0) b.Top = 8 + (int)(14f * (1f - Ui.EaseOut(t)));
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && !initFailed) StartBarAnim();
            // 页面被切走时清掉旧的下载提示,避免回来看到过期状态
            if (!Visible && lblStatus != null && lblStatus.Text.Length > 0)
                SetStatus("", Ui.Faint);
        }
    }
}
