using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace StardewSaveTransfer
{
    /// <summary>
    /// 用户自备的模型接入（OpenAI 兼容 /v1/chat/completions）。
    /// 软件不内置任何 key、也不代理请求：直连用户填的地址，key 只留在本地 settings.txt。
    /// </summary>
    static class AiConfig
    {
        public static string BaseUrl
        {
            get { return Settings.Get("aiBase", ""); }
            set { Settings.Set("aiBase", value); }
        }

        public static string ApiKey
        {
            get { return Settings.Get("aiKey", ""); }
            set { Settings.Set("aiKey", value); }
        }

        public static string Model
        {
            get { return Settings.Get("aiModel", ""); }
            set { Settings.Set("aiModel", value); }
        }

        public static bool Configured
        {
            get { return BaseUrl.Trim().Length > 0 && Model.Trim().Length > 0; }
        }

        /// <summary>允许用户直接填完整地址，也允许只填到 /v1。</summary>
        public static string Endpoint
        {
            get
            {
                string b = BaseUrl.Trim().TrimEnd('/');
                if (b.Length == 0) return "";
                if (b.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return b;
                return b + "/chat/completions";
            }
        }
    }

    /// <summary>
    /// 极简 OpenAI 兼容客户端，只做两件事：翻译 mod 简介、按需求推荐 mod。
    /// 注意边界：模型只会生成文本，不会下载文件。这里的「AI 找 mod」是给出推荐与搜索关键词，
    /// 真正的下载由用户在浏览器里完成 —— 这是 Nexus 的授权限制，不是技术偷懒。
    /// </summary>
    static class AiClient
    {
        public const int TimeoutMs = 60000;
        public static string LastError = "";

        public static string Chat(string system, string user)
        {
            return Chat(system, user, TimeoutMs);
        }

        /// <summary>带超时的版本：翻译等低优先级请求用短超时，网络不通时快速回退。</summary>
        public static string Chat(string system, string user, int timeoutMs)
        {
            LastError = "";
            if (!AiConfig.Configured)
            {
                LastError = "还没配置 AI，先到「AI」页填地址和模型";
                return null;
            }

            StringBuilder body = new StringBuilder();
            body.Append("{\"model\":\"").Append(Esc(AiConfig.Model)).Append("\"");
            body.Append(",\"temperature\":0.2");
            body.Append(",\"messages\":[");
            if (!string.IsNullOrEmpty(system))
                body.Append("{\"role\":\"system\",\"content\":\"").Append(Esc(system)).Append("\"},");
            body.Append("{\"role\":\"user\",\"content\":\"").Append(Esc(user)).Append("\"}");
            body.Append("]}");

            byte[] data = Encoding.UTF8.GetBytes(body.ToString());
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(AiConfig.Endpoint);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "StardewSaveTransfer/3.7";
                if (AiConfig.ApiKey.Trim().Length > 0)
                    req.Headers["Authorization"] = "Bearer " + AiConfig.ApiKey.Trim();
                req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream())
                    s.Write(data, 0, data.Length);

                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, string> map = ModManager.ParseFlatJson(sr.ReadToEnd());
                    string content;
                    if (map.TryGetValue("content", out content) && content.Trim().Length > 0)
                        return content.Trim();
                    LastError = "返回内容里没有 content 字段，检查地址是否为 OpenAI 兼容接口";
                    return null;
                }
            }
            catch (WebException wex)
            {
                LastError = ReadWebError(wex);
                return null;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return null;
            }
        }

        /// <summary>把服务端的报错原样带出来，否则用户只看到「失败」无从排查。</summary>
        static string ReadWebError(WebException wex)
        {
            try
            {
                if (wex.Response != null)
                {
                    using (StreamReader sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                    {
                        string err = sr.ReadToEnd();
                        return err.Length > 300 ? err.Substring(0, 300) : err;
                    }
                }
            }
            catch { }
            return wex.Message;
        }

        static string Esc(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append(' ');
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        // ------------------------------------------------------ 用途

        public static string TranslateDescription(string modName, string en)
        {
            return TranslateDescription(modName, en, TimeoutMs);
        }

        public static string TranslateDescription(string modName, string en, int timeoutMs)
        {
            string sys = "你是星露谷物语 mod 的中文翻译。把用户给出的英文 mod 简介译成简洁自然的中文。"
                + "专有名词用官方中文译名：Junimo=祝尼魔，Skull Cavern=骷髅洞穴，Pelican Town=鹈鹕镇，"
                + "Pierre=皮埃尔，Joja=乔家，Marnie=玛妮，Stardew Valley=星露谷物语。"
                + "只输出译文本身：不要加引号、不要解释、不要附原文。";
            string user = "mod 名称：" + modName + "\n英文简介：" + en;
            string r = Chat(sys, user, timeoutMs);
            if (string.IsNullOrEmpty(r)) return "";
            r = r.Trim().Trim('"').Trim();
            return r.Replace("\r", " ").Replace("\n", " ");
        }

        /// <summary>一次请求翻译多条 mod 简介；返回与输入等长的数组，失败或行数不齐时返回 null。</summary>
        public static string[] TranslateBatch(string[] texts, int timeoutMs)
        {
            if (texts == null || texts.Length == 0) return new string[0];
            StringBuilder user = new StringBuilder();
            user.Append("把下面 ").Append(texts.Length).Append(" 条星露谷 mod 简介逐条译成简洁自然的中文。");
            user.Append("严格按给出的顺序，每条输出一行，只输出译文本身：不要编号、不要空行、不要解释。\n");
            for (int i = 0; i < texts.Length; i++)
            {
                string t = texts[i] == null ? "" : texts[i].Replace("\r", " ").Replace("\n", " ").Trim();
                user.Append(t).Append('\n');
            }
            string sys = "你是星露谷物语 mod 的中文翻译。专有名词用官方中文译名：Junimo=祝尼魔，Skull Cavern=骷髅洞穴，"
                + "Pelican Town=鹈鹕镇，Pierre=皮埃尔，Joja=乔家，Marnie=玛妮，Stardew Valley=星露谷物语。";
            string r = Chat(sys, user.ToString(), timeoutMs);
            if (string.IsNullOrEmpty(r)) return null;
            string[] raw = r.Replace("\r", "\n").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> lines = new List<string>();
            foreach (string rawLine in raw)
            {
                string t = rawLine.Trim();
                int k = 0;
                while (k < t.Length && char.IsDigit(t[k])) k++;
                if (k > 0 && k < t.Length && (t[k] == '.' || t[k] == '、' || t[k] == ')' || t[k] == '）'))
                {
                    int j = k + 1;
                    while (j < t.Length && (t[j] == ' ' || t[j] == '\t')) j++;
                    t = t.Substring(j);
                }
                if (t.Length > 0) lines.Add(t.Replace("\r", " "));
            }
            if (lines.Count != texts.Length) return null;
            return lines.ToArray();
        }

        public static string Recommend(string need)
        {
            string sys = "你是星露谷物语 mod 顾问。根据用户需求，推荐 3-5 个真实存在于 Nexus Mods 的 mod。"
                + "每个占一行，格式严格为：mod英文名 | 一句话中文说明 | Nexus 搜索关键词"
                + "只输出这几行，不要编号、不要开场白、不要额外说明。";
            return Chat(sys, need);
        }
    }

    // ========================================================== 找 mod

    /// <summary>
    /// AI 找 mod：描述你要什么 → 模型给出推荐和搜索关键词 → 一键在 Nexus 搜。
    /// 下载仍在浏览器里完成（Nexus 需要登录，且第三方不得代下）。
    /// </summary>
    class AiFindDialog : Form
    {
        TextBox txtNeed;
        Panel listHost;
        Label lblStatus, lblEmpty;
        RoundButton btnAsk, btnSearch, btnClose;
        string lastKeyword = "";
        readonly List<Reco> recos = new List<Reco>();

        /// <summary>一条推荐：名字 | 中文说明 | 搜索词。</summary>
        class Reco
        {
            public string Name = "";
            public string Desc = "";
            public string Keyword = "";
        }

        public AiFindDialog()
        {
            Text = "AI 找 mod";
            ClientSize = new Size(700, 520);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Bg;
            Font = Ui.Body;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;

            AddLabel("描述你想要的效果", new Font("Microsoft YaHei UI", 13F, FontStyle.Bold), Ui.Text, 24, 14, 500, 26);
            AddLabel("推荐完点一条即可去 Nexus；页面上点「MOD MANAGER DOWNLOAD」会直接交给 Vortex 装",
                Ui.Small, Ui.Muted, 24, 42, 652, 18);

            Panel box = new Panel();
            box.SetBounds(24, 68, 652, 34);
            box.BackColor = Ui.Bg;
            box.Paint += delegate(object o, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, box.Width - 1, box.Height - 1);
                using (System.Drawing.Drawing2D.GraphicsPath p = Ui.Round(r, 8))
                using (SolidBrush b = new SolidBrush(Ui.Card))
                    pe.Graphics.FillPath(b, p);
                using (System.Drawing.Drawing2D.GraphicsPath p = Ui.Round(r, 8))
                using (Pen pen = new Pen(Ui.Border, 1))
                    pe.Graphics.DrawPath(pen, p);
            };
            Controls.Add(box);

            txtNeed = new TextBox();
            txtNeed.BorderStyle = BorderStyle.None;
            txtNeed.BackColor = Ui.Card;
            txtNeed.ForeColor = Ui.Text;
            txtNeed.Font = Ui.Body;
            txtNeed.SetBounds(12, 8, 628, 20);
            txtNeed.Text = "自动浇水、自动收获";
            box.Controls.Add(txtNeed);

            btnAsk = MakeButton("让 AI 推荐", 24, 112, 130, 36, true);
            btnAsk.Click += delegate { OnAsk(); };
            Controls.Add(btnAsk);

            // 结果区：一条一行，点谁去谁的 Nexus 页面（不再是只能整体搜一个词的纯文本）
            listHost = new Panel();
            listHost.SetBounds(24, 152, 652, 296);
            listHost.BackColor = Ui.Bg;
            listHost.AutoScroll = true;
            Controls.Add(listHost);

            lblEmpty = new Label();
            lblEmpty.AutoSize = false;
            lblEmpty.BackColor = Color.Transparent;
            lblEmpty.Font = Ui.Small;
            lblEmpty.ForeColor = Ui.Faint;
            lblEmpty.Text = "推荐结果会显示在这里，点任意一条 → 直接打开它的 Nexus 页面。";
            lblEmpty.SetBounds(4, 8, 620, 22);
            listHost.Controls.Add(lblEmpty);

            lblStatus = new Label();
            lblStatus.AutoSize = false;
            lblStatus.BackColor = Color.Transparent;
            lblStatus.Font = Ui.Small;
            lblStatus.ForeColor = Ui.Faint;
            lblStatus.SetBounds(24, 456, 652, 18);
            Controls.Add(lblStatus);

            btnSearch = MakeButton("按关键词搜 →", 24, 478, 150, 36, false);
            btnSearch.Click += delegate { OnSearch(); };
            btnSearch.Enabled = false;
            Controls.Add(btnSearch);

            btnClose = MakeButton("关闭", 606, 478, 70, 36, false);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            SetStatus("输入需求后点「让 AI 推荐」", Ui.Faint);

            Ui.ScaleFormForDpi(this);
            Opacity = 0.01;
            Shown += delegate { Ui.FadeIn(this); };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Ui.WindowChrome(this);
        }

        void AddLabel(string text, Font font, Color color, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.SetBounds(x, y, w, h);
            Controls.Add(l);
        }

        void OnAsk()
        {
            if (!AiConfig.Configured)
            {
                SetStatus("还没配置 AI，先到「AI」页填好接口地址和模型", Ui.Danger);
                return;
            }
            string need = txtNeed.Text.Trim();
            if (need.Length == 0)
            {
                SetStatus("先写一句你想要的效果", Ui.Danger);
                return;
            }

            btnAsk.Enabled = false;
            listHost.Controls.Clear();
            recos.Clear();
            SetStatus("AI 正在思考…", Ui.Faint);

            string desc = need;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string r = AiClient.Recommend(desc);
                string err = AiClient.LastError;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed) return;
                        btnAsk.Enabled = true;
                        if (r == null)
                        {
                            SetStatus("失败：" + err, Ui.Danger);
                            return;
                        }
                        FillRows(r);
                        lastKeyword = GuessKeyword(r, desc);
                        btnSearch.Enabled = lastKeyword.Length > 0;
                        SetStatus(recos.Count > 0
                            ? "点任意一条 → 直接去它的 Nexus 页面（下载交给 Vortex 或本程序自动装）"
                            : "AI 没按格式给出条目，可点「按关键词搜索」自己找", Ui.Success);
                    }));
                }
                catch { }
            });
        }

        // ---------------------------------------------------- 结果行

        void FillRows(string result)
        {
            listHost.Controls.Clear();
            recos.Clear();

            foreach (string raw in result.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] parts = line.Split('|');
                if (parts.Length < 2) continue;
                Reco r = new Reco();
                r.Name = CleanPart(parts[0]);
                r.Desc = CleanPart(parts[1]);
                r.Keyword = parts.Length >= 3 ? CleanPart(parts[2]) : r.Name;
                if (r.Name.Length == 0) continue;
                recos.Add(r);
            }

            if (recos.Count == 0)
            {
                lblEmpty.Text = "AI 这次没按「名字 | 说明 | 搜索词」的格式回，原文如下：\r\n\r\n" + result.Trim();
                lblEmpty.SetBounds(4, 8, 612, 280);
                listHost.Controls.Add(lblEmpty);
                return;
            }

            int y = 0;
            foreach (Reco reco in recos)
            {
                y += AddRow(reco, y);
            }
        }

        /// <summary>按当前 DPI 缩放：窗体在 ctor 里整体 Scale 过，后加的行要自己换算。</summary>
        float RowScale()
        {
            try
            {
                using (Graphics g = listHost.CreateGraphics()) return Math.Max(1f, g.DpiX / 96f);
            }
            catch { return 1f; }
        }

        static string CleanPart(string s)
        {
            s = s.Trim().TrimStart('-', '•', '*', '·').Trim();
            int i = 0;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i > 0 && i < s.Length && (s[i] == '.' || s[i] == '、' || s[i] == ')'))
                s = s.Substring(i + 1).Trim();
            return s;
        }

        /// <summary>画一行推荐，返回这一行占掉的高度（含行间距）。</summary>
        int AddRow(Reco r, int y)
        {
            float s = RowScale();
            int rowH = (int)(48 * s);
            int gap = (int)(6 * s);
            int rowW = Math.Max((int)(300 * s), listHost.ClientSize.Width - (int)(22 * s));

            Panel row = new Panel();
            row.SetBounds(0, y, rowW, rowH);
            row.BackColor = Ui.Bg;
            row.Cursor = Cursors.Hand;

            bool hot = false;
            row.Paint += delegate(object o, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle rect = new Rectangle(0, 0, row.Width - 1, row.Height - 1);
                using (System.Drawing.Drawing2D.GraphicsPath p = Ui.Round(rect, (int)(8 * s)))
                using (SolidBrush b = new SolidBrush(hot ? Ui.CardHover : Ui.Card))
                    pe.Graphics.FillPath(b, p);
                using (System.Drawing.Drawing2D.GraphicsPath p = Ui.Round(rect, (int)(8 * s)))
                using (Pen pen = new Pen(hot ? Ui.Primary : Ui.Border, 1f))
                    pe.Graphics.DrawPath(pen, p);
            };

            Label name = new Label();
            name.AutoSize = false;
            name.BackColor = Color.Transparent;
            name.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
            name.ForeColor = Ui.Text;
            name.Text = r.Name;
            name.SetBounds((int)(14 * s), (int)(5 * s), rowW - (int)(140 * s), (int)(22 * s));
            row.Controls.Add(name);

            Label desc = new Label();
            desc.AutoSize = false;
            desc.BackColor = Color.Transparent;
            desc.Font = Ui.Small;
            desc.ForeColor = Ui.Muted;
            desc.Text = r.Desc;
            desc.SetBounds((int)(14 * s), (int)(26 * s), rowW - (int)(140 * s), (int)(17 * s));
            row.Controls.Add(desc);

            Label go = new Label();
            go.AutoSize = false;
            go.BackColor = Color.Transparent;
            go.Font = Ui.Small;
            go.ForeColor = Ui.Primary;
            go.Text = "去 Nexus →";
            go.SetBounds(rowW - (int)(110 * s), (int)(15 * s), (int)(96 * s), (int)(18 * s));
            row.Controls.Add(go);

            EventHandler open = delegate { OpenReco(r); };
            EventHandler enter = delegate { hot = true; row.Invalidate(); };
            EventHandler leave = delegate { hot = false; row.Invalidate(); };

            Control[] all = new Control[] { row, name, desc, go };
            foreach (Control c in all)
            {
                c.Cursor = Cursors.Hand;
                c.Click += open;
                c.MouseEnter += enter;
                c.MouseLeave += leave;
            }

            listHost.Controls.Add(row);
            return rowH + gap;
        }

        /// <summary>点一条推荐：切到内嵌浏览器，直接打开这条 mod 的 Nexus 页面。</summary>
        void OpenReco(Reco r)
        {
            string kw = r.Name.Length > 0 ? r.Name : r.Keyword;
            string url = "https://www.nexusmods.com/stardewvalley/search/?gsearch="
                + Uri.EscapeDataString(kw) + "&gsearchtype=mods";

            MainForm mf = Owner as MainForm;
            if (mf == null) mf = FindForm() as MainForm;

            Close();
            if (mf != null)
            {
                mf.ShowBrowserPage(url);
                return;
            }
            try { System.Diagnostics.Process.Start(url); } catch { }
        }

        /// <summary>优先用 AI 给的第三列；没有就用用户原话。</summary>
        static string GuessKeyword(string result, string need)
        {
            foreach (string line in result.Split('\n'))
            {
                string[] parts = line.Split('|');
                if (parts.Length >= 3)
                {
                    string k = parts[2].Trim();
                    if (k.Length > 0) return k;
                }
            }
            return need.Length > 40 ? need.Substring(0, 40) : need;
        }

        void OnSearch()
        {
            try
            {
                string url = "https://www.nexusmods.com/stardewvalley/search/?gsearch="
                    + Uri.EscapeDataString(lastKeyword) + "&gsearchtype=mods";
                System.Diagnostics.Process.Start(url);
                SetStatus("已在系统浏览器打开关键词搜索页（Nexus 需登录才能下载）", Ui.Success);
            }
            catch (Exception ex)
            {
                SetStatus("打开失败：" + ex.Message, Ui.Danger);
            }
        }

        void SetStatus(string text, Color color)
        {
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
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
    }
}
