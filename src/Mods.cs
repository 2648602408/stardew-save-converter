using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

namespace StardewSaveTransfer
{
    /// <summary>一个 SMAPI mod 的元信息。</summary>
    class ModInfo
    {
        public string ModsRoot = "";
        public string FolderPath = "";
        public string FolderName = "";
        public string Name = "";
        public string Author = "";
        public string Version = "";
        public string UniqueId = "";
        public string Description = "";
        public bool Enabled = true;
        public string Error = "";
        /// <summary>自动翻译的中文简介；为空表示还没翻或翻译失败，此时显示英文原文。</summary>
        public string DescZh = "";
        /// <summary>manifest.json 里的更新键(如 Nexus:1063),SMAPI web API 用它查最新版本。</summary>
        public List<string> UpdateKeys = new List<string>();
        /// <summary>检查更新后填:可更新到的最新版本;为空表示没有更新或未检查。</summary>
        public string UpdateLatest = "";
        /// <summary>最新版本对应的页面地址。</summary>
        public string UpdateUrl = "";

        /// <summary>界面上优先显示中文，没有就用原文。</summary>
        public string DescriptionText
        {
            get { return DescZh.Length > 0 ? DescZh : Description; }
        }

        public string DisplayName
        {
            get { return Name.Length > 0 ? Name : FolderName; }
        }
    }

    /// <summary>
    /// Mod 更新检查:SMAPI 官方 web API(https://smapi.io/api,匿名 POST,公开协议)。
    /// 只查版本并提示,不代下任何文件 —— 下载仍走「MOD 安装」页的正规渠道。
    /// </summary>
    static class ModUpdateService
    {
        const string ApiUrl = "https://smapi.io/api/v4.5.2/mods";

        /// <summary>
        /// 后台线程批量查询;完成后在 UI 线程回调 (可更新数, 检查总数)。
        /// 只有 manifest 带 UpdateKeys 的 mod 会参与检查。
        /// </summary>
        // 上一次检查的结果状态：LastOk=false 表示根本没连上接口（断网/被拦截），
        // LastError 是原始异常信息。以前网络失败会被吞掉并把 total 清零，
        // 界面就会误报「manifest 缺少 UpdateKeys 字段」，把用户引向完全错误的方向。
        public static bool LastOk = true;
        public static string LastError = "";

        public static void CheckAsync(List<ModInfo> mods, Action<int, int> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                int updated = 0;
                int total = 0;
                List<ModInfo> changed = new List<ModInfo>();
                try
                {
                    List<ModInfo> targets = new List<ModInfo>();
                    foreach (ModInfo m in mods)
                    {
                        if (m.Error.Length == 0 && m.UniqueId.Length > 0 && m.UpdateKeys.Count > 0)
                            targets.Add(m);
                    }
                    total = targets.Count;

                    if (total > 0)
                    {
                        LastOk = true;
                        LastError = "";
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        List<Dictionary<string, object>> search = new List<Dictionary<string, object>>();
                        foreach (ModInfo m in targets)
                        {
                            search.Add(new Dictionary<string, object>
                            {
                                { "ID", m.UniqueId },
                                { "InstalledVersion", m.Version },
                                { "UpdateKeys", m.UpdateKeys.ToArray() },
                                { "IsBroken", false }
                            });
                        }
                        Dictionary<string, object> payload = new Dictionary<string, object>
                        {
                            { "Mods", search.ToArray() },
                            { "IncludeExtendedMetadata", false },
                            { "ApiVersion", "4.5.2" },
                            { "GameVersion", "" },
                            { "Platform", "Windows" }
                        };
                        string resp = PostJson(ApiUrl, ser.Serialize(payload));

                        var entries = ser.Deserialize<Dictionary<string, object>[]>(resp) ?? new Dictionary<string, object>[0];
                        Dictionary<string, Dictionary<string, object>> byId = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
                        foreach (object e in entries)
                        {
                            Dictionary<string, object> d = e as Dictionary<string, object>;
                            if (d == null) continue;
                            string id = AsString(Get(d, "id"));
                            if (id.Length > 0) byId[id] = d;
                        }

                        foreach (ModInfo m in targets)
                        {
                            Dictionary<string, object> d;
                            if (!byId.TryGetValue(m.UniqueId, out d)) continue;

                            string latest = "";
                            string url = "";
                            object sug;
                            if (d.TryGetValue("suggestedUpdate", out sug) && sug is Dictionary<string, object>)
                            {
                                Dictionary<string, object> su = (Dictionary<string, object>)sug;
                                latest = AsString(Get(su, "version"));
                                url = AsString(Get(su, "url"));
                            }
                            if (latest.Length == 0) continue;

                            if (CompareVersions(latest, m.Version) > 0)
                            {
                                m.UpdateLatest = latest;
                                m.UpdateUrl = url;
                                updated++;
                                changed.Add(m);
                            }
                            else
                            {
                                m.UpdateLatest = "";
                                m.UpdateUrl = "";
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // 网络失败不影响本地功能，但必须把真实原因带出去，不能伪装成“没有更新键”
                    LastOk = false;
                    LastError = ex.Message;
                    try
                    {
                        File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "smapi.log"),
                            DateTime.Now.ToString("MM-dd HH:mm:ss") + " " + ex.ToString() + "\r\n", Encoding.UTF8);
                    }
                    catch { }
                    total = 0;
                    updated = 0;
                }

                if (done != null) done(updated, total);
            });
        }

        static object Get(Dictionary<string, object> map, string key)
        {
            object v;
            return map.TryGetValue(key, out v) ? v : null;
        }

        static string AsString(object v)
        {
            return v == null ? "" : v.ToString();
        }

        static string PostJson(string url, string body)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.UserAgent = "StardewSaveTransfer/" + StardewSaveTransfer.Ui.AppVersion;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            byte[] data = Encoding.UTF8.GetBytes(body);
            req.ContentLength = data.Length;
            using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        /// <summary>语义化版本比较:返回 &lt;0 / 0 / &gt;0。支持 1.2.3、v1.2.3、1.2.3-beta.2 这类格式。</summary>
        public static int CompareVersions(string a, string b)
        {
            long[] pa = ParseParts(a);
            long[] pb = ParseParts(b);
            for (int i = 0; i < 3; i++)
            {
                if (pa[i] != pb[i]) return pa[i].CompareTo(pb[i]);
            }
            bool preA = (a.IndexOf('-') >= 0);
            bool preB = (b.IndexOf('-') >= 0);
            if (preA != preB) return preA ? -1 : 1;   // 预发布版低于正式版
            return 0;
        }

        static long[] ParseParts(string v)
        {
            if (v == null) v = "";
            v = v.Trim();
            if (v.StartsWith("v") || v.StartsWith("V")) v = v.Substring(1);
            int cut = v.IndexOf('-');
            if (cut >= 0) v = v.Substring(0, cut);
            long[] r = new long[3];
            string[] parts = v.Split('.');
            for (int i = 0; i < 3 && i < parts.Length; i++)
            {
                StringBuilder num = new StringBuilder();
                foreach (char c in parts[i])
                {
                    if (char.IsDigit(c)) num.Append(c);
                    else break;
                }
                if (num.Length > 0) r[i] = long.Parse(num.ToString());
            }
            return r;
        }
    }

    /// <summary>
    /// MOD 的扫描与安装。
    /// 启用/禁用的实现是给文件夹名加/去掉开头的点 —— SMAPI 官方文档就是这个机制，
    /// 不搬文件、不写状态文件，随时可逆。
    /// </summary>
    static class ModManager
    {

        const string ModsFolderName = "Mods";
        const string TrashFolderName = "Mods_已卸载";

        // ---------------------------------------------------------- 游戏目录

        /// <summary>按 配置 → Steam 库 → 常见路径 的顺序找游戏目录，找不到返回空串。</summary>
        // 探测结果缓存：null=没探测过；""=探测过但没找到；非空=找到的目录。
        // 找到后只要目录仍有效就直接复用；没找到就不再每次切页都全盘扫
        // （设置页的「重新探测」会清缓存），避免 UI 线程反复做磁盘探测。
        static string detectCache;

        public static string DetectGameDir()
        {
            if (detectCache != null)
            {
                if (detectCache.Length == 0) return "";
                if (IsGameDir(detectCache)) return detectCache;
            }
            string r = DetectGameDirUncached();
            detectCache = r;
            return r;
        }

        public static void InvalidateDetectCache()
        {
            detectCache = null;
        }

        static string DetectGameDirUncached()
        {
            string saved = Settings.LoadGameDir();
            if (saved.Length > 0 && IsGameDir(saved)) return saved;

            foreach (string lib in SteamLibraries())
            {
                string p = Path.Combine(lib, "steamapps", "common", "Stardew Valley");
                if (IsGameDir(p)) return p;
            }

            string[] common = new string[]
            {
                @"C:\Program Files (x86)\Steam\steamapps\common\Stardew Valley",
                @"D:\Steam\steamapps\common\Stardew Valley",
                @"D:\SteamLibrary\steamapps\common\Stardew Valley",
                @"E:\Steam\steamapps\common\Stardew Valley",
                @"E:\SteamLibrary\steamapps\common\Stardew Valley",
                @"C:\Program Files (x86)\GOG Galaxy\Games\Stardew Valley",
                @"C:\GOG Games\Stardew Valley",
                @"C:\XboxGames\Stardew Valley"
            };
            foreach (string p in common)
            {
                if (IsGameDir(p)) return p;
            }
            return "";
        }

        /// <summary>游戏目录的判定标准：能同时看到游戏主程序和 Mods 目录。</summary>
        public static bool IsGameDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                if (!Directory.Exists(dir)) return false;
                bool exe = File.Exists(Path.Combine(dir, "Stardew Valley.exe"))
                    || File.Exists(Path.Combine(dir, "StardewModdingAPI.exe"));
                return exe;
            }
            catch { return false; }
        }

        public static bool HasSmapi(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return false;
            try { return File.Exists(Path.Combine(gameDir, "StardewModdingAPI.exe")); }
            catch { return false; }
        }

        public static string ModsRoot(string gameDir)
        {
            return Path.Combine(gameDir, ModsFolderName);
        }

        /// <summary>从 Steam 安装目录读 libraryfolders.vdf，拿到所有库的位置。</summary>
        static List<string> SteamLibraries()
        {
            List<string> libs = new List<string>();
            string steam = "";

            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null);
                if (v != null) steam = v.ToString();
            }
            catch { }

            if (steam.Length == 0)
            {
                try
                {
                    object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null);
                    if (v != null) steam = v.ToString();
                }
                catch { }
            }

            if (steam.Length == 0) return libs;

            steam = steam.Replace('/', '\\').TrimEnd('\\');
            if (Directory.Exists(steam)) libs.Add(steam);

            string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) return libs;

            try
            {
                string text = File.ReadAllText(vdf);
                int idx = 0;
                while (true)
                {
                    int k = text.IndexOf("\"path\"", idx, StringComparison.OrdinalIgnoreCase);
                    if (k < 0) break;
                    int q1 = text.IndexOf('"', k + 6);
                    if (q1 < 0) break;
                    int q2 = text.IndexOf('"', q1 + 1);
                    if (q2 < 0) break;
                    string p = text.Substring(q1 + 1, q2 - q1 - 1).Replace("\\\\", "\\").TrimEnd('\\');
                    if (p.Length > 2 && Directory.Exists(p)
                        && !libs.Exists(delegate(string x) { return string.Equals(x, p, StringComparison.OrdinalIgnoreCase); }))
                        libs.Add(p);
                    idx = q2 + 1;
                }
            }
            catch { }

            return libs;
        }

        // ---------------------------------------------------------- 扫描

        /// <summary>递归找 Mods 下所有 manifest.json，一个 manifest 就是一个 mod。</summary>
        public static List<ModInfo> Scan(string modsRoot)
        {
            List<ModInfo> list = new List<ModInfo>();
            if (string.IsNullOrEmpty(modsRoot) || !Directory.Exists(modsRoot)) return list;

            string root = Path.GetFullPath(modsRoot).TrimEnd('\\');
            string[] manifests;
            try
            {
                manifests = Directory.GetFiles(root, "manifest.json", SearchOption.AllDirectories);
            }
            catch
            {
                return list;
            }

            foreach (string mf in manifests)
            {
                try
                {
                    string dir = Path.GetDirectoryName(mf);
                    ModInfo m = new ModInfo();
                    m.ModsRoot = root;
                    m.FolderPath = dir;
                    m.FolderName = Path.GetFileName(dir);
                    m.Enabled = IsEnabledPath(root, dir);

                    string manifestJson = File.ReadAllText(mf, Encoding.UTF8);
                    Dictionary<string, string> j = ParseFlatJson(manifestJson);
                    m.Name = Get(j, "Name");
                    m.Author = Get(j, "Author");
                    m.Version = Get(j, "Version");
                    m.UniqueId = Get(j, "UniqueID");
                    m.Description = Get(j, "Description").Replace("\r", " ").Replace("\n", " ").Trim();
                    m.UpdateKeys = ParseUpdateKeys(manifestJson);
                    if (m.Name.Length == 0) m.Name = m.FolderName.TrimStart('.');
                    list.Add(m);
                }
                catch (Exception ex)
                {
                    ModInfo m = new ModInfo();
                    m.ModsRoot = root;
                    m.FolderPath = Path.GetDirectoryName(mf);
                    m.FolderName = Path.GetFileName(m.FolderPath);
                    m.Name = m.FolderName;
                    m.Error = ex.Message;
                    list.Add(m);
                }
            }

            list.Sort(delegate(ModInfo a, ModInfo b)
            {
                if (a.Enabled != b.Enabled) return a.Enabled ? -1 : 1;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        /// <summary>路径上任意一级目录以点开头，SMAPI 就不会加载它。</summary>
        static bool IsEnabledPath(string modsRoot, string modDir)
        {
            string rel = modDir.Substring(modsRoot.Length).TrimStart('\\');
            string[] segs = rel.Split('\\');
            for (int i = 0; i < segs.Length; i++)
            {
                string s = segs[i];
                if (s.Length > 0 && s[0] == '.') return false;
            }
            return true;
        }

        static string Get(Dictionary<string, string> map, string key)
        {
            string v;
            return map.TryGetValue(key, out v) ? v : "";
        }

        /// <summary>
        /// 解析 manifest.json 的顶层字段。
        /// 不引入外部 JSON 库（保持单文件依赖），也避免手写正则被描述文本里的引号骗到：
        /// 这里按字符扫描，字符串内部一律跳过。
        /// </summary>
        /// <summary>
        /// 按完整键名在 JSON 任意层级取一个字符串值（带转义还原）。
        /// ParseFlatJson 是平铺扫描器，遇到 "responseData":{...} 这类嵌套对象时，
        /// 值里的键会被整段跳过——MyMemory 的 translatedText 就藏在这里，必须用这个取。
        /// </summary>
        public static string ExtractJsonStringValue(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key)) return null;
            string needle = "\"" + key + "\"";
            int i = 0, n = json.Length;
            while (true)
            {
                int q = json.IndexOf(needle, i, StringComparison.Ordinal);
                if (q < 0) return null;
                int j = q + needle.Length;
                while (j < n && char.IsWhiteSpace(json[j])) j++;
                if (j >= n) return null;
                if (json[j] != ':') { i = q + needle.Length; continue; }
                j++;
                while (j < n && char.IsWhiteSpace(json[j])) j++;
                if (j >= n || json[j] != '"') { i = q + needle.Length; continue; }
                j++;
                StringBuilder val = new StringBuilder();
                while (j < n && json[j] != '"')
                {
                    if (json[j] == '\\' && j + 1 < n)
                    {
                        j++;
                        char c = json[j];
                        if (c == 'n') val.Append('\n');
                        else if (c == 't') val.Append('\t');
                        else if (c == 'r') val.Append('\r');
                        else if (c == 'u' && j + 4 < n)
                        {
                            int code;
                            if (int.TryParse(json.Substring(j + 1, 4), NumberStyles.HexNumber,
                                    CultureInfo.InvariantCulture, out code))
                            {
                                val.Append((char)code);
                                j += 4;
                            }
                            else val.Append(c);
                        }
                        else val.Append(c);
                    }
                    else val.Append(json[j]);
                    j++;
                }
                return val.ToString();
            }
        }
        /// <summary>
        /// 从 manifest.json 原文里提取 UpdateKeys 字符串数组(轻量提取,不依赖完整 JSON 解析)。
        /// </summary>
        static List<string> ParseUpdateKeys(string json)
        {
            List<string> keys = new List<string>();
            if (json == null || json.Length == 0) return keys;
            int k = json.IndexOf("\"UpdateKeys\"");
            if (k < 0) return keys;
            int bracket = json.IndexOf('[', k);
            if (bracket < 0) return keys;
            int end = json.IndexOf(']', bracket);
            if (end < 0) end = json.Length - 1;
            string arr = json.Substring(bracket + 1, end - bracket - 1);
            int i = 0;
            while (true)
            {
                int q = arr.IndexOf('"', i);
                if (q < 0) break;
                int q2 = arr.IndexOf('"', q + 1);
                if (q2 < 0) break;
                keys.Add(arr.Substring(q + 1, q2 - q - 1));
                i = q2 + 1;
            }
            return keys;
        }


        public static Dictionary<string, string> ParseFlatJson(string json)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(json)) return map;

            int i = 0, n = json.Length;
            while (i < n)
            {
                int q = json.IndexOf('"', i);
                if (q < 0) break;

                StringBuilder key = new StringBuilder();
                i = q + 1;
                while (i < n && json[i] != '"')
                {
                    if (json[i] == '\\' && i + 1 < n) i++;
                    key.Append(json[i]);
                    i++;
                }
                if (i >= n) break;
                i++;

                int j = i;
                while (j < n && char.IsWhiteSpace(json[j])) j++;
                if (j >= n || json[j] != ':') continue;

                j++;
                while (j < n && char.IsWhiteSpace(json[j])) j++;
                if (j >= n) break;

                if (json[j] == '"')
                {
                    StringBuilder val = new StringBuilder();
                    j++;
                    while (j < n && json[j] != '"')
                    {
                        if (json[j] == '\\' && j + 1 < n)
                        {
                            j++;
                            char c = json[j];
                            if (c == 'n') val.Append('\n');
                            else if (c == 't') val.Append('\t');
                            else if (c == 'r') val.Append('\r');
                            else if (c == 'u' && j + 4 < n)
                            {
                                // MyMemory 返回的是 \uXXXX 转义，必须还原成真字符
                                int code;
                                if (int.TryParse(json.Substring(j + 1, 4), NumberStyles.HexNumber,
                                        CultureInfo.InvariantCulture, out code))
                                {
                                    val.Append((char)code);
                                    j += 4;
                                }
                                else val.Append(c);
                            }
                            else val.Append(c);
                        }
                        else val.Append(json[j]);
                        j++;
                    }
                    i = j + 1;
                    string k = key.ToString();
                    if (!map.ContainsKey(k)) map[k] = val.ToString();
                }
                else
                {
                    // 数组 / 数字 / 布尔：跳过，等下一个 key
                    while (j < n && json[j] != ',' && json[j] != '}' && json[j] != ']') j++;
                    i = j;
                }
            }
            return map;
        }

        // ---------------------------------------------------------- 启用 / 禁用

        public static void SetEnabled(ModInfo mod, bool enabled)
        {
            if (mod == null) return;
            string dir = mod.FolderPath;
            string parent = Path.GetDirectoryName(dir);
            string name = Path.GetFileName(dir);

            if (enabled == mod.Enabled) return;

            string target;
            if (enabled)
            {
                if (name.Length <= 1 || name[0] != '.') return;
                target = Path.Combine(parent, name.Substring(1));
            }
            else
            {
                if (name.Length > 0 && name[0] == '.') return;
                target = Path.Combine(parent, "." + name);
            }

            if (Directory.Exists(target))
                throw new Exception("同名文件夹已存在，无法改名：" + Path.GetFileName(target));

            MoveDir(dir, target);
            mod.FolderPath = target;
            mod.FolderName = Path.GetFileName(target);
            mod.Enabled = enabled;
        }

        /// <summary>
        /// 目录改名：.NET 的 Directory.Move 内部只调 MoveFile，遇到杀软/索引服务
        /// 短暂持句柄会直接甩"访问被拒绝"；这里退回 Win32 MoveFileEx 再试，并整体重试，
        /// 最终失败时把 HRESULT 带出去，便于定位是权限还是占用。
        /// </summary>
        static void MoveDir(string src, string dst)
        {
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) System.Threading.Thread.Sleep(150);
                try
                {
                    Directory.Move(src, dst);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
                try
                {
                    if (MoveFileEx(src, dst, MOVEFILE_COPY_ALLOWED)) return;
                }
                catch { }
            }
            string detail = last == null ? "未知错误" : last.Message;
            throw new Exception(detail + "（HRESULT 0x" + (last == null ? 0 : last.HResult).ToString("X8") + "）", last);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

        const int MOVEFILE_COPY_ALLOWED = 2;

        // ---------------------------------------------------------- 安装

        /// <summary>
        /// 从 zip 安装。返回装进去的文件夹名。
        /// 解压后递归找 manifest.json，只取最外层的（避免 mod 内嵌子 mod 被重复安装）。
        /// </summary>
        public static List<string> InstallFromZip(string zipPath, string modsRoot)
        {
            if (!File.Exists(zipPath)) throw new Exception("找不到压缩包：" + zipPath);
            if (!Directory.Exists(modsRoot)) Directory.CreateDirectory(modsRoot);

            List<string> installed = new List<string>();
            string temp = Path.Combine(Path.GetTempPath(), "sdv_mod_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(temp);
            try
            {
                SaveIO.UnzipSafely(zipPath, temp);

                string[] manifests = Directory.GetFiles(temp, "manifest.json", SearchOption.AllDirectories);
                if (manifests.Length == 0)
                    throw new Exception("压缩包里没有 manifest.json，可能不是 SMAPI mod（XNB 类 mod 暂不支持）");

                List<string> roots = new List<string>();
                foreach (string mf in manifests)
                {
                    string d = Path.GetDirectoryName(mf).TrimEnd('\\');
                    bool nested = false;
                    foreach (string other in manifests)
                    {
                        string od = Path.GetDirectoryName(other).TrimEnd('\\');
                        if (!string.Equals(od, d, StringComparison.OrdinalIgnoreCase)
                            && d.StartsWith(od + "\\", StringComparison.OrdinalIgnoreCase))
                        {
                            nested = true;
                            break;
                        }
                    }
                    if (!nested && !roots.Exists(delegate(string x) { return string.Equals(x, d, StringComparison.OrdinalIgnoreCase); }))
                        roots.Add(d);
                }

                foreach (string src in roots)
                {
                    string name = Path.GetFileName(src).TrimStart('.');
                    if (name.Length == 0) name = "未命名Mod";
                    string dest = UniqueDir(Path.Combine(modsRoot, SaveIO.SanitizeFolderName(name)));
                    CopyDir(src, dest);
                    installed.Add(Path.GetFileName(dest));
                }
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
            return installed;
        }

        static string UniqueDir(string path)
        {
            if (!Directory.Exists(path)) return path;
            for (int i = 2; i < 1000; i++)
            {
                string p = path + "_" + i;
                if (!Directory.Exists(p)) return p;
            }
            return path + "_" + DateTime.Now.Ticks;
        }

        static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src))
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        // ---------------------------------------------------------- 卸载

        /// <summary>
        /// 卸载 = 移到游戏目录下的 Mods_已卸载，不做不可逆删除。
        /// 用户反悔可以直接拖回来。
        /// </summary>
        public static string Uninstall(ModInfo mod)
        {
            if (mod == null) return "";
            string gameDir = Path.GetDirectoryName(mod.ModsRoot.TrimEnd('\\'));
            string trash = Path.Combine(gameDir, TrashFolderName);
            Directory.CreateDirectory(trash);

            string dest = Path.Combine(trash,
                Path.GetFileName(mod.FolderPath).TrimStart('.') + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            dest = UniqueDir(dest);
            Directory.Move(mod.FolderPath, dest);
            return dest;
        }
    }

    /// <summary>
    /// mod 简介翻译。
    /// 后端用 MyMemory 免费接口：实测本机 Google 与 Edge 翻译接口都不通，只有它能连，
    /// 且无需申请 key、用户零配置。译文按 UniqueID@Version 缓存在 exe 旁边，
    /// 同一个 mod 只翻译一次；任何失败都保留英文原文，绝不阻塞界面。
    /// </summary>
    static class ModTranslator
    {
        static volatile bool aiBroken;
        const string Endpoint = "https://api.mymemory.translated.net/get?q={0}&langpair={1}";
        const int MaxLen = 400;
        const int TimeoutMs = 8000;

        static readonly Dictionary<string, string> Cache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly object Sync = new object();
        static bool loaded;

        static string CachePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mod_desc_zh.txt"); }
        }

        public static string CacheKey(ModInfo m)
        {
            if (m == null) return "";
            string id = m.UniqueId.Length > 0 ? m.UniqueId : m.FolderName;
            return id + "@" + m.Version;
        }

        static void EnsureLoaded()
        {
            if (loaded) return;
            lock (Sync)
            {
                if (loaded) return;
                loaded = true;
                try
                {
                    if (!File.Exists(CachePath)) return;
                    foreach (string line in File.ReadAllLines(CachePath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('\t');
                        if (i <= 0 || i + 1 >= line.Length) continue;
                        Cache[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
                }
                catch { }
            }
        }

        /// <summary>清空内存缓存并标记重新读盘（「设置」页清空翻译缓存用）。</summary>
        public static void ResetCache()
        {
            lock (Sync) { Cache.Clear(); loaded = false; }
        }

        public static string Cached(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            EnsureLoaded();
            lock (Sync)
            {
                string v;
                return Cache.TryGetValue(key, out v) ? v : "";
            }
        }

        /// <summary>已经是中文就不用再翻（避免把中文翻成乱码）。</summary>
        public static bool NeedsTranslation(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int cn = 0, total = 0;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c)) continue;
                if (char.IsPunctuation(c) || char.IsSymbol(c)) continue;
                total++;
                if (c >= 0x4E00 && c <= 0x9FFF) cn++;
            }
            return total > 0 && cn * 100 / total < 40;
        }

        /// <summary>翻译一段并写缓存；失败或无需要返回空串。</summary>
        static void Store(string key, string zh)
        {
            lock (Sync) { Cache[key] = zh; }
            try
            {
                lock (Sync) File.AppendAllText(CachePath, key + "\t" + zh + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        public static string Translate(string key, string text, string modName)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (string.IsNullOrEmpty(key)) key = text;

            string hit = Cached(key);
            if (hit.Length > 0) return hit;

            // 配了模型就先用模型翻：术语准确度远好于免费机翻。
            // 但模型网络慢/不可用时不能每条都等满 60 秒：翻译只用 15 秒短超时，
            // 失败一次就本次会话熔断，直接走免费接口。
            if (AiConfig.Configured && !aiBroken)
            {
                string ai = AiClient.TranslateDescription(modName, text, 15000);
                if (ai.Length > 0)
                {
                    ai = PostFix(ai);
                    Store(key, ai);
                    return ai;
                }
                aiBroken = true;
            }

            string q = text.Length > MaxLen ? text.Substring(0, MaxLen) : text;
            string url = string.Format(Endpoint,
                Uri.EscapeDataString(q), Uri.EscapeDataString("en|zh-CN"));

            string body = HttpGet(url);
            if (body == null) return "";

            // translatedText 嵌套在 responseData 对象里，平铺扫描取不到
            string zh = ModManager.ExtractJsonStringValue(body, "translatedText");
            if (string.IsNullOrEmpty(zh)) return "";

            zh = PostFix(zh.Replace("\r", " ").Replace("\n", " ").Trim());
            if (zh.Length == 0) return "";
            // 原样返回说明服务没翻（多半是短名或已是目标语），别写进缓存
            if (string.Equals(zh, q, StringComparison.OrdinalIgnoreCase)) return "";

            Store(key, zh);
            return zh;
        }

        /// <summary>
        /// 机翻对星露谷专有名词不敏感，做一层轻量纠正。
        /// 只收「确定会错且不会误伤」的词，宁缺毋滥。
        /// </summary>
        static readonly string[,] Fixes = new string[,]
        {
            { "朱尼莫", "祝尼魔" },
            { "祝尼莫", "祝尼魔" },
            { "朱尼摩", "祝尼魔" },
            { "香草游戏", "原版游戏" },
            { "香草版", "原版" },
            { "农民", "农夫" },
            { "星露谷物语谷", "星露谷物语" },
            { "模组", "mod" },
            { "改装", "mod" }
        };

        static string PostFix(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            for (int i = 0; i < Fixes.GetLength(0); i++)
            {
                if (s.IndexOf(Fixes[i, 0], StringComparison.Ordinal) >= 0)
                    s = s.Replace(Fixes[i, 0], Fixes[i, 1]);
            }
            return s;
        }

        static string HttpGet(string url)
        {
            return HttpGet(url, TimeoutMs);
        }

        static string HttpGet(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "StardewSaveTransfer/3.4 (mod description translator)";
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                {
                    if (res.StatusCode != HttpStatusCode.OK) return null;
                    using (StreamReader sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
                        return sr.ReadToEnd();
                }
            }
            catch (Exception ex)
            {
                TLog("http " + ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max);
        }

        // 一次批量翻译最多几条、单条截断多少、整包上限（MyMemory 单请求约 500 字符）。
        const int BatchSize = 3;
        const int BatchTextMax = 140;
        const int BatchPacketMax = 460;
        const string BatchSep = "\n|||\n";

        /// <summary>MyMemory 批量翻译：返回与 batch 等长的中文数组；失败/条数不齐返回 null。</summary>
        static string[] MyMemoryBatch(List<ModInfo> batch)
        {
            if (batch == null || batch.Count == 0) return new string[0];
            List<string> texts = new List<string>();
            StringBuilder combo = new StringBuilder();
            for (int i = 0; i < batch.Count; i++)
            {
                string t = Truncate(batch[i].Description, BatchTextMax);
                if (t.Length == 0) t = batch[i].DisplayName;
                texts.Add(t);
                if (i > 0) combo.Append(BatchSep);
                combo.Append(t);
            }
            if (combo.Length > BatchPacketMax) return null;
            string url = string.Format(Endpoint, Uri.EscapeDataString(combo.ToString()), Uri.EscapeDataString("en|zh-CN"));
            string body = HttpGet(url, 12000);
            TLog("url " + url.Length + " body " + (body == null ? "null" : body.Length.ToString()));
            if (body == null) return null;
            string zh = ExtractTranslated(body);
            if (string.IsNullOrEmpty(zh))
            {
                TLog("no-trans text  body " + (body.Length > 300 ? body.Substring(0, 300) : body));
                return null;
            }
            string[] parts = zh.Replace("\r", "\n").Split(new string[] { "|||" }, StringSplitOptions.None);
            if (parts.Length != batch.Count) return null;
            string[] res = new string[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string t = PostFix(parts[i].Replace("\r", " ").Replace("\n", " ").Trim());
                if (t.Length == 0) return null;
                res[i] = t;
            }
            return res;
        }

        /// <summary>从 MyMemory 响应里取 responseData.translatedText，并反转义 \\uXXXX、\\/ 等。</summary>
        static string ExtractTranslated(string body)
        {
            string key = "\"translatedText\":\"";
            int i = body.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            i += key.Length;
            StringBuilder sb = new StringBuilder();
            for (; i < body.Length; i++)
            {
                char c = body[i];
                if (c == '\\' && i + 1 < body.Length)
                {
                    char n = body[i + 1];
                    if (n == 'u' && i + 5 < body.Length)
                    {
                        int code;
                        if (int.TryParse(body.Substring(i + 2, 4), System.Globalization.NumberStyles.HexNumber, null, out code))
                        {
                            sb.Append((char)code);
                            i += 5;
                            continue;
                        }
                    }
                    if (n == '\"' || n == '\\' || n == '/') { sb.Append(n); i++; continue; }
                    if (n == 'n') { sb.Append('\n'); i++; continue; }
                    if (n == 'r') { sb.Append('\r'); i++; continue; }
                    if (n == 't') { sb.Append('\t'); i++; continue; }
                    sb.Append(n);
                    i++;
                    continue;
                }
                if (c == '\"') break;
                sb.Append(c);
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        static void TLog(string s)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "translate.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>
        /// 后台并行翻译（3 个 worker，每批 4 条）：一次请求翻多条，速度约为逐条的 3~4 倍。
        /// 配了 AI 时优先让模型整批翻；AI 失败或未配置时用 MyMemory 批量，再失败才退回单条。
        /// </summary>
        public static void FillAsync(List<ModInfo> mods, Action<ModInfo> onEach)
        {
            if (mods == null || mods.Count == 0) return;
            List<ModInfo> todo = new List<ModInfo>();
            foreach (ModInfo m in mods)
            {
                if (m != null && m.Description.Length > 0 && m.DescZh.Length == 0) todo.Add(m);
            }
            if (todo.Count == 0) return;

            int index = -1;
            object gate = new object();
            for (int w = 0; w < 3; w++)
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    while (true)
                    {
                        List<ModInfo> batch = new List<ModInfo>();
                        lock (gate)
                        {
                            for (int k = 0; k < BatchSize; k++)
                            {
                                index++;
                                if (index >= todo.Count) break;
                                batch.Add(todo[index]);
                            }
                        }
                        if (batch.Count == 0) return;

                        bool[] done = new bool[batch.Count];
                        TLog("batch " + batch.Count + " 条开始");

                        // 1) 配了 AI：整批让模型翻（一次请求 <=15 秒）
                        if (AiConfig.Configured && !aiBroken)
                        {
                            string[] en = new string[batch.Count];
                            for (int i = 0; i < batch.Count; i++) en[i] = batch[i].Description;
                            string[] zh = null;
                            try { zh = AiClient.TranslateBatch(en, 15000); }
                            catch { }
                            if (zh != null && zh.Length == batch.Count)
                            {
                                for (int i = 0; i < batch.Count; i++)
                                {
                                    if (string.IsNullOrEmpty(zh[i])) continue;
                                    string fixedZh = PostFix(zh[i]);
                                    Store(CacheKey(batch[i]), fixedZh);
                                    batch[i].DescZh = fixedZh;
                                    done[i] = true;
                                }
                            }
                            else aiBroken = true;
                        }

                        // 2) 未配置 AI / AI 失败：MyMemory 整批（4 条一次请求）
                        if (Array.IndexOf(done, false) >= 0)
                        {
                            List<ModInfo> rem = new List<ModInfo>();
                            for (int i = 0; i < batch.Count; i++) if (!done[i]) rem.Add(batch[i]);
                            string[] zh2 = null;
                            try { zh2 = MyMemoryBatch(rem); }
                            catch { }
                            TLog("mem " + (zh2 == null ? "null" : (zh2.Length + "/" + rem.Count)));
                            if (zh2 != null && zh2.Length == rem.Count)
                            {
                                for (int i = 0; i < rem.Count; i++)
                                {
                                    Store(CacheKey(rem[i]), zh2[i]);
                                    rem[i].DescZh = zh2[i];
                                    done[batch.IndexOf(rem[i])] = true;
                                }
                            }
                        }

                        // 3) 仍失败的逐条兜底（每条重试一次）
                        for (int i = 0; i < batch.Count; i++)
                        {
                            if (done[i]) continue;
                            string zh3 = "";
                            for (int attempt = 0; attempt < 2 && zh3.Length == 0; attempt++)
                            {
                                try { zh3 = Translate(CacheKey(batch[i]), batch[i].Description, batch[i].DisplayName); }
                                catch { }
                                if (zh3.Length == 0 && attempt == 0)
                                {
                                    try { System.Threading.Thread.Sleep(1200); } catch { }
                                }
                            }
                            if (zh3.Length > 0) batch[i].DescZh = zh3;
                            else TLog("fail " + batch[i].DisplayName);
                        }

                        if (onEach != null)
                        {
                            foreach (ModInfo m in batch)
                            {
                                try { onEach(m); } catch { }
                            }
                        }
                        try { System.Threading.Thread.Sleep(100); } catch { }
                    }
                });
            }
        }
    }

    /// <summary>MOD 列表：行绘制交给 ScrollListPanel 的滚动框架。</summary>
    class ModListPanel : ScrollListPanel
    {
        List<ModInfo> items = new List<ModInfo>();

        public ModListPanel()
        {
            RowHeight = 64;
        }

        public ModInfo SelectedItem
        {
            get { return Selected >= 0 && Selected < items.Count ? items[Selected] : null; }
        }

        public void SetItems(List<ModInfo> list, string keepFolder)
        {
            items = list != null ? list : new List<ModInfo>();
            Count = items.Count;
            Selected = -1;
            ResetScroll();
            Hover = -1;

            // 启停会改文件夹名（前面加点），比较时去掉前导点才能保持选中
            if (keepFolder != null)
            {
                string k = keepFolder.TrimStart('.');
                for (int i = 0; i < items.Count; i++)
                {
                    if (string.Equals(items[i].FolderName.TrimStart('.'), k, StringComparison.OrdinalIgnoreCase))
                    {
                        Selected = i;
                        break;
                    }
                }
            }
            // 没有"上一选中项"时默认选第一行：否则进来是一片灰按钮，用户以为功能坏了
            if (Selected < 0 && items.Count > 0) Selected = 0;
            ContentChanged();
        }

        protected override void DrawRow(Graphics g, Rectangle r, int index)
        {
            ModInfo m = items[index];
            bool sel = index == Selected;
            bool hov = index == Hover;
            // 行高会随 DPI 放大（64→96），行内所有偏移和文本框也必须同比放大，
            // 否则 150% 下三行字挤在一起、描述行被裁掉。
            float s = Ui.ScaleFactor;

            using (SolidBrush b = new SolidBrush(sel ? Ui.GoldSoft : (hov ? Ui.Mix(Ui.Card, Ui.CardHover, HoverFade) : Ui.Card)))
                g.FillRectangle(b, r);

            if (sel)
            {
                using (SolidBrush b = new SolidBrush(Ui.Primary))
                    g.FillRectangle(b, 0, r.Top + 10 * s, 3 * s, r.Height - 20 * s);
            }
            else if (hov)
            {
                using (SolidBrush b = new SolidBrush(Ui.Alpha(Ui.Primary, 70)))
                    g.FillRectangle(b, 0, r.Top + 10 * s, 3 * s, r.Height - 20 * s);
            }

            using (Pen pen = new Pen(Ui.Border, 1))
                g.DrawLine(pen, 14 * s, r.Bottom - 1, Width - 14 * s, r.Bottom - 1);

            int cy = r.Top + r.Height / 2;
            Color dot = m.Error.Length > 0 ? Ui.Danger : (m.Enabled ? Ui.Success : Ui.Faint);
            if (m.Enabled && m.Error.Length == 0)
            {
                using (SolidBrush b = new SolidBrush(Ui.Alpha(Ui.Success, 40)))
                    g.FillEllipse(b, 16 * s, cy - 8 * s, 16 * s, 16 * s);
            }
            using (SolidBrush b = new SolidBrush(dot))
                g.FillEllipse(b, 20 * s, cy - 4 * s, 8 * s, 8 * s);

            int tx = (int)(40 * s);
            int avail = Width - tx - (int)(130 * s) - (int)(14 * s);
            TextRenderer.DrawText(g, m.DisplayName, Ui.H2,
                new Rectangle(tx, r.Top + (int)(6 * s), avail, (int)(22 * s)),
                m.Enabled ? Ui.Text : Ui.Muted,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string meta;
            if (m.Error.Length > 0)
            {
                meta = "manifest 读取失败：" + m.Error;
            }
            else
            {
                string author = m.Author.Length > 0 ? m.Author : "未知作者";
                string ver = m.Version.Length > 0 ? m.Version : "?";
                meta = author + "   ·   v" + ver;
            }
            TextRenderer.DrawText(g, meta, Ui.Small,
                new Rectangle(tx, r.Top + (int)(27 * s), avail, (int)(18 * s)), Ui.Faint,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (m.DescriptionText.Length > 0)
            {
                TextRenderer.DrawText(g, m.DescriptionText, Ui.Small,
                    new Rectangle(tx, r.Top + (int)(45 * s), avail, (int)(16 * s)),
                    m.DescZh.Length > 0 ? Ui.Muted : Ui.Faint,
                    TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // 状态列:错误 > 可更新 > 启用态;"↑ 版本号"提示去 Nexus 下载新版
            string st;
            Color stc;
            if (m.Error.Length > 0) { st = "读取失败"; stc = Ui.Danger; }
            else if (m.UpdateLatest.Length > 0) { st = "↑ " + m.UpdateLatest; stc = Color.FromArgb(232, 160, 60); }
            else { st = m.Enabled ? "启用中" : "已禁用"; stc = m.Enabled ? Ui.Success : Ui.Faint; }
            TextRenderer.DrawText(g, st, Ui.Small,
                new Rectangle(Width - (int)(110 * s), r.Top, (int)(92 * s), r.Height), stc,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>
    /// MOD 管理页：和「转换存档」一样是主窗口内的整页切换，不是弹窗。
    /// 布局按 1280×632 的主内容区排。
    /// </summary>
    class ModsPage : PagePanel
    {
        string gameDir = "";
        string modsRoot = "";
        List<ModInfo> mods = new List<ModInfo>();

        ModListPanel list;
        Label lblPath, lblMeta, lblStatus, lblDesc;
        RoundButton btnToggle, btnUninstall, btnOpen, btnRefresh, btnCheckUpdate;
        bool checkingUpdates;

        public ModsPage()
        {
            Label title = new Label();
            title.Text = "MOD 管理";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Ui.Text;
            title.BackColor = Color.Transparent;
            title.AutoSize = false;
            title.SetBounds(24, 2, 420, 30);
            Controls.Add(title);

            lblPath = new Label();
            lblPath.ForeColor = Ui.Muted;
            lblPath.BackColor = Color.Transparent;
            lblPath.Font = Ui.Small;
            lblPath.AutoSize = false;
            lblPath.SetBounds(24, 40, 700, 20);
            Controls.Add(lblPath);

            lblMeta = new Label();
            lblMeta.ForeColor = Ui.Faint;
            lblMeta.BackColor = Color.Transparent;
            lblMeta.Font = Ui.Small;
            lblMeta.AutoSize = false;
            lblMeta.SetBounds(24, 62, 984, 20);
            Controls.Add(lblMeta);

            Panel line = new Panel();
            line.SetBounds(24, 86, 984, 1);
            line.BackColor = Ui.Border;
            Controls.Add(line);

            list = new ModListPanel();
            list.SetBounds(24, 94, 984, 404);
            list.SelectionChanged += delegate { UpdateButtons(); };
            list.ItemActivated += delegate { OnToggle(); };
            Controls.Add(list);

            lblDesc = new Label();
            lblDesc.ForeColor = Ui.Muted;
            lblDesc.BackColor = Color.Transparent;
            lblDesc.Font = Ui.Small;
            lblDesc.AutoSize = false;
            lblDesc.AutoEllipsis = true;
            lblDesc.SetBounds(24, 506, 984, 30);
            Controls.Add(lblDesc);

            btnToggle = MakeButton("禁用", 164, 546, 120, 42, false);
            btnToggle.Click += delegate { OnToggle(); };
            Controls.Add(btnToggle);

            btnUninstall = MakeButton("卸载", 294, 546, 90, 42, false);
            btnUninstall.Click += delegate { OnUninstall(); };
            Controls.Add(btnUninstall);

            btnOpen = MakeButton("打开 Mods 文件夹", 394, 546, 150, 42, false);
            btnOpen.Click += delegate { OnOpenMods(); };
            Controls.Add(btnOpen);

            btnRefresh = MakeButton("刷新", 554, 546, 80, 42, false);
            btnRefresh.Click += delegate { ReloadMods(); };
            Controls.Add(btnRefresh);

            btnCheckUpdate = MakeButton("检查更新", 664, 546, 120, 42, false);
            btnCheckUpdate.Click += delegate { OnCheckUpdates(); };
            Controls.Add(btnCheckUpdate);

            lblStatus = new Label();
            lblStatus.ForeColor = Ui.Faint;
            lblStatus.BackColor = Color.Transparent;
            lblStatus.Font = Ui.Small;
            lblStatus.AutoSize = false;
            lblStatus.SetBounds(24, 596, 984, 18);
            Controls.Add(lblStatus);

            SetStatus("打开后自动扫描 Mods 目录", Ui.Faint);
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

        public void ReloadMods()
        {
            gameDir = ModManager.DetectGameDir();
            if (gameDir.Length == 0 || !ModManager.IsGameDir(gameDir))
            {
                lblPath.Text = "未找到游戏目录";
                lblPath.ForeColor = Ui.Danger;
                lblMeta.Text = "请先到「设置」页指定游戏根目录（里面有 Stardew Valley.exe 的那个文件夹）";
                mods.Clear();
                list.SetItems(mods, null);
                SetStatus("等待指定游戏目录", Ui.Danger);
                UpdateButtons();
                return;
            }

            modsRoot = ModManager.ModsRoot(gameDir);
            lblPath.Text = modsRoot;
            lblPath.ForeColor = Ui.Muted;

            bool smapi = ModManager.HasSmapi(gameDir);
            lblMeta.Text = smapi
                ? "SMAPI 已安装   ·   禁用的 mod 不会加载，随时可恢复"
                : "未检测到 StardewModdingAPI.exe：没有 SMAPI，mod 不会生效";

            ModInfo prev = list.SelectedItem;
            string keep = prev != null ? prev.FolderName : null;

            mods = ModManager.Scan(modsRoot);

            // 先把缓存里的译文套上，打开就能看到中文；没缓存的交给后台翻译
            foreach (ModInfo m in mods)
            {
                if (m.Description.Length == 0) continue;
                if (!ModTranslator.NeedsTranslation(m.Description))
                {
                    m.DescZh = m.Description;
                    continue;
                }
                string zh = ModTranslator.Cached(ModTranslator.CacheKey(m));
                if (zh.Length > 0) m.DescZh = zh;
            }

            list.SetItems(mods, keep);

            int on = 0;
            foreach (ModInfo m in mods) if (m.Enabled && m.Error.Length == 0) on++;
            SetStatus("共 " + mods.Count + " 个 mod，启用 " + on + " 个"
                + (AiConfig.Configured ? "   ·   AI 已接入，简介走你的模型翻译" : ""), Ui.Faint);
            UpdateButtons();
            StartTranslate();
        }

        /// <summary>把还没中文的英文简介丢到后台翻译，逐个回填并刷新。</summary>
        void StartTranslate()
        {
            List<ModInfo> todo = new List<ModInfo>();
            foreach (ModInfo m in mods)
            {
                if (m.Error.Length > 0 || m.Description.Length == 0) continue;
                if (m.DescZh.Length == 0 && ModTranslator.NeedsTranslation(m.Description)) todo.Add(m);
            }
            if (todo.Count == 0) return;

            SetStatus("正在翻译 " + todo.Count + " 条英文简介…", Ui.Faint);

            ModTranslator.FillAsync(todo, delegate(ModInfo done)
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed) return;
                        list.Invalidate();
                        int n = 0;
                        foreach (ModInfo x in todo) if (x.DescZh.Length > 0) n++;
                        if (n >= todo.Count)
                            SetStatus("共 " + mods.Count + " 个 mod   ·   简介由 MyMemory 自动翻译", Ui.Faint);
                        else
                            SetStatus("正在翻译简介… " + n + " / " + todo.Count, Ui.Faint);
                    }));
                }
                catch { }
            });
        }

        ModInfo Selected()
        {
            return list.SelectedItem;
        }

        void UpdateButtons()
        {
            ModInfo m = Selected();
            bool has = m != null && m.Error.Length == 0;
            btnToggle.Enabled = has;
            btnUninstall.Enabled = has;
            // 未选中时别显示"启用"——名单里明明都是启用中的，会让人以为按钮坏了
            btnToggle.Text = (has && !m.Enabled) ? "启用" : "禁用";

            if (m == null) lblDesc.Text = "选中一个 mod 查看完整简介";
            else if (m.Error.Length > 0) lblDesc.Text = "manifest 读取失败：" + m.Error;
            else if (m.UpdateLatest.Length > 0) lblDesc.Text = "↑ 有更新：当前 " + m.Version + " → 最新 " + m.UpdateLatest
                + "。用 Vortex 更新，或去 Nexus 下载新版 zip 到「MOD 安装」页覆盖安装。";
            else if (m.Description.Length == 0) lblDesc.Text = "（这个 mod 的 manifest 没有写简介）";
            else if (m.DescZh.Length > 0) lblDesc.Text = m.DescZh;
            else if (ModTranslator.NeedsTranslation(m.Description)) lblDesc.Text = m.Description + "    （正在翻译…）";
            else lblDesc.Text = m.Description;
        }

        // ------------------------------------------------------ 更新检查

        void OnCheckUpdates()
        {
            if (checkingUpdates) return;
            checkingUpdates = true;
            btnCheckUpdate.Enabled = false;
            int withKeys = 0;
            foreach (ModInfo m in mods)
                if (m.Error.Length == 0 && m.UniqueId.Length > 0 && m.UpdateKeys.Count > 0) withKeys++;
            SetStatus(withKeys > 0
                ? "正在通过 SMAPI 官方接口检查 " + withKeys + " 个 mod 的更新…"
                : "正在通过 SMAPI 官方接口检查更新…", Ui.Faint);

            List<ModInfo> snapshot = mods;
            ModUpdateService.CheckAsync(snapshot, delegate(int updated, int total)
            {
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed) return;
                        checkingUpdates = false;
                        btnCheckUpdate.Enabled = true;
                        list.Invalidate();
                        UpdateButtons();
                        if (!ModUpdateService.LastOk)
                            SetStatus("检查失败：" + ModUpdateService.LastError
                                + "（断网或被安全软件拦截，详情见 exe 旁的 smapi.log）", Ui.Danger);
                        else if (total == 0)
                            SetStatus("没有可检查的 mod(manifest 缺少 UpdateKeys 字段,不影响使用)", Ui.Faint);
                        else if (updated == 0)
                            SetStatus("检查了 " + total + " 个 mod,全部是最新版", Ui.Success);
                        else
                            SetStatus(updated + " / " + total + " 个 mod 有更新,列表右侧显示 ↑ 新版本号", Ui.Success);
                    }));
                }
                catch { }
            });
        }

        void SetStatus(string text, Color color)
        {
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
        }

        // ------------------------------------------------------ 操作

        void OnToggle()
        {
            ModInfo m = Selected();
            if (m == null) return;
            if (m.Error.Length > 0)
            {
                SetStatus("这个 mod 的 manifest 读不出来，先手动检查：" + m.FolderPath, Ui.Danger);
                return;
            }
            try
            {
                string name = m.DisplayName;
                bool next = !m.Enabled;
                ModManager.SetEnabled(m, next);
                ReloadMods();
                SetStatus((next ? "已启用：" : "已禁用：") + name
                    + "   ·   文件夹已改名为 " + m.FolderName, Ui.Success);
            }
            catch (Exception ex)
            {
                // 改名失败最常见的原因：安全软件拦截写入、同名文件夹已存在
                if (Ui.OfferElevatedRestart(FindForm(), ex)) return;
                SetStatus("改名失败：" + ex.Message
                    + (Ui.IsAccessDenied(ex)
                        ? (Ui.IsElevated ? "（已是管理员仍被拦截：请把本程序加入安全软件信任区）"
                                         : "（被安全软件拦截，点对话框可用管理员重启）")
                        : "（关掉占用该文件夹的程序再试）"),
                    Ui.Danger);
            }
        }

        void OnUninstall()
        {
            ModInfo m = Selected();
            if (m == null) return;
            if (MessageBox.Show(
                "把「" + m.DisplayName + "」移到 Mods_已卸载 文件夹？\n\n不是彻底删除，随时能拖回来。",
                "卸载 mod", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            try
            {
                string dest = ModManager.Uninstall(m);
                ReloadMods();
                SetStatus("已移到：" + dest, Ui.Success);
            }
            catch (Exception ex)
            {
                if (Ui.OfferElevatedRestart(FindForm(), ex)) return;
                SetStatus("卸载失败：" + ex.Message
                    + (Ui.IsAccessDenied(ex)
                        ? (Ui.IsElevated ? "（已是管理员仍被拦截：请把本程序加入安全软件信任区）"
                                         : "（被安全软件拦截，点对话框可用管理员重启）")
                        : "（关掉占用该文件夹的程序再试）"),
                    Ui.Danger);
            }
        }

        void OnOpenMods()
        {
            try
            {
                if (modsRoot.Length > 0 && Directory.Exists(modsRoot))
                    Process.Start("explorer.exe", "\"" + modsRoot + "\"");
                else
                    SetStatus("Mods 文件夹还不存在，装一个 mod 后会自动创建", Ui.Danger);
            }
            catch (Exception ex)
            {
                SetStatus("打开失败：" + ex.Message, Ui.Danger);
            }
        }
    }

    /// <summary>
    /// 极简配置：键值对存在 exe 旁边，保持绿色免安装。
    /// aiKey 用 Windows DPAPI（当前用户）加密后存 "dpapi:base64"，避免明文泄露。
    /// 必须整体读写：以前 SaveGameDir 是直接覆盖整个文件，
    /// 再加入 AI 参数就会互相冲掉。
    /// </summary>
    static class Settings
    {
        const string SecretPrefix = "dpapi:";
        static readonly Dictionary<string, string> map =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static bool loaded;

        static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"); }
        }

        static bool IsSecret(string key)
        {
            return key.Equals("aiKey", StringComparison.OrdinalIgnoreCase);
        }

        static string ProtectSecret(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            if (value.StartsWith(SecretPrefix, StringComparison.Ordinal)) return value;
            try
            {
                byte[] raw = Encoding.UTF8.GetBytes(value);
                byte[] enc = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
                return SecretPrefix + Convert.ToBase64String(enc);
            }
            catch { return value; }
        }

        static string UnprotectSecret(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            if (!value.StartsWith(SecretPrefix, StringComparison.Ordinal)) return value;
            try
            {
                byte[] enc = Convert.FromBase64String(value.Substring(SecretPrefix.Length));
                byte[] raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(raw);
            }
            catch { return ""; }
        }

        static void SaveMap()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, string> kv in map)
                    sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    map[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
                // 旧版本把 aiKey 明文存在文件里：加载时自动迁移成 DPAPI 密文
                string key;
                if (map.TryGetValue("aiKey", out key) && !string.IsNullOrEmpty(key)
                    && !key.StartsWith(SecretPrefix, StringComparison.Ordinal))
                {
                    map["aiKey"] = ProtectSecret(key);
                    SaveMap();
                }
            }
            catch { }
        }

        public static string Get(string key, string fallback)
        {
            EnsureLoaded();
            string v;
            if (!map.TryGetValue(key, out v) || v.Length == 0) return fallback;
            return IsSecret(key) ? UnprotectSecret(v) : v;
        }

        public static void Set(string key, string value)
        {
            EnsureLoaded();
            string stored = value == null ? "" : value;
            if (IsSecret(key)) stored = ProtectSecret(stored);
            map[key] = stored;
            SaveMap();
        }

        // 兼容原有调用名
        public static string LoadGameDir() { return Get("gameDir", ""); }
        public static void SaveGameDir(string dir)
        {
            Set("gameDir", dir);
            ModManager.InvalidateDetectCache();
        }
    }

    /// <summary>精选列表里的一项。</summary>
    class FeaturedMod
    {
        public string Name = "";
        public string Author = "";
        public string Category = "";
        public string Desc = "";
        public string Url = "";
    }


}
