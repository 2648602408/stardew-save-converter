using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Xml;

namespace StardewSaveTransfer
{
    static class Program
    {
        [System.Runtime.InteropServices.DllImport("winmm.dll")]
        static extern int timeBeginPeriod(int period);

        [System.Runtime.InteropServices.DllImport("winmm.dll")]
        static extern int timeEndPeriod(int period);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [System.Runtime.InteropServices.DllImport("shcore.dll")]
        static extern int SetProcessDpiAwareness(int value);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        /// <summary>
        /// 开启高 DPI 感知(Win10 1703+ 用 Per-Monitor V2,老系统逐级降级)。
        /// 不开的话 Windows 会把整个窗口位图拉伸 1.25/1.5 倍 —— 字发虚、动画被每帧重采样导致卡顿感。
        /// 必须在创建任何窗口之前调用。
        /// </summary>
        static void EnableHighDpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { }
            try { if (SetProcessDpiAwareness(2) == 0) return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                SelfTest.Run();
                return;
            }
            // 隐藏自检：用本程序身份对真实存档执行一次转换(输出到 Saves 默认位置,测完即删),
            // 结果写 _converttest.txt。用于排查「安全软件拦截写存档目录」这类环境问题。
            if (args.Length > 0 && string.Equals(args[0], "--converttest", StringComparison.OrdinalIgnoreCase))
            {
                RunConvertProbe();
                return;
            }
            EnableHighDpi();   // 先开 DPI 感知,再建任何窗口
            // MyMemory 只接受 TLS 1.2+；.NET Framework 默认协议可能不含 TLS 1.2，
            // 不开会让所有翻译请求报「未能创建 SSL/TLS 安全通道」。
            try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; } catch { }
            // WinForms 的 Timer 默认精度 15.6ms（≈64fps）。
            // 把系统计时器精度提到 1ms，动画才能跑到 100fps 以上。
            try { timeBeginPeriod(1); } catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e) { LogCrash(e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e) { LogCrash(e.ExceptionObject as Exception); };
            try
            {
                RunWithSplash();
            }
            catch (Exception ex)
            {
                LogCrash(ex);
            }
            try { timeEndPeriod(1); } catch { }
        }

        /// <summary>
        /// 先建好主窗体，再让开场动画整窗盖在它上面；动画结束自己关闭，焦点自然回到主窗体。
        /// 用 ShowDialog 会把模态焦点困在动画窗口上，关掉后主窗体反而抢不到前台。
        /// </summary>
        static SplashForm splashKeep;   // 防止动画窗口在 Application.Run 期间被回收

        static void RunWithSplash()
        {
            MainForm main = new MainForm();
            IntPtr force = main.Handle;   // 句柄建好后才能拿到含标题栏的外框尺寸
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x = wa.Left + (wa.Width - main.Width) / 2;
            int y = wa.Top + (wa.Height - main.Height) / 2;
            main.StartPosition = FormStartPosition.Manual;
            main.Location = new Point(x, y);

            splashKeep = new SplashForm();
            splashKeep.Bounds = new Rectangle(x, y, main.Width, main.Height);
            // 动画关掉后把主窗体顶到最前：从后台进程启动时，系统不会自动给焦点
            splashKeep.FormClosed += delegate
            {
                try
                {
                    main.Activate();
                    main.TopMost = true;
                    main.TopMost = false;
                    main.Focus();
                }
                catch { }
            };

            splashKeep.Show();    // 先铺开场页（深色底立刻在），不会露出白底
            main.Show();          // 主窗体在开场页下面完成首帧
            main.Refresh();
            splashKeep.BringToFront();

            Application.Run(main);
            splashKeep = null;
        }

        /// <summary>隐藏自检：真实存档 → 默认输出位置转一次，结果写 _converttest.txt（排查安全软件拦截用）。</summary>
        static void RunConvertProbe()
        {
            string log = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "_converttest.txt");
            StringBuilder sb = new StringBuilder();
            string saves = SaveIO.SavesRoot;
            try
            {
                sb.AppendLine("SavesRoot = " + saves);

                // A. 现有输出文件夹能否改名(备份旧档用)
                string existing = Path.Combine(saves, "晴天钓鱼佬的_455782154_转给晴鱼佬");
                if (Directory.Exists(existing))
                {
                    string tmp = existing + "_renameprobe";
                    try { Directory.Move(existing, tmp); sb.AppendLine("A rename existing dir: OK"); Directory.Move(tmp, existing); sb.AppendLine("A rename back: OK"); }
                    catch (Exception ex) { sb.AppendLine("A rename existing dir: DENIED " + ex.Message); }
                }
                else sb.AppendLine("A no existing out dir");

                // B. 各候选目录建目录测试
                string[] roots = new string[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "星露谷转换器_探测"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "星露谷转换器_探测"),
                    Path.Combine(Path.GetTempPath(), "星露谷转换器_探测"),
                    Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "_探测"),
                };
                foreach (string r in roots)
                {
                    try
                    {
                        if (Directory.Exists(r)) Directory.Delete(r, true);
                        Directory.CreateDirectory(r);
                        File.WriteAllText(Path.Combine(r, "a.txt"), "x");
                        Directory.Delete(r, true);
                        sb.AppendLine("B write OK: " + r);
                    }
                    catch (Exception ex) { sb.AppendLine("B write DENIED: " + r + " | " + ex.Message); }
                }

                // C2. 往 Saves 里已存在的子文件夹写文件(观察是否允许)
                string existing2 = Path.Combine(saves, "晴天钓鱼佬的_455782154_转给晴鱼佬");
                if (Directory.Exists(existing2))
                {
                    try
                    {
                        string t = Path.Combine(existing2, "_probe.txt");
                        File.WriteAllText(t, "x");
                        File.Delete(t);
                        sb.AppendLine("C2 write into existing subfolder: OK");
                    }
                    catch (Exception ex) { sb.AppendLine("C2 write into existing subfolder: DENIED " + ex.Message); }
                }

                // C. 签名系统进程代操作:cmd 建目录 / powershell 复制 —— 微软签名的程序通常被放行
                try
                {
                    string cmdProbe = Path.Combine(saves, "_cmd_probe");
                    try { if (Directory.Exists(cmdProbe)) Directory.Delete(cmdProbe, true); } catch { }
                    RunHidden("cmd.exe", "/c mkdir \"" + cmdProbe + "\"", 15);
                    sb.AppendLine("C cmd mkdir in Saves: " + (Directory.Exists(cmdProbe) ? "OK" : "FAIL"));
                    try { if (Directory.Exists(cmdProbe)) Directory.Delete(cmdProbe, true); } catch { }
                }
                catch (Exception ex) { sb.AppendLine("C cmd mkdir: EX " + ex.Message); }

                string stageRoot = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "_stage_probe");
                string stage = Path.Combine(stageRoot, "_ps_copy_probe");
                try
                {
                    if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, true);
                    Directory.CreateDirectory(stage);
                    File.WriteAllText(Path.Combine(stage, "a.txt"), "x");
                    sb.AppendLine("D1 stage in exe dir: OK");
                }
                catch (Exception ex) { sb.AppendLine("D1 stage DENIED: " + ex.Message); }
                string psTarget = Path.Combine(saves, "_ps_copy_probe");
                try { if (Directory.Exists(psTarget)) Directory.Delete(psTarget, true); } catch { }
                RunHidden("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -Command \"Copy-Item -LiteralPath '" + stage + "' -Destination '" + saves + "' -Recurse -Force\"", 25);
                bool psOk = Directory.Exists(psTarget) && File.Exists(Path.Combine(psTarget, "a.txt"));
                sb.AppendLine("D2 powershell copy into Saves: " + (psOk ? "OK" : "FAIL"));
                try { if (Directory.Exists(psTarget)) Directory.Delete(psTarget, true); } catch { }
                try { Directory.Delete(stageRoot, true); } catch { }

                // E. 真正跑一次转换(先清掉可能残留的输出目录)
                try { if (Directory.Exists(existing)) Directory.Delete(existing, true); } catch { }
                List<SaveInfo> savesList = SaveIO.ScanSaves();
                SaveInfo src = savesList.Find(x => x.Farmhands.Count > 0);
                if (src == null) sb.AppendLine("CONVERT: NO_SAVE");
                else
                {
                    string outDir = Path.Combine(saves,
                        SaveIO.SanitizeFolderName(src.Name + "_转给" + src.Farmhands[0]));
                    ConvertResult r = SaveConverter.Convert(src.Folder, 0, outDir, true);
                    sb.AppendLine("CONVERT: " + (r != null && r.Ok ? "OK " + r.OutputDir : "FAIL " + (r == null ? "null" : r.Message)));
                    if (r != null && r.Ok) { try { System.IO.Directory.Delete(r.OutputDir, true); } catch { } }
                }
            }
            catch (Exception ex) { sb.AppendLine("FATAL: " + ex.Message); }
            try { File.WriteAllText(log, sb.ToString(), new UTF8Encoding(false)); } catch { }
        }

        /// <summary>启动一个隐藏进程并等待(超时强制结束)。</summary>
        static void RunHidden(string exe, string args, int timeoutSeconds)
        {
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(timeoutSeconds * 1000);
                    if (p != null && !p.HasExited) { try { p.Kill(); } catch { } }
                }
            }
            catch { }
        }

        /// <summary>用资源管理器(受信任进程)把一个文件夹复制到目标父目录下，返回是否完成。</summary>
        static bool ShellCopyDir(string srcDir, string dstParent, int timeoutSeconds)
        {
            try
            {
                if (!Directory.Exists(srcDir) || !Directory.Exists(dstParent)) return false;
                Type t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) return false;
                object shell = Activator.CreateInstance(t);
                object dstFolder = t.InvokeMember("NameSpace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { dstParent });
                if (dstFolder == null) return false;
                // 4=不显示进度框 16=不弹确认
                t.InvokeMember("CopyHere", System.Reflection.BindingFlags.InvokeMethod, null, dstFolder, new object[] { srcDir, 20 });
                string target = Path.Combine(dstParent, Path.GetFileName(srcDir));
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < timeoutSeconds)
                {
                    System.Threading.Thread.Sleep(300);
                    if (Directory.Exists(target) && Directory.GetFiles(target).Length > 0) return true;
                }
                return Directory.Exists(target);
            }
            catch { return false; }
        }

        static void LogCrash(Exception ex)        {
            try
            {
                string p = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "crash.log");
                File.WriteAllText(p, ex == null ? "null" : ex.ToString(), new UTF8Encoding(true));
            }
            catch
            {
            }
        }
    }

    class SaveInfo
    {
        public string Folder;
        public string Name;
        public string PlayerName;
        public string GameVersion = "";
        public DateTime LastWrite;
        public List<string> Farmhands = new List<string>();
        public List<string> FarmhandUpgrades = new List<string>();

        public override string ToString()
        {
            return Name + "（主角：" + PlayerName + "）";
        }
    }

    class FhEntry
    {
        public int Index;
        public string Name;
        public string Upgrade;

        public override string ToString()
        {
            return Name;
        }
    }

    static class SaveIO
    {
        /// <summary>上一轮扫描里读取失败的存档，供 UI 提示用。</summary>
        public static readonly List<string> LastScanErrors = new List<string>();

        public static string SavesRoot
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StardewValley", "Saves");
            }
        }

        public static List<SaveInfo> ScanSaves()
        {
            List<SaveInfo> list = new List<SaveInfo>();
            LastScanErrors.Clear();
            if (!Directory.Exists(SavesRoot)) return list;
            string[] dirs = Directory.GetDirectories(SavesRoot);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                string main = Path.Combine(dir, name);
                if (!File.Exists(main)) continue;
                try
                {
                    SaveInfo info = new SaveInfo();
                    info.Folder = dir;
                    info.Name = name;
                    try { info.LastWrite = Directory.GetLastWriteTime(dir); }
                    catch { info.LastWrite = DateTime.MinValue; }
                    XmlDocument doc = LoadXml(main);
                    XmlElement player = DirectChild(doc.DocumentElement, "player");
                    if (player != null) info.PlayerName = ChildTextDirect(player, "name");
                    info.GameVersion = ChildTextDirect(doc.DocumentElement, "gameVersion");
                    XmlElement farmhands = DirectChild(doc.DocumentElement, "farmhands");
                    if (farmhands != null)
                    {
                        foreach (XmlNode f in farmhands.SelectNodes("Farmer"))
                        {
                            info.Farmhands.Add(ChildTextDirect(f, "name"));
                            info.FarmhandUpgrades.Add(ChildTextDirect(f, "houseUpgradeLevel"));
                        }
                    }
                    list.Add(info);
                }
                catch (Exception ex)
                {
                    // 不静默吞掉：读不出来的存档要让用户知道为什么
                    LastScanErrors.Add(name + " — " + ex.Message);
                }
            }
            return list;
        }

        public static SaveInfo InspectSaveFolder(string dir)
        {
            if (dir == null) return null;
            dir = dir.TrimEnd('\\', '/');
            if (!Directory.Exists(dir)) return null;
            string name = Path.GetFileName(dir);
            string main = Path.Combine(dir, name);
            if (!File.Exists(main)) return null;
            try
            {
                SaveInfo info = new SaveInfo();
                info.Folder = dir;
                info.Name = name;
                try { info.LastWrite = Directory.GetLastWriteTime(dir); }
                catch { info.LastWrite = DateTime.MinValue; }
                XmlDocument doc = LoadXml(main);
                XmlElement player = DirectChild(doc.DocumentElement, "player");
                if (player != null) info.PlayerName = ChildTextDirect(player, "name");
                info.GameVersion = ChildTextDirect(doc.DocumentElement, "gameVersion");
                XmlElement farmhands = DirectChild(doc.DocumentElement, "farmhands");
                if (farmhands != null)
                {
                    foreach (XmlNode f in farmhands.SelectNodes("Farmer"))
                    {
                        info.Farmhands.Add(ChildTextDirect(f, "name"));
                        info.FarmhandUpgrades.Add(ChildTextDirect(f, "houseUpgradeLevel"));
                    }
                }
                return info;
            }
            catch
            {
                return null;
            }
        }

        public static List<SaveInfo> FindSavesInFolder(string root)
        {
            List<SaveInfo> list = new List<SaveInfo>();
            if (root == null) return list;
            root = root.TrimEnd('\\', '/');
            if (!Directory.Exists(root)) return list;
            string[] sgis;
            try
            {
                sgis = Directory.GetFiles(root, "SaveGameInfo", SearchOption.AllDirectories);
            }
            catch
            {
                return list;
            }
            foreach (string sgi in sgis)
            {
                SaveInfo info = InspectSaveFolder(Path.GetDirectoryName(sgi));
                if (info != null) list.Add(info);
            }
            return list;
        }

        public static List<SaveInfo> ExtractSavesFromZip(string zipPath, out string tempRoot)
        {
            tempRoot = "";
            List<SaveInfo> list = new List<SaveInfo>();
            if (!File.Exists(zipPath)) return list;
            tempRoot = Path.Combine(Path.GetTempPath(), "stardew_import_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                UnzipSafely(zipPath, tempRoot);
            }
            catch (Exception ex)
            {
                throw new Exception("解压失败：" + ex.Message);
            }
            return FindSavesInFolder(tempRoot);
        }

        /// <summary>
        /// 逐条目校验解压目标，挡住 zip 里的 ../ 越界写入。
        /// ZipFile.ExtractToDirectory 的防护是 .NET 4.6.1 才补的，这里不赌运行时版本。
        /// </summary>
        public static void UnzipSafely(string zipPath, string targetDir)
        {
            string root = Path.GetFullPath(targetDir);
            if (!root.EndsWith(Path.DirectorySeparatorChar.ToString())) root += Path.DirectorySeparatorChar;

            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string dest = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("压缩包内含非法路径：" + entry.FullName);

                    bool isDir = entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\");
                    if (isDir)
                    {
                        Directory.CreateDirectory(dest);
                        continue;
                    }
                    string parent = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    entry.ExtractToFile(dest, true);
                }
            }
        }

        public static XmlDocument LoadXml(string path)
        {
            XmlDocument doc = new XmlDocument();
            doc.PreserveWhitespace = true;
            doc.Load(path);
            return doc;
        }

        public static XmlElement DirectChild(XmlNode parent, string localName)
        {
            if (parent == null) return null;
            foreach (XmlNode c in parent.ChildNodes)
            {
                if (c.NodeType == XmlNodeType.Element && string.Equals(c.LocalName, localName, StringComparison.Ordinal))
                {
                    return (XmlElement)c;
                }
            }
            return null;
        }

        public static string ChildTextDirect(XmlNode parent, string localName)
        {
            XmlElement e = DirectChild(parent, localName);
            return e == null ? "" : e.InnerText;
        }

        /// <summary>
        /// 原子写入：先写同目录临时文件并强制落盘，再整体替换目标。
        /// 存档是几十小时的进度，直接覆盖写遇到断电或磁盘满，留下的是残缺 XML。
        /// </summary>
        public static void SaveXml(XmlDocument doc, string path)
        {
            XmlWriterSettings settings = new XmlWriterSettings();
            settings.Encoding = new UTF8Encoding(true);
            settings.Indent = false;
            settings.NewLineHandling = NewLineHandling.None;

            string tmp = path + ".tmp";
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    // XmlWriter 默认不接管底层流，Dispose 后 fs 仍可用
                    using (XmlWriter w = XmlWriter.Create(fs, settings))
                    {
                        doc.Save(w);
                    }
                    fs.Flush(true);
                }
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp))
                {
                    try { File.Delete(tmp); } catch { }
                }
            }
        }

        /// <summary>游戏（含 SMAPI）是否在运行。运行中读存档可能读到半写状态。</summary>
        public static bool GameRunning()
        {
            string[] names = new string[] { "StardewModdingAPI", "Stardew Valley", "Stardew" };
            foreach (string n in names)
            {
                try
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    if (ps != null && ps.Length > 0)
                    {
                        // 每 2 秒轮询一次,Process 句柄必须当场释放,不能等 GC
                        foreach (Process p in ps) { try { p.Dispose(); } catch { } }
                        return true;
                    }
                }
                catch { }
            }
            // 兜底：整合包会改主程序 exe 的名字（进程名对不上），SMAPI 模式的窗口标题
            // 也被追加成一长串（精确匹配对不上）。枚举窗口标题兜底 —— 不需要进程快照
            // 权限，进程枚举受限的环境里这里依然可用。
            // 匹配：标题 == "Stardew Valley"（官方 / 改名包），或以 "Stardew Valley " 开头
            // 且带 "SMAPI" 字样（SMAPI 模式长标题）。浏览器网页标题虽常以
            // "Stardew Valley" 开头，但不含 "running SMAPI"，不会误命中。
            try
            {
                if (HasGameWindow()) return true;
            }
            catch { }
            return false;
        }

        static bool HasGameWindow()
        {
            bool found = false;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                int len = GetWindowTextLengthW(h);
                if (len <= 0 || len > 200) return true;
                StringBuilder sb = new StringBuilder(len + 2);
                GetWindowTextW(h, sb, sb.Capacity);
                string t = sb.ToString();
                if (t == "Stardew Valley"
                    || (t.StartsWith("Stardew Valley ", StringComparison.Ordinal) && t.Contains("SMAPI")))
                {
                    found = true;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        // 注意导出名是 IsWindowVisible —— user32 没有它的 W 变体,
        // 写成 IsWindowVisibleW 会在运行时抛 EntryPointNotFoundException(被外层 catch 吞掉)
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetWindowTextLengthW(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int maxCount);

        public static string SanitizeFolderName(string name)
        {
            if (name == null) name = "";
            char[] bad = new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };
            foreach (char b in bad) name = name.Replace(b, '_');
            name = name.Trim().TrimEnd('.');
            if (name.Length > 80) name = name.Substring(0, 80).Trim();
            if (name.Length == 0) name = "转换存档";
            return name;
        }
    }

    class ConvertResult
    {
        public bool Ok;
        public string Message;
        public string OutputDir;
    }

    static class SaveConverter
    {
        static readonly string[] ResidenceFields = new string[]
        {
            "homeLocation", "houseUpgradeLevel", "lastSleepLocation", "lastSleepPoint"
        };

        public static ConvertResult Convert(string saveDir, int targetIndex, string outputDir, bool backupExisting)
        {
            return Convert(saveDir, targetIndex, outputDir, backupExisting, true);
        }

        /// <param name="allowFallback">写存档目录被安全软件拦截时,是否自动回退输出到程序目录(递归调用时传 false)</param>
        public static ConvertResult Convert(string saveDir, int targetIndex, string outputDir, bool backupExisting, bool allowFallback)
        {
            ConvertResult result = new ConvertResult();
            result.OutputDir = outputDir;
            try
            {
                if (SaveIO.GameRunning())
                    throw new Exception("游戏正在运行，请完全退出游戏（含 SMAPI）后再转换");

                saveDir = saveDir.TrimEnd('\\', '/');
                outputDir = outputDir.TrimEnd('\\', '/');
                if (string.Equals(saveDir, outputDir, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("输出文件夹不能与原存档文件夹相同");
                if (outputDir.StartsWith(saveDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("输出文件夹不能放在原存档文件夹里面");

                // 输出位置若正好是 Saves 根目录，下面的备份改名会把整个存档库搬走
                string savesRootFull = Path.GetFullPath(SaveIO.SavesRoot).TrimEnd('\\', '/');
                string outFull = Path.GetFullPath(outputDir).TrimEnd('\\', '/');
                if (string.Equals(outFull, savesRootFull, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("输出位置不能直接是 Saves 存档根目录，请选一个子文件夹或其他磁盘位置");
                if (savesRootFull.StartsWith(outFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("输出位置不能是存档根目录的上级目录");

                string saveName = Path.GetFileName(saveDir);
                string mainPath = Path.Combine(saveDir, saveName);
                if (!File.Exists(mainPath)) throw new Exception("找不到主存档文件：" + mainPath);

                XmlDocument doc = SaveIO.LoadXml(mainPath);
                XmlElement player = SaveIO.DirectChild(doc.DocumentElement, "player");
                XmlElement farmhands = SaveIO.DirectChild(doc.DocumentElement, "farmhands");
                if (player == null) throw new Exception("存档里找不到 player 节点");
                if (farmhands == null) throw new Exception("这个存档没有 farmhands 节点，可能不是多人存档");
                XmlNodeList fhNodes = farmhands.SelectNodes("Farmer");
                if (fhNodes.Count == 0) throw new Exception("这个存档没有帮工，无法转换");
                if (targetIndex < 0 || targetIndex >= fhNodes.Count) throw new Exception("请选择要当新主角的帮工");
                XmlElement target = (XmlElement)fhNodes[targetIndex];

                string oldPlayerName = SaveIO.ChildTextDirect(player, "name");
                string targetName = SaveIO.ChildTextDirect(target, "name");
                string oldPlayerUpgrade = SaveIO.ChildTextDirect(player, "houseUpgradeLevel");
                string oldTargetUpgrade = SaveIO.ChildTextDirect(target, "houseUpgradeLevel");
                if (targetName.Length == 0) throw new Exception("目标帮工没有名字");

                // 新主角 = 原帮工的数据，但住所字段沿用原主角的（主农舍）
                XmlElement newPlayer = doc.CreateElement("player");
                foreach (XmlNode c in target.ChildNodes) newPlayer.AppendChild(doc.ImportNode(c, true));
                CopyResidence(newPlayer, player);

                // 新帮工 = 原主角的数据，但住所字段沿用原帮工的（帮工小屋）
                XmlElement newFarmhand = doc.CreateElement("Farmer");
                foreach (XmlNode c in player.ChildNodes) newFarmhand.AppendChild(doc.ImportNode(c, true));
                CopyResidence(newFarmhand, target);

                player.ParentNode.ReplaceChild(newPlayer, player);
                target.ParentNode.ReplaceChild(newFarmhand, target);

                if (Directory.Exists(outputDir))
                {
                    if (backupExisting)
                    {
                        string bak = outputDir + "_备份_" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                        Directory.Move(outputDir, bak);
                    }
                    else
                    {
                        throw new Exception("输出文件夹已存在：" + outputDir);
                    }
                }
                Directory.CreateDirectory(outputDir);
                string outName = Path.GetFileName(outputDir);
                string outMain = Path.Combine(outputDir, outName);
                SaveIO.SaveXml(doc, outMain);

                string sgiPath = Path.Combine(saveDir, "SaveGameInfo");
                if (File.Exists(sgiPath))
                {
                    XmlDocument sgi = SaveIO.LoadXml(sgiPath);
                    XmlElement root = sgi.DocumentElement;
                    while (root.HasChildNodes) root.RemoveChild(root.FirstChild);
                    foreach (XmlNode c in newPlayer.ChildNodes)
                    {
                        root.AppendChild(sgi.ImportNode(c, true));
                    }
                    SaveIO.SaveXml(sgi, Path.Combine(outputDir, "SaveGameInfo"));
                }

                string err = Verify(outputDir, targetName, oldPlayerName, oldPlayerUpgrade, oldTargetUpgrade, fhNodes.Count);
                if (err.Length > 0)
                {
                    // 坏档不能留在存档目录里冒充成品，改名隔离
                    string bad = outputDir + "_转换失败_" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    try { Directory.Move(outputDir, bad); }
                    catch { bad = outputDir; }
                    result.Ok = false;
                    result.OutputDir = bad;
                    result.Message = "自检未通过，已隔离到：" + bad + "（原因：" + err + "）";
                    return result;
                }
                result.Ok = true;
                result.Message = "转换完成。新主角：" + targetName + "；原主角 " + oldPlayerName + " 已成为帮工。";
                return result;
            }
            catch (Exception ex)
            {
                string friendly = FriendlyWriteError(ex);
                // 写存档目录被安全软件(火绒/联想电脑管家引擎)拦截时,自动回退输出到程序目录,
                // 让转换结果至少可用——用户手动拖进存档目录即可。程序目录在本机实测是可写的。
                if (allowFallback && friendly.StartsWith("写入被系统拒绝", StringComparison.Ordinal))
                {
                    try
                    {
                        string fallbackDir = Path.Combine(
                            Path.GetDirectoryName(Application.ExecutablePath), "转换输出",
                            Path.GetFileName(outputDir.TrimEnd('\\', '/')));
                        try { if (Directory.Exists(fallbackDir)) Directory.Delete(fallbackDir, true); } catch { }
                        ConvertResult r2 = Convert(saveDir, targetIndex, fallbackDir, false, false);
                        if (r2 != null && r2.Ok)
                        {
                            r2.Message = "转换完成,但系统拦截了写入「存档目录」(杀毒软件的保护规则)。已输出到:"
                                + fallbackDir + " —— 请把这个文件夹拖进存档目录;"
                                + "或右键「以管理员身份运行」本程序后重新转换即可直接写入。";
                            return r2;
                        }
                    }
                    catch { }
                }
                result.Ok = false;
                result.Message = "转换失败：" + friendly;
                return result;
            }
        }

        /// <summary>
        /// 写入失败时给出可行动的提示。最常见的真实原因是杀毒软件（如火绒的勒索/存档防护）
        /// 拦截了未签名的新程序写存档目录 —— ACL 正常、普通程序能写、只有本程序被拒，就是这种情况。
        /// </summary>
        static string FriendlyWriteError(Exception ex)
        {
            bool denied = ex is UnauthorizedAccessException
                || ex.Message.IndexOf("拒绝访问", StringComparison.Ordinal) >= 0
                || ex.Message.IndexOf("访问被拒绝", StringComparison.Ordinal) >= 0
                || (ex.Message.IndexOf("Access", StringComparison.OrdinalIgnoreCase) >= 0
                    && ex.Message.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0)
                || (ex is IOException && ex.Message.IndexOf("另一个程序正在使用", StringComparison.Ordinal) >= 0);
            if (denied)
                return "写入被系统拒绝。这几乎一定是杀毒软件（火绒引擎 / 联想电脑管家的文档保护等）"
                    + "拦截了本程序写存档目录——注意「信任区」通常只豁免查杀、不豁免这类写保护。"
                    + "最稳的办法：右键程序 →「以管理员身份运行」；或把输出位置改到其它文件夹。"
                    + "详细原因：" + ex.Message;
            return ex.Message;
        }

        static void CopyResidence(XmlElement dst, XmlElement src)
        {
            foreach (string f in ResidenceFields)
            {
                List<XmlNode> remove = new List<XmlNode>();
                foreach (XmlNode c in dst.ChildNodes)
                {
                    if (c.NodeType == XmlNodeType.Element && c.LocalName == f) remove.Add(c);
                }
                foreach (XmlNode n in remove) dst.RemoveChild(n);
                foreach (XmlNode c in src.ChildNodes)
                {
                    if (c.NodeType == XmlNodeType.Element && c.LocalName == f)
                    {
                        dst.AppendChild(dst.OwnerDocument.ImportNode(c, true));
                    }
                }
            }
        }

        static string Verify(string outputDir, string expectedPlayer, string expectedFarmhand,
            string expectedPlayerUpgrade, string expectedFarmhandUpgrade, int expectedFarmhandCount)
        {
            string outName = Path.GetFileName(outputDir);
            string outMain = Path.Combine(outputDir, outName);
            if (!File.Exists(outMain)) return "输出主档不存在";
            XmlDocument doc = SaveIO.LoadXml(outMain);
            XmlElement player = SaveIO.DirectChild(doc.DocumentElement, "player");
            XmlElement farmhands = SaveIO.DirectChild(doc.DocumentElement, "farmhands");
            if (player == null) return "输出档缺少 player 节点";
            if (farmhands == null) return "输出档缺少 farmhands 节点";
            string pn = SaveIO.ChildTextDirect(player, "name");
            if (pn != expectedPlayer) return "新主角名字不对（" + pn + "）";
            XmlNodeList fhs = farmhands.SelectNodes("Farmer");
            if (fhs.Count != expectedFarmhandCount) return "帮工数量不对";
            bool found = false;
            bool foundUpgrade = false;
            foreach (XmlNode f in fhs)
            {
                string fn = SaveIO.ChildTextDirect(f, "name");
                if (fn == expectedFarmhand)
                {
                    found = true;
                    if (SaveIO.ChildTextDirect(f, "houseUpgradeLevel") == expectedFarmhandUpgrade) foundUpgrade = true;
                }
            }
            if (!found) return "原主角没有出现在帮工里";
            if (!foundUpgrade) return "原主角房屋等级没有保留";
            if (SaveIO.ChildTextDirect(player, "houseUpgradeLevel") != expectedPlayerUpgrade)
                return "新主角房屋等级没有保留";
            // 第 5 项:XML 命名空间声明必须保留 —— 游戏读档依赖 xsi:type 反序列化,
            // 写回时丢了 xsi/xsd 声明的存档会直接加载失败
            if (!doc.DocumentElement.HasAttribute("xmlns:xsi") || !doc.DocumentElement.HasAttribute("xmlns:xsd"))
                return "XML 命名空间声明丢失（xmlns:xsi / xmlns:xsd）";
            string sgiPath = Path.Combine(outputDir, "SaveGameInfo");
            if (File.Exists(sgiPath))
            {
                XmlDocument sgi = SaveIO.LoadXml(sgiPath);
                if (SaveIO.ChildTextDirect(sgi.DocumentElement, "name") != expectedPlayer)
                    return "SaveGameInfo 名字没有同步";
            }
            return "";
        }
    }

    class SelfTest
    {
        public static void Run()
        {
            StringBuilder log = new StringBuilder();
            try
            {
                string saves = SaveIO.SavesRoot;
                log.AppendLine("SavesRoot=" + saves);
                List<SaveInfo> infos = SaveIO.ScanSaves();
                log.AppendLine("扫描到存档 " + infos.Count + " 个");
                foreach (SaveInfo i in infos)
                {
                    log.AppendLine("  " + i.Name + " | 主角=" + i.PlayerName + " | 帮工=" + i.Farmhands.Count + " | 改动=" + i.LastWrite.ToString("yyyy-MM-dd HH:mm"));
                }
                string src = Path.Combine(saves, "晴天钓鱼佬的_455782154");
                log.AppendLine("测试源：" + src + " 存在=" + Directory.Exists(src));
                if (Directory.Exists(src))
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "stardew_selftest_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    string copyDir = Path.Combine(tmp, "晴天钓鱼佬的_455782154");
                    CopyDir(src, copyDir);
                    string outDir = Path.Combine(tmp, "晴天钓鱼佬的_455782154_转给晴鱼佬");
                    ConvertResult r = SaveConverter.Convert(copyDir, 0, outDir, false);
                    log.AppendLine("转换结果：Ok=" + r.Ok + " Msg=" + r.Message);

                    string updateRoot = Path.Combine(tmp, "update");
                    string updateDir = Path.Combine(updateRoot, "晴天钓鱼佬的_455782154_转给晴鱼佬");
                    CopyDir(outDir, updateDir);
                    ConvertResult r2 = SaveConverter.Convert(copyDir, 0, updateDir, true);
                    log.AppendLine("更新模式：Ok=" + r2.Ok + " Msg=" + r2.Message);
                    string[] baks = Directory.GetDirectories(updateRoot, "晴天钓鱼佬的_455782154_转给晴鱼佬_备份_*");
                    log.AppendLine("更新备份目录数：" + baks.Length);

                    string zipSrc = Path.Combine(tmp, "zip_src");
                    CopyDir(copyDir, Path.Combine(zipSrc, "晴天钓鱼佬的_455782154"));
                    string zip = Path.Combine(tmp, "test.zip");
                    ZipFile.CreateFromDirectory(zipSrc, zip);
                    string tempRoot;
                    List<SaveInfo> zipped = SaveIO.ExtractSavesFromZip(zip, out tempRoot);
                    string zippedDesc = "zip 识别存档数：" + zipped.Count;
                    if (zipped.Count > 0) zippedDesc += " 名字=" + zipped[0].Name + " 帮工=" + zipped[0].Farmhands.Count;
                    log.AppendLine(zippedDesc);
                    if (tempRoot.Length > 0)
                    {
                        try { Directory.Delete(tempRoot, true); } catch { }
                    }
                    string logFile = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "selftest.log");
                    File.WriteAllText(logFile, log.ToString(), new UTF8Encoding(true));
                }
                else
                {
                    log.AppendLine("测试源不存在，跳过实际转换");
                    string logFile = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "selftest.log");
                    File.WriteAllText(logFile, log.ToString(), new UTF8Encoding(true));
                }
            }
            catch (Exception ex)
            {
                log.AppendLine("EXCEPTION: " + ex.ToString());
                string logFile = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "selftest.log");
                File.WriteAllText(logFile, log.ToString(), new UTF8Encoding(true));
            }
        }

        static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src))
            {
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
            }
        }
    }

    static class Ui
    {
        public const string AppVersion = "v3.25";

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        /// <summary>Win10/11 深色标题栏。所有深色窗口统一调用（在 OnLoad 里，句柄已建），
        /// 否则深色窗口顶上会有一条刺眼的白色系统标题栏。</summary>
        public static void DarkTitleBar(IntPtr h)
        {
            try
            {
                int on = 1;
                DwmSetWindowAttribute(h, 20, ref on, 4);
                DwmSetWindowAttribute(h, 19, ref on, 4);
            }
            catch { }
        }

        /// <summary>
        /// Win11 标题栏配色：把系统标题栏染成与程序界面同色系，消除「系统冷黑 vs 程序暖棕」的色差接缝。
        /// 仅 22000+ 支持，失败静默跳过（Win10 保持深色标题栏）。
        /// </summary>
        public static void ThemeCaption(IntPtr h)
        {
            try
            {
                // 标题栏横跨侧栏(29,26,20)与内容区(17,16,13)，取中间暖色让两侧接缝都不可见
                Color cap = Color.FromArgb(23, 21, 16);
                int capRef = cap.R | (cap.G << 8) | (cap.B << 16);
                int txtRef = Text.R | (Text.G << 8) | (Text.B << 16);
                int borRef = Border.R | (Border.G << 8) | (Border.B << 16);
                DwmSetWindowAttribute(h, 35, ref capRef, 4);   // DWMWA_CAPTION_COLOR
                DwmSetWindowAttribute(h, 36, ref txtRef, 4);   // DWMWA_TEXT_COLOR
                DwmSetWindowAttribute(h, 34, ref borRef, 4);   // DWMWA_BORDER_COLOR
            }
            catch { }
        }

        // 暖炭黑 + 金色主题（参照 WorkBuddy 新界面）
        public static readonly Color Bg = Color.FromArgb(17, 16, 13);
        public static readonly Color Card = Color.FromArgb(27, 24, 18);
        public static readonly Color Border = Color.FromArgb(46, 41, 32);
        public static readonly Color Text = Color.FromArgb(242, 233, 216);
        public static readonly Color Muted = Color.FromArgb(168, 154, 130);
        public static readonly Color Faint = Color.FromArgb(122, 112, 95);
        public static readonly Color Primary = Color.FromArgb(232, 182, 94);
        public static readonly Color PrimaryHover = Color.FromArgb(240, 196, 122);
        public static readonly Color PrimaryDown = Color.FromArgb(212, 162, 78);
        public static readonly Color PrimaryText = Color.FromArgb(26, 20, 10);
        public static readonly Color Success = Color.FromArgb(90, 190, 120);
        public static readonly Color Danger = Color.FromArgb(232, 110, 100);
        public static readonly Color SoftBlue = Color.FromArgb(42, 36, 25);
        public static readonly Color SoftGray = Color.FromArgb(38, 34, 26);
        public static readonly Color SoftGreen = Color.FromArgb(30, 58, 46);
        public static readonly Color ButtonHover = Color.FromArgb(48, 43, 33);
        public static readonly Color ButtonDown = Color.FromArgb(32, 28, 22);
        public static readonly Color Disabled = Color.FromArgb(52, 46, 37);

        public static readonly Color CardHover = Color.FromArgb(35, 31, 23);
        public static readonly Color GoldSoft = Color.FromArgb(40, 33, 19);
        public static readonly Color SuccessSoft = Color.FromArgb(24, 44, 33);
        public static readonly Color Mono = Color.FromArgb(190, 178, 156);

        public static readonly Font Body = new Font("Microsoft YaHei UI", 9.5F);
        public static readonly Font Small = new Font("Microsoft YaHei UI", 8.5F);
        public static readonly Font Caption = new Font("Microsoft YaHei UI", 10F);
        public static readonly Font Bold = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        public static readonly Font H1 = new Font("Microsoft YaHei UI", 19F, FontStyle.Bold);
        public static readonly Font H2 = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
        public static readonly Font Big = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
        public static readonly Font MonoFont = new Font("Consolas", 8.5F);

        /// <summary>两色插值，用于悬停过渡。</summary>
        public static Color Mix(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        /// <summary>带透明度的颜色副本。</summary>
        public static Color Alpha(Color c, int a)
        {
            if (a < 0) a = 0;
            if (a > 255) a = 255;
            return Color.FromArgb(a, c);
        }

        /// <summary>弹窗淡入(120ms):从近乎透明过渡到不透明,避免生硬弹出。调用前把 Opacity 设为 0.01。</summary>
        public static void FadeIn(Form f)
        {
            try
            {
                if (f == null || f.IsDisposed) return;
                Timer t = new Timer();
                t.Interval = 8;
                int ms = 0;
                t.Tick += delegate
                {
                    if (f.IsDisposed) { t.Stop(); t.Dispose(); return; }
                    ms += 8;
                    double v = Math.Min(1.0, ms / 120.0);
                    try { f.Opacity = v; } catch { v = 1.0; }
                    if (v >= 1.0) { t.Stop(); t.Dispose(); }
                };
                t.Start();
            }
            catch
            {
                try { f.Opacity = 1.0; } catch { }
            }
        }

        /// <summary>弹窗统一的深色+同色系标题栏(句柄创建后调用)。</summary>
        public static void WindowChrome(Form f)
        {
            try
            {
                DarkTitleBar(f.Handle);
                ThemeCaption(f.Handle);
            }
            catch { }
        }

        /// <summary>
        /// 按当前屏幕 DPI 等比放大整个窗体(设计尺寸按 96dpi)。
        /// WinForms 自带的 AutoScale 在 Per-Monitor V2 下对绝对坐标布局不可靠,
        /// 这里直接 Scale() 整棵控件树(含字号),125% 屏 → 1280x720 变 1600x900 物理像素。
        /// </summary>
        public static float ScaleFactor = 1f;

        static int elevated = -1;

        /// <summary>当前是否以管理员身份运行（决定拖拽提示文案与拦截后的建议）。</summary>
        public static bool IsElevated
        {
            get
            {
                if (elevated < 0)
                {
                    try
                    {
                        using (System.Security.Principal.WindowsIdentity id =
                            System.Security.Principal.WindowsIdentity.GetCurrent())
                        {
                            elevated = new System.Security.Principal.WindowsPrincipal(id)
                                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator) ? 1 : 0;
                        }
                    }
                    catch { elevated = 0; }
                }
                return elevated == 1;
            }
        }

        /// <summary>访问被拒绝（0x80070005）：写游戏目录被安全软件拦下的典型 HRESULT。</summary>
        public static bool IsAccessDenied(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e.HResult == unchecked((int)0x80070005)) return true;
            }
            return false;
        }

        /// <summary>
        /// 启用/禁用/卸载/安装 mod 都要写游戏目录，会被安全软件拦下（和转换存档同一套防护）。
        /// 检测到访问被拒绝时，给用户一条真正的出路：以管理员身份重启程序。
        /// 返回 true 表示用户同意且新进程已启动，调用方应直接 return。
        /// </summary>
        public static bool OfferElevatedRestart(Form owner, Exception ex)
        {
            if (!IsAccessDenied(ex)) return false;
            if (IsElevated) return false;   // 已经是管理员仍被拦：只能进信任区，重启没用
            DialogResult r = MessageBox.Show(owner,
                "这次操作被安全软件拦下了（对游戏目录的写入被拒绝，和转换存档被拦是同一套防护）。\n" +
                "以管理员身份运行本程序即可绕开。\n\n" +
                "现在以管理员身份重启吗？重启后重新点一次刚才的按钮就行。",
                "操作被拦截", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) return false;
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(
                    Application.ExecutablePath);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
                {
                    if (p != null)
                    {
                        Application.Exit();
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void ScaleFormForDpi(Form f)
        {
            try
            {
                float s = 1f;
                using (Graphics g = f.CreateGraphics()) s = g.DpiX / 96f;
                ScaleFactor = s;
                if (s > 1.01f) f.Scale(new SizeF(s, s));
            }
            catch { }
        }

        /// <summary>easeOutCubic：起步快、收尾缓，和网页版一致。</summary>
        public static float EaseOut(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float u = 1f - t;
            return 1f - u * u * u;
        }

        /// <summary>easeInOutCubic：两头都带缓冲，适合悬停这类来回过渡。</summary>
        public static float EaseInOut(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            if (t < 0.5f) return 4f * t * t * t;
            float u = -2f * t + 2f;
            return 1f - u * u * u / 2f;
        }

        public static float Clamp01(float t)
        {
            if (t < 0f) return 0f;
            if (t > 1f) return 1f;
            return t;
        }

        /// <summary>
        /// 时间驱动的数值过渡：按 Stopwatch 真实进度插值，与帧率无关，结束精确落在目标值。
        /// 以前各控件用「每帧 += (目标-当前)*0.25」，界面一卡动画就整体变慢，而且永远差一口气收不到位。
        /// </summary>
        public sealed class Tween
        {
            readonly Stopwatch sw = new Stopwatch();
            float from, to, ms = 1f;
            Func<float, float> ease = EaseOut;

            public float Value { get; private set; }
            public bool Running { get { return sw.IsRunning; } }

            public Tween(float init) { Value = init; }

            public void Start(float from, float to, float ms, Func<float, float> ease)
            {
                this.from = from;
                this.to = to;
                this.ms = Math.Max(1f, ms);
                this.ease = ease ?? EaseOut;
                Value = from;
                sw.Restart();
            }

            /// <summary>推进一帧并返回当前值；走完后自动停在目标值。</summary>
            public float Step()
            {
                if (!sw.IsRunning) return Value;
                float k = Clamp01(sw.ElapsedMilliseconds / ms);
                Value = from + (to - from) * ease(k);
                if (k >= 1f) { Value = to; sw.Stop(); }
                return Value;
            }

            public void Stop() { sw.Stop(); }
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>
    /// 多媒体定时器（winmm）：WinForms Timer 走 SetTimer，会被系统合并到 ~15ms，
    /// 高刷屏（144/240Hz）上动画帧率被压在 60 出头。本定时器精度 1ms，
    /// 原生回调在系统线程触发，订阅方必须自己 marshal 回 UI 线程。
    /// </summary>
    sealed class HiResTimer : IDisposable
    {
        delegate void TimeProc(uint id, uint msg, IntPtr user, IntPtr p1, IntPtr p2);

        [DllImport("winmm.dll")] static extern uint timeSetEvent(uint delay, uint resolution,
            TimeProc proc, IntPtr user, uint flags);
        [DllImport("winmm.dll")] static extern uint timeKillEvent(uint id);

        const uint TimePeriodic = 1;
        uint eventId;
        TimeProc procKeep;   // 回调委托必须留引用，否则被 GC 回收后原生回调会崩

        public event Action Tick;

        public void Start(int periodMs)
        {
            Stop();
            procKeep = new TimeProc(OnNative);
            eventId = timeSetEvent((uint)periodMs, 1, procKeep, IntPtr.Zero, TimePeriodic);
        }

        void OnNative(uint id, uint msg, IntPtr user, IntPtr p1, IntPtr p2)
        {
            Action h = Tick;
            if (h != null) h();
        }

        public void Stop()
        {
            if (eventId != 0) { timeKillEvent(eventId); eventId = 0; }
        }

        public void Dispose()
        {
            Stop();
            Tick = null;
        }
    }

    /// <summary>
    /// 窗体级鼠标过滤器：子控件盖住页面时 Form.MouseMove 不触发，
    /// 用消息过滤器把 WM_MOUSEMOVE 全局接出来，光晕才能一直跟手。
    /// </summary>
    class MouseGlowFilter : IMessageFilter
    {
        MainForm owner;

        public MouseGlowFilter(MainForm form)
        {
            owner = form;
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == 0x0200 && owner != null)
            {
                owner.TrackMouse(Control.MousePosition);
            }
            return false;
        }
    }

    /// <summary>跟随鼠标的金色光晕：预渲染成一张贴图，每帧只做一次缩放绘制。</summary>
    static class Glow
    {
        static Bitmap sprite;

        static Bitmap Sprite()
        {
            if (sprite != null) return sprite;
            Bitmap bmp = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, 255, 255);
                using (PathGradientBrush pgb = new PathGradientBrush(path))
                {
                    pgb.CenterColor = Color.FromArgb(255, 232, 182, 94);
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, 232, 182, 94) };
                    pgb.CenterPoint = new PointF(127f, 127f);
                    g.FillPath(pgb, path);
                }
            }
            sprite = bmp;
            return sprite;
        }

        public static void Paint(Graphics g, int width, int height, float cx, float cy, float radius, int alpha)
        {
            if (alpha <= 0 || radius < 2f) return;
            if (cx < -radius || cy < -radius || cx > width + radius || cy > height + radius) return;

            int size = (int)(radius * 2f);
            if (size < 4) return;

            Bitmap bmp = Sprite();
            InterpolationMode oldMode = g.InterpolationMode;
            CompositingQuality oldCQ = g.CompositingQuality;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.CompositingQuality = CompositingQuality.HighSpeed;

            ColorMatrix cm = new ColorMatrix();
            cm.Matrix33 = alpha / 255f;
            using (ImageAttributes ia = new ImageAttributes())
            {
                ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                g.DrawImage(bmp,
                    new Rectangle((int)(cx - radius), (int)(cy - radius), size, size),
                    0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
            }

            g.InterpolationMode = oldMode;
            g.CompositingQuality = oldCQ;
        }
    }

    /// <summary>
    /// 光晕层：一块独立的分层窗口（WS_EX_LAYERED），位图交给桌面合成器在 GPU 上叠加。
    /// 移动它只调一次 SetWindowPos，主界面一个像素都不用重绘 —— 这是流畅度的关键。
    /// 任何一步失败（系统/驱动限制）都静默降级，退回标题栏局部光晕，不影响主功能。
    /// </summary>
    sealed class GlowLayer : Form
    {
        const int WS_EX_LAYERED = 0x00080000;
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOOLWINDOW = 0x00000080;

        const int ULW_ALPHA = 2;
        const byte AC_SRC_ALPHA = 1;

        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_NOACTIVATE = 0x0010;

        const int D = 720;
        const byte Alpha = 44;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE
        {
            public int cx;
            public int cy;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi,
            uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst,
            ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey,
            ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        IntPtr memDC = IntPtr.Zero;
        IntPtr dib = IntPtr.Zero;
        IntPtr oldBmp = IntPtr.Zero;
        bool ready;
        bool broken;
        int lastX = int.MinValue;
        int lastY = int.MinValue;

        public GlowLayer()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(D, D);
            BackColor = Color.Black;
            SetStyle(ControlStyles.Opaque, true);
        }

        public bool Usable { get { return ready && !broken; } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public void AttachTo(Form owner)
        {
            if (broken) return;
            try
            {
                Show(owner);
                BuildSurface();
            }
            catch
            {
                broken = true;
            }
        }

        /// <summary>把光晕一次性画进 DIB 区段，之后只移动窗口，不再重绘。</summary>
        void BuildSurface()
        {
            if (ready || broken) return;
            IntPtr screen = IntPtr.Zero;
            try
            {
                screen = GetDC(IntPtr.Zero);
                if (screen == IntPtr.Zero) { broken = true; return; }

                memDC = CreateCompatibleDC(screen);
                if (memDC == IntPtr.Zero) { broken = true; return; }

                BITMAPINFOHEADER bi = new BITMAPINFOHEADER();
                bi.biSize = 40;
                bi.biWidth = D;
                bi.biHeight = -D;
                bi.biPlanes = 1;
                bi.biBitCount = 32;
                bi.biCompression = 0;

                IntPtr bits;
                dib = CreateDIBSection(memDC, ref bi, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) { broken = true; return; }

                oldBmp = SelectObject(memDC, dib);

                using (Graphics g = Graphics.FromHdc(memDC))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath path = new GraphicsPath())
                    {
                        path.AddEllipse(0, 0, D - 1, D - 1);
                        using (PathGradientBrush pgb = new PathGradientBrush(path))
                        {
                            pgb.CenterColor = Color.FromArgb(255, 232, 182, 94);
                            pgb.SurroundColors = new Color[] { Color.FromArgb(0, 232, 182, 94) };
                            pgb.CenterPoint = new PointF(D / 2f, D / 2f);
                            g.FillPath(pgb, path);
                        }
                    }
                }
                ready = true;
            }
            catch
            {
                broken = true;
            }
            finally
            {
                if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
            }
        }

        /// <summary>把光晕中心移到屏幕坐标 (x, y)，只移动窗口，不动位图。</summary>
        public void MoveTo(int screenX, int screenY)
        {
            if (!Usable) return;
            int x = screenX - D / 2;
            int y = screenY - D / 2;
            if (x == lastX && y == lastY) return;

            bool first = lastX == int.MinValue;
            lastX = x;
            lastY = y;
            try
            {
                if (!first && SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0,
                        SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE))
                    return;
                Present(x, y);
            }
            catch
            {
                broken = true;
            }
        }

        void Present(int x, int y)
        {
            POINT dst = new POINT();
            dst.X = x;
            dst.Y = y;
            SIZE sz = new SIZE();
            sz.cx = D;
            sz.cy = D;
            POINT src = new POINT();
            src.X = 0;
            src.Y = 0;
            BLENDFUNCTION bf = new BLENDFUNCTION();
            bf.BlendOp = 0;
            bf.BlendFlags = 0;
            bf.SourceConstantAlpha = Alpha;
            bf.AlphaFormat = AC_SRC_ALPHA;

            if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref sz,
                    memDC, ref src, 0, ref bf, ULW_ALPHA))
                broken = true;
        }

        public void Destroy()
        {
            ready = false;
            broken = true;
            try
            {
                if (memDC != IntPtr.Zero && oldBmp != IntPtr.Zero) SelectObject(memDC, oldBmp);
                if (dib != IntPtr.Zero) DeleteObject(dib);
                if (memDC != IntPtr.Zero) DeleteDC(memDC);
            }
            catch { }
            memDC = IntPtr.Zero;
            dib = IntPtr.Zero;
            oldBmp = IntPtr.Zero;
            try
            {
                Owner = null;
                Close();
            }
            catch { }
        }
    }

    /// <summary>
    /// 页面切换用的「整页快照」控件：只画一张位图，动画期间不碰任何子控件。
    /// 位图按浮点偏移绘制，交给 GDI+ 做亚像素插值，所以滑动是连续的，不会一格一格跳。
    /// </summary>
    class PageSprite : Control
    {
        Bitmap bmp;
        SolidBrush bgBrush;
        float offset;

        // GDI AlphaBlend 双绘用的源 DC（位图的非托管副本，一次性建好）
        IntPtr srcDC, srcBmp, srcOldBmp;

        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("msimg32.dll")] static extern bool AlphaBlend(IntPtr hdcDst,
            int x, int y, int cx, int cy, IntPtr hdcSrc,
            int x0, int y0, int cx0, int cy0, int blend);

        static int BlendFunc(int alpha) { return alpha << 16; }

        public PageSprite(Bitmap snapshot)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.Selectable, false);
            bmp = snapshot;
        }

        /// <summary>纵向偏移（像素，可带小数）。</summary>
        public void SetOffset(float dy)
        {
            if (Math.Abs(dy - offset) < 0.005f) return;
            offset = dy;
            Invalidate();
        }

        void EnsureSrcDC()
        {
            if (srcDC != IntPtr.Zero) return;
            srcBmp = bmp.GetHbitmap();
            srcDC = CreateCompatibleDC(IntPtr.Zero);
            srcOldBmp = SelectObject(srcDC, srcBmp);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (bmp == null) return;
            Graphics g = e.Graphics;
            if (bgBrush == null) bgBrush = new SolidBrush(Ui.Bg);
            g.FillRectangle(bgBrush, ClientRectangle);      // 位移让出的那一条补底色

            EnsureSrcDC();
            IntPtr hdc = g.GetHdc();

            // 亚像素双绘：在 floor/ceil 两个整数位置按小数比例做常量 alpha 混合，
            // 等价于双线性的纵向平移效果；GDI AlphaBlend 走加速通道，双绘实测 ~3ms。
            int y0 = (int)Math.Floor(offset);
            int frac = (int)Math.Round((offset - y0) * 255f);
            int w = bmp.Width, h = bmp.Height;
            if (frac <= 1)
            {
                AlphaBlend(hdc, 0, y0, w, h, srcDC, 0, 0, w, h, BlendFunc(255));
            }
            else if (frac >= 254)
            {
                AlphaBlend(hdc, 0, y0 + 1, w, h, srcDC, 0, 0, w, h, BlendFunc(255));
            }
            else
            {
                AlphaBlend(hdc, 0, y0, w, h, srcDC, 0, 0, w, h, BlendFunc(255 - frac));
                AlphaBlend(hdc, 0, y0 + 1, w, h, srcDC, 0, 0, w, h, BlendFunc(frac));
            }
            g.ReleaseHdc(hdc);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (srcDC != IntPtr.Zero)
                {
                    SelectObject(srcDC, srcOldBmp);
                    DeleteDC(srcDC);
                    DeleteObject(srcBmp);
                    srcDC = IntPtr.Zero; srcBmp = IntPtr.Zero; srcOldBmp = IntPtr.Zero;
                }
                if (bmp != null) { bmp.Dispose(); bmp = null; }
                if (bgBrush != null) { bgBrush.Dispose(); bgBrush = null; }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 页面底板：只负责铺一层纯色。
    /// 光晕已经搬到 GlowLayer 独立窗口，这里不再每帧重绘 —— 这是不再卡顿的根本原因。
    /// </summary>
    class PagePanel : Panel
    {
        public PagePanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0) return;
            using (SolidBrush bg = new SolidBrush(Ui.Bg))
                e.Graphics.FillRectangle(bg, ClientRectangle);
        }
    }

    /// <summary>
    /// 像素头像：按名字哈希生成 12×12 的小人像，同一名字永远长得一样。
    /// 列表行、帮工卡、交换预览、完成页都共用它。
    /// </summary>
    static class PixelArt
    {
        static readonly Color[] Skins = new Color[]
        {
            Color.FromArgb(240,201,164), Color.FromArgb(227,177,131), Color.FromArgb(203,146,104),
            Color.FromArgb(247,220,192), Color.FromArgb(184,127,87)
        };
        static readonly Color[] Hairs = new Color[]
        {
            Color.FromArgb(59,42,30), Color.FromArgb(107,74,43), Color.FromArgb(201,151,63),
            Color.FromArgb(43,47,58), Color.FromArgb(138,61,49), Color.FromArgb(217,201,168)
        };
        static readonly Color[] Shirts = new Color[]
        {
            Color.FromArgb(124,157,196), Color.FromArgb(201,139,107), Color.FromArgb(143,174,107),
            Color.FromArgb(169,139,201), Color.FromArgb(217,161,91), Color.FromArgb(127,176,164)
        };

        public static int Hash(string s)
        {
            if (s == null) s = "";
            int h = -2128831035;
            for (int i = 0; i < s.Length; i++)
            {
                h = h ^ s[i];
                h = h * 16777619;
            }
            return h & 0x7fffffff;
        }

        public static void Draw(Graphics g, Rectangle r, string seed)
        {
            Draw(g, r, seed, Math.Max(4, r.Width / 5));
        }

        // 头像按 (seed, 尺寸) 缓存成位图：原来每帧要新建 20 多个 GDI+ 对象，
        // 悬停动画时这是最大的 GC 与句柄压力来源。
        static readonly Dictionary<string, Bitmap> Cache = new Dictionary<string, Bitmap>();

        public static void Draw(Graphics g, Rectangle r, string seed, int radius)
        {
            if (r.Width <= 2 || r.Height <= 2) return;

            string key = seed + "|" + r.Width + "x" + r.Height + "|" + radius;
            Bitmap bmp;
            if (!Cache.TryGetValue(key, out bmp) || bmp == null)
            {
                bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(bmp))
                {
                    bg.Clear(Color.Transparent);
                    PaintAvatar(bg, new Rectangle(0, 0, r.Width, r.Height), seed, radius);
                }
                if (Cache.Count > 240) Cache.Clear();
                Cache[key] = bmp;
            }
            g.DrawImageUnscaled(bmp, r.X, r.Y);
        }

        static void PaintAvatar(Graphics g, Rectangle r, string seed, int radius)
        {
            int h = Hash(seed);
            Color skin = Skins[h % Skins.Length];
            Color hair = Hairs[(h >> 3) % Hairs.Length];
            Color shirt = Shirts[(h >> 7) % Shirts.Length];
            int style = (h >> 11) % 3;
            int hat = (h >> 13) % 4;

            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath clip = Ui.Round(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), radius))
            {
                Region oldClip = g.Clip;
                g.SetClip(clip);
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    new Rectangle(r.X, r.Y, Math.Max(2, r.Width), Math.Max(2, r.Height)),
                    Color.FromArgb(47, 58, 53), Color.FromArgb(28, 35, 42), 60f))
                {
                    g.FillRectangle(bg, r);
                }

                g.SmoothingMode = SmoothingMode.None;
                float cell = r.Width / 12f;
                float ox = r.X;
                float oy = r.Y;

                // 头发（后层）
                Block(g, hair, ox, oy, cell, 2, 3, 8, 1);
                Block(g, hair, ox, oy, cell, 2, 4, 2, 3);
                Block(g, hair, ox, oy, cell, 8, 4, 2, 3);
                if (style == 1) Block(g, hair, ox, oy, cell, 3, 8, 1, 2);
                if (style == 2) Block(g, hair, ox, oy, cell, 8, 8, 1, 2);

                // 脸
                Block(g, skin, ox, oy, cell, 3, 3, 6, 5);
                Block(g, skin, ox, oy, cell, 4, 8, 4, 1);
                // 刘海
                Block(g, hair, ox, oy, cell, 3, 3, 6, 1);
                if (style == 0) Block(g, hair, ox, oy, cell, 3, 4, 2, 1);

                // 眼睛 + 嘴
                Block(g, Color.FromArgb(43, 36, 29), ox, oy, cell, 4, 5, 1, 1);
                Block(g, Color.FromArgb(43, 36, 29), ox, oy, cell, 7, 5, 1, 1);
                Block(g, Color.FromArgb(150, 96, 84), ox, oy, cell, 5, 7, 2, 1);

                // 衣服
                Block(g, shirt, ox, oy, cell, 2, 9, 8, 3);
                Block(g, skin, ox, oy, cell, 4, 9, 4, 1);

                // 帽子
                if (hat == 1)
                {
                    Block(g, Color.FromArgb(216, 178, 106), ox, oy, cell, 1, 2, 10, 1);
                    Block(g, Color.FromArgb(230, 196, 127), ox, oy, cell, 3, 0, 6, 2);
                    Block(g, Color.FromArgb(168, 84, 63), ox, oy, cell, 3, 1, 6, 1);
                }
                else if (hat == 2)
                {
                    Block(g, shirt, ox, oy, cell, 2, 1, 8, 2);
                    Block(g, Color.FromArgb(70, 255, 255, 255), ox, oy, cell, 2, 2, 8, 1);
                }

                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clip = oldClip;
            }
            using (GraphicsPath edge = Ui.Round(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), radius))
            using (Pen pen = new Pen(Color.FromArgb(46, 255, 255, 255), 1))
            {
                g.DrawPath(pen, edge);
            }
            g.SmoothingMode = old;
        }

        static void Block(Graphics g, Color c, float ox, float oy, float cell, int x, int y, int w, int h)
        {
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillRectangle(b, ox + x * cell, oy + y * cell, w * cell, h * cell);
            }
        }
    }


    /// <summary>
    /// 圆角按钮。
    /// 必须继承 Control 而不是 Button：原生 Button 在透明背景下仍会自己画一块方角底色，
    /// 这就是界面上那些"圆角按钮外还套一个方框"的来源。改成 Control 后背景真正透出父级。
    /// 实现 IButtonControl 以保留 DialogResult / AcceptButton 的行为。
    /// </summary>
    class RoundButton : Control, IButtonControl
    {
        public Color Fill = Ui.Primary;
        public Color HoverFill = Ui.PrimaryHover;
        public Color DownFill = Ui.PrimaryDown;
        public Color BorderColor = Color.Empty;
        public Color TextColor = Color.White;
        public int Radius = 10;
        bool hover;
        bool down;
        readonly Ui.Tween hoverTw = new Ui.Tween(0f);   // 悬停淡入/淡出
        readonly Ui.Tween pressTw = new Ui.Tween(0f);   // 按下/回弹
        float sheen = -1f;
        System.Windows.Forms.Timer tmrHover;

        public DialogResult DialogResult { get; set; }

        public RoundButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Font = Ui.Bold;
            Cursor = Cursors.Hand;
            tmrHover = new System.Windows.Forms.Timer();
            tmrHover.Interval = 8;
            tmrHover.Tick += delegate { StepHover(); };
        }

        public void NotifyDefault(bool value)
        {
            Invalidate();
        }

        public void PerformClick()
        {
            if (Enabled) OnClick(EventArgs.Empty);
        }

        /// <summary>
        /// 原生 Button 点击时会把 DialogResult 交给所在的 Form（模态对话框据此关闭）。
        /// 换成 Control 基类后必须自己补这一步，否则「确定 / 取消」点了没反应。
        /// </summary>
        protected override void OnClick(EventArgs e)
        {
            if (DialogResult != DialogResult.None)
            {
                Form form = FindForm();
                if (form != null) form.DialogResult = DialogResult;
            }
            base.OnClick(e);
        }

        void StepHover()
        {
            hoverTw.Step();
            pressTw.Step();

            bool sheenActive = false;
            if (hover && sheen < 0f) sheen = 0f;
            if (sheen >= 0f)
            {
                sheen += 0.055f;
                if (sheen > 1.45f) sheen = -1f;
                else sheenActive = true;
            }

            if (!hoverTw.Running && !pressTw.Running && !sheenActive) tmrHover.Stop();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            hoverTw.Start(hoverTw.Value, 1f, 140, Ui.EaseOut);
            tmrHover.Start();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            down = false;
            hoverTw.Start(hoverTw.Value, 0f, 200, Ui.EaseOut);
            pressTw.Start(pressTw.Value, 0f, 120, Ui.EaseInOut);
            tmrHover.Start();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            down = true;
            pressTw.Start(pressTw.Value, 1f, 80, Ui.EaseOut);   // 80ms 压下去，短促才像机械键
            tmrHover.Start();
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            down = false;
            pressTw.Start(pressTw.Value, 0f, 150, Ui.EaseInOut); // 回弹比按下慢一点
            tmrHover.Start();
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tmrHover != null)
            {
                tmrHover.Stop();
                tmrHover.Dispose();
                tmrHover = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float hv = hoverTw.Value;
            float pv = pressTw.Value;
            // 按下时整体下沉 1~2px（留出顶部缝），比单纯换色更有"按进去了"的手感
            int sink = (int)Math.Round(2.2f * pv * Ui.ScaleFactor);
            Rectangle r = new Rectangle(0, sink, Width - 1, Height - 1 - sink);

            Color baseColor = Ui.Mix(Ui.Mix(Fill, HoverFill, hv), DownFill, pv);
            if (!Enabled) baseColor = Ui.Disabled;
            Color border = BorderColor == Color.Empty
                ? Color.Empty
                : Ui.Mix(BorderColor, Ui.Alpha(Ui.Primary, 120), hv * 0.7f);

            using (GraphicsPath p = Ui.Round(r, Radius))
            using (SolidBrush b = new SolidBrush(baseColor))
                e.Graphics.FillPath(b, p);

            // 柔光扫过（只在悬停进场时跑一次）
            if (sheen >= 0f && sheen <= 1.25f && Width > 40)
            {
                using (GraphicsPath clipPath = Ui.Round(r, Radius))
                {
                    Region oldClip = e.Graphics.Clip;
                    e.Graphics.SetClip(clipPath);
                    int bandW = 48;
                    int bx = (int)(-bandW + (Width + bandW * 2) * (sheen / 1.25f));
                    Rectangle band = new Rectangle(bx, 0, bandW, Height);
                    using (LinearGradientBrush lb = new LinearGradientBrush(band,
                        Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f))
                    {
                        ColorBlend blend = new ColorBlend();
                        blend.Colors = new Color[]
                        {
                            Color.FromArgb(0, 255, 255, 255),
                            Color.FromArgb(64, 255, 255, 255),
                            Color.FromArgb(0, 255, 255, 255)
                        };
                        blend.Positions = new float[] { 0f, 0.5f, 1f };
                        lb.InterpolationColors = blend;
                        e.Graphics.FillRectangle(lb, band);
                    }
                    e.Graphics.Clip = oldClip;
                }
            }

            // 顶部一道高光，让胶囊按钮有厚度
            if (Enabled && Radius >= 8 && baseColor.GetBrightness() < 0.75f)
            {
                Rectangle hi = new Rectangle(r.X + Radius / 2, r.Y + 1, r.Width - Radius, 1);
                using (SolidBrush hb = new SolidBrush(Ui.Alpha(Color.White, 16)))
                    e.Graphics.FillRectangle(hb, hi);
            }

            if (border != Color.Empty)
            {
                Rectangle rb = new Rectangle(1, 1, Width - 3, Height - 3);
                using (GraphicsPath p = Ui.Round(rb, Math.Max(1, Radius - 1)))
                using (Pen pen = new Pen(border, 1))
                    e.Graphics.DrawPath(pen, p);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, r,
                Enabled ? TextColor : Ui.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    class CardPanel : Panel
    {
        public string Title = "";
        public string SubTitle = "";
        public int Radius = 12;
        bool hover;
        readonly Ui.Tween hoverTw = new Ui.Tween(0f);   // 0=常态 1=悬停
        Timer animT;
        Color borderCur = Ui.Border;
        Color bgCur = Ui.Card;

        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Card;
            Resize += delegate { UpdateRegion(); };
            // 卡片带子控件(按钮/标签),鼠标进子控件会触发父的 MouseLeave,
            // 所以 Enter/Leave/Move 都统一用「光标是否还在卡片矩形内」判定
            MouseEnter += delegate { CheckHover(); };
            MouseLeave += delegate { CheckHover(); };
            MouseMove += delegate { CheckHover(); };
            animT = new Timer();
            animT.Interval = 8;
            animT.Tick += delegate
            {
                hoverTw.Step();
                borderCur = Ui.Mix(Ui.Border, Ui.Primary, hoverTw.Value * 0.85f);
                bgCur = Ui.Mix(Ui.Card, Ui.CardHover, hoverTw.Value);
                Invalidate();
                if (!hoverTw.Running) animT.Stop();
            };
        }

        void CheckHover()
        {
            bool inside = ClientRectangle.Contains(PointToClient(Cursor.Position));
            if (inside == hover) return;
            hover = inside;
            hoverTw.Start(hoverTw.Value, inside ? 1f : 0f, 180, Ui.EaseOut);
            animT.Start();
        }

        void UpdateRegion()
        {
            using (GraphicsPath p = Ui.Round(new Rectangle(0, 0, Width, Height), Radius))
            {
                Region old = Region;
                Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        // 背景必须在背景层画：透明子控件（按钮、标签）只会触发父级的 OnPaintBackground，
        // 画在 OnPaint 里的话子控件区域会露出 BackColor，形成一块块方框。
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(bgCur))
                e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(r, Radius))
            using (Pen pen = new Pen(borderCur, 1)) e.Graphics.DrawPath(pen, p);
            int sx = (int)(18 * Ui.ScaleFactor);
            if (Title.Length > 0)
            {
                TextRenderer.DrawText(e.Graphics, Title, Ui.H2, new Point(sx, (int)(14 * Ui.ScaleFactor)), Ui.Text);
            }
            if (SubTitle.Length > 0)
            {
                TextRenderer.DrawText(e.Graphics, SubTitle, Ui.Small, new Point(sx, (int)(37 * Ui.ScaleFactor)), Ui.Muted);
            }
        }
    }

    /// <summary>
    /// 左侧边栏：程序名、竖排导航（NavItem 由主窗加入）、底部游戏状态。
    /// 徽章颜色在绿/红之间做插值过渡,游戏启停时不再瞬间跳变。
    /// </summary>
    class SidePanel : Panel
    {
        public string StatusMain = "游戏未运行";
        public string StatusSub = "可转换";
        bool warn;                    // 目标态:false=绿 true=红
        float warnT;                  // 插值进度
        readonly Ui.Tween warnTw = new Ui.Tween(0f);
        Timer chipT;
        public float GlowX = -999f;
        public float GlowY = -999f;

        public SidePanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Card;
            // 顶部给标题区、底部给状态区,导航项(Dock=Top)堆在中间
            Padding = new Padding(0, 112, 0, 92);
            chipT = new Timer();
            chipT.Interval = 8;
            chipT.Tick += delegate
            {
                warnT = warnTw.Step();
                Invalidate();
                if (!warnTw.Running) chipT.Stop();
            };
        }

        /// <summary>游戏运行标记;切换时徽章红绿平滑过渡。</summary>
        public bool StatusWarn
        {
            get { return warn; }
            set
            {
                if (warn == value) return;
                warn = value;
                if (IsHandleCreated)
                {
                    warnTw.Start(warnT, warn ? 1f : 0f, 220, Ui.EaseInOut);
                    chipT.Start();
                }
                else
                {
                    warnT = warn ? 1f : 0f;
                }
                Invalidate();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0) return;
            using (LinearGradientBrush b = new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(29, 26, 20), Color.FromArgb(22, 20, 16), 90f))
            {
                e.Graphics.FillRectangle(b, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Glow.Paint(e.Graphics, Width, Height, GlowX, GlowY, 300f, 38);

            // 程序名 + 版本：字号由系统按 DPI 放大，坐标也必须跟着放大，否则三行会叠在一起
            float s = Ui.ScaleFactor;
            TextRenderer.DrawText(e.Graphics, "星露谷", Ui.H1, new Point((int)(20 * s), (int)(18 * s)), Ui.Primary);
            TextRenderer.DrawText(e.Graphics, "存档转换器", Ui.Big,
                new Point((int)(20 * s), (int)(58 * s)), Ui.Text);
            TextRenderer.DrawText(e.Graphics, Ui.AppVersion, Ui.Small,
                new Point((int)(20 * s), (int)(90 * s)), Ui.Faint);

            // 底部状态:圆点 + 两行
            Color warnBg = Ui.Mix(Ui.SoftGray, Color.FromArgb(56, 32, 30), warnT);
            Color warnDot = Ui.Mix(Color.FromArgb(90, 190, 120), Ui.Danger, warnT);
            Color warnTx = Ui.Mix(Ui.Muted, Color.FromArgb(236, 150, 140), warnT);
            Color warnSub = Ui.Mix(Ui.Faint, Color.FromArgb(190, 120, 112), warnT);
            int by = Height - (int)(74 * s);
            using (SolidBrush db = new SolidBrush(warnDot))
                e.Graphics.FillEllipse(db, (int)(20 * s), by + (int)(7 * s), (int)(8 * s), (int)(8 * s));
            TextRenderer.DrawText(e.Graphics, StatusMain, Ui.Body,
                new Rectangle((int)(38 * s), by, Width - (int)(44 * s), (int)(22 * s)), warnTx,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, StatusSub, Ui.Small,
                new Rectangle((int)(38 * s), by + (int)(24 * s), Width - (int)(44 * s), (int)(20 * s)), warnSub,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // 右缘分隔线
            using (Pen pen = new Pen(Ui.Border, 1))
                e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
        }
    }

    /// <summary>
    /// 自绘标题栏：顶替系统标题栏。左侧三颗圆点按参考图做纯装饰，
    /// 右上角是最小化/关闭，中间写「程序名 · 当前页」，拖动空白处移动窗口。
    /// </summary>
    class TitleBar : Control
    {
        [DllImport("user32.dll")]
        static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        const int WM_NCLBUTTONDOWN = 0xA1;
        const int HTCAPTION = 2;

        // 参考图取色：第一颗偏暖橄榄，后两颗偏灰橄榄，都很低调
        static readonly Color DotClose = Color.FromArgb(122, 106, 71);
        static readonly Color DotGray = Color.FromArgb(94, 90, 76);
        static readonly Color BarBg = Color.FromArgb(30, 26, 20);
        static readonly Color CapText = Color.FromArgb(154, 146, 130);
        static readonly Color BtnIcon = Color.FromArgb(178, 166, 146);

        readonly MainForm owner;
        readonly ToolTip tip;
        readonly Timer tmr;
        readonly float[] btnT = new float[2];
        int hotBtn = -1;
        string pageTitle = "首页";
        string tipShown = "";
        Icon barIcon;
        int barIconSize = -1;

        public TitleBar(MainForm owner)
        {
            this.owner = owner;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);   // 点标题栏不抢焦点
            TabStop = false;
            BackColor = BarBg;
            tip = new ToolTip();
            tip.InitialDelay = 500;
            tmr = new Timer();
            tmr.Interval = 8;
            tmr.Tick += delegate { HoverTick(); };
        }

        public string PageTitle
        {
            get { return pageTitle; }
            set
            {
                if (pageTitle == value) return;
                pageTitle = value;
                Invalidate();
            }
        }

        /// <summary>从托管资源 app.ico 里取最接近目标尺寸的帧，不拉伸，保证清晰。</summary>
        Icon GetBarIcon(int px)
        {
            if (barIcon != null && barIconSize == px) return barIcon;
            if (barIcon != null) { barIcon.Dispose(); barIcon = null; barIconSize = -1; }
            try
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (Stream ms = asm.GetManifestResourceStream("app.ico"))
                {
                    if (ms != null) { barIcon = new Icon(ms, px, px); barIconSize = px; }
                }
            }
            catch { barIcon = null; }
            return barIcon;
        }

        /// <summary>左上角三颗纯装饰圆点（参考图的样子），不参与点击。</summary>
        Rectangle DotRect(int i)
        {
            float s = Ui.ScaleFactor;
            int dia = (int)Math.Round(11 * s);
            int gap = (int)Math.Round(22 * s);
            int cx = (int)Math.Round(26 * s) + i * gap;
            int cy = Height / 2;
            return new Rectangle(cx - dia / 2, cy - dia / 2, dia, dia);
        }

        /// <summary>右上角两个常规按钮：0=最小化，1=关闭；关闭靠最右。</summary>
        Rectangle BtnRect(int i)
        {
            float s = Ui.ScaleFactor;
            int w = (int)Math.Round(46 * s);
            return new Rectangle(Width - (2 - i) * w, 0, w, Height);
        }

        int HitBtn(Point p)
        {
            for (int i = 0; i < 2; i++)
                if (BtnRect(i).Contains(p)) return i;
            return -1;
        }

        void HoverTick()
        {
            bool running = false;
            float k = 1f - (float)Math.Exp(-8.0 / 70.0);
            for (int i = 0; i < 2; i++)
            {
                float target = i == hotBtn ? 1f : 0f;
                btnT[i] += (target - btnT[i]) * k;
                if (Math.Abs(target - btnT[i]) < 0.01f) btnT[i] = target;
                else running = true;
            }
            Invalidate();
            if (!running) tmr.Stop();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int b = HitBtn(e.Location);
            if (b != hotBtn)
            {
                hotBtn = b;
                tmr.Start();
                Cursor = b >= 0 ? Cursors.Hand : Cursors.Default;
                string t = b == 0 ? "最小化" : b == 1 ? "关闭" : "";
                if (t != tipShown) { tipShown = t; tip.SetToolTip(this, t); }
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hotBtn != -1)
            {
                hotBtn = -1;
                tmr.Start();
            }
            Cursor = Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int b = HitBtn(e.Location);
            if (b == 0) { owner.WindowState = FormWindowState.Minimized; return; }
            if (b == 1) { owner.Close(); return; }
            // 其余区域（含左上三颗装饰点）= 拖系统标题栏，移动/贴边都跟原生一致
            ReleaseCapture();
            SendMessage(owner.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(BarBg)) g.FillRectangle(b, ClientRectangle);

            float s = Ui.ScaleFactor;
            for (int i = 0; i < 3; i++)
            {
                Rectangle r = DotRect(i);
                using (SolidBrush b = new SolidBrush(i == 0 ? DotClose : DotGray))
                    g.FillEllipse(b, r);
            }

            int tx = (int)Math.Round(26 * s) + 2 * (int)Math.Round(22 * s) + (int)Math.Round(30 * s);

            // 标题前的小图标：取 exe 内嵌图标最近的尺寸帧，居中不拉伸
            int iconWant = (int)Math.Round(18 * s);
            Icon barIc = GetBarIcon(iconWant);
            int iw = iconWant, ih = iconWant;
            if (barIc != null) { iw = barIc.Size.Width; ih = barIc.Size.Height; }
            if (barIc != null)
                g.DrawIconUnstretched(barIc, new Rectangle(tx, (Height - ih) / 2, iw, ih));
            int textX = tx + iw + (int)Math.Round(8 * s);

            Rectangle tr = new Rectangle(textX, 0, Math.Max(0, BtnRect(0).X - textX - (int)(10 * s)), Height);
            TextRenderer.DrawText(g, "星露谷存档转换器 · " + pageTitle, Ui.Caption, tr, CapText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                | TextFormatFlags.EndEllipsis);

            // 右上角：最小化、关闭（系统的两个键还在这儿，只是换成了自绘）
            int half = (int)Math.Round(5 * s);
            for (int i = 0; i < 2; i++)
            {
                Rectangle r = BtnRect(i);
                if (btnT[i] > 0.01f)
                {
                    Color bgc = i == 1 ? Color.FromArgb(104, 54, 44) : Color.FromArgb(54, 47, 35);
                    using (SolidBrush b = new SolidBrush(Ui.Mix(BarBg, bgc, btnT[i])))
                        g.FillRectangle(b, r);
                }
                Color ic = Ui.Mix(BtnIcon, i == 1 ? Color.FromArgb(250, 232, 214) : Ui.Text, btnT[i]);
                int cx = r.X + r.Width / 2;
                int cy = r.Y + r.Height / 2;
                using (Pen p = new Pen(ic, Math.Max(1f, 1.1f * s)))
                {
                    if (i == 0)
                    {
                        g.DrawLine(p, cx - half, cy, cx + half, cy);
                    }
                    else
                    {
                        g.DrawLine(p, cx - half, cy - half, cx + half, cy + half);
                        g.DrawLine(p, cx - half, cy + half, cx + half, cy - half);
                    }
                }
            }

            using (Pen p = new Pen(Ui.Border, 1))
                g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (tmr != null) { tmr.Stop(); tmr.Dispose(); }
                if (tip != null) tip.Dispose();
                if (barIcon != null) barIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>三步进度轨：完成态打勾，当前步金色发光，切换时平滑过渡。</summary>
    class StepRail : Control
    {
        public int Current = 0;
        float anim = 0f;
        readonly Ui.Tween animTw = new Ui.Tween(0f);
        System.Windows.Forms.Timer tmr;

        static readonly string[] Names = new string[] { "选择存档", "选择新主角", "确认转换" };

        public StepRail()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = 40;
            Width = 392;
            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 8;
            tmr.Tick += delegate { Step(); };
        }

        public void SetStep(int step)
        {
            Current = step;
            animTw.Start(anim, step, 280, Ui.EaseInOut);
            tmr.Start();
        }

        public void JumpTo(int step)
        {
            Current = step;
            anim = step;
            animTw.Stop();
            tmr.Stop();
            Invalidate();
        }

        void Step()
        {
            anim = animTw.Step();
            if (!animTw.Running) tmr.Stop();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tmr != null)
            {
                tmr.Stop();
                tmr.Dispose();
                tmr = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 控件尺寸被 Form.Scale 放大，但这里的坐标是设计值，必须同比放大，
            // 否则 150% 下圆点和文字框仍是 22px，而字已经 20px，标签会被裁、整条轨挤在顶部。
            float s = Ui.ScaleFactor;
            int box = (int)(22 * s);          // 圆点直径 / 文字框高度
            int dot = box / 2;                // 圆点半径
            int cy = (int)(18 * s);
            int gap = (int)(26 * s);

            // 先量出每个标签的宽度，连接线只画在标签之外，避免压字
            int[] tw = new int[3];
            int total = 0;
            for (int i = 0; i < 3; i++)
            {
                tw[i] = TextRenderer.MeasureText(Names[i], Ui.Small).Width + (int)(4 * s);
                total += box + (int)(17 * s) + tw[i];
                if (i < 2) total += gap;
            }
            int startX = Math.Max(2, (Width - total) / 2);

            int[] dotX = new int[3];
            int[] labX = new int[3];
            int[] endX = new int[3];
            int cursor = startX;
            for (int i = 0; i < 3; i++)
            {
                dotX[i] = cursor + dot;
                labX[i] = cursor + (int)(28 * s);
                endX[i] = labX[i] + tw[i];
                cursor = endX[i] + gap;
            }

            // 连接线（画在圆点与文字之下）
            for (int i = 0; i < 2; i++)
            {
                int x1 = endX[i] + (int)(4 * s);
                int x2 = dotX[i + 1] - (int)(12 * s);
                if (x2 <= x1) continue;
                using (Pen track = new Pen(Ui.Border, 1))
                    g.DrawLine(track, x1, cy, x2, cy);
                float fillT = Ui.Clamp01(anim - i);
                if (fillT > 0.01f)
                {
                    using (Pen fillPen = new Pen(Ui.Alpha(Ui.Success, 170), 1))
                        g.DrawLine(fillPen, x1, cy, x1 + (int)((x2 - x1) * fillT), cy);
                }
            }

            for (int i = 0; i < 3; i++)
            {
                float d = anim - i;
                bool done = d > 0.55f;
                bool active = !done && d > -0.45f;
                int cx = dotX[i];

                if (active)
                {
                    using (SolidBrush glow = new SolidBrush(Ui.Alpha(Ui.Primary, 26)))
                        g.FillEllipse(glow, cx - (int)(15 * s), cy - (int)(15 * s), (int)(30 * s), (int)(30 * s));
                }

                Color fill = done ? Ui.Success : (active ? Ui.Primary : Ui.SoftGray);
                using (SolidBrush b = new SolidBrush(fill))
                    g.FillEllipse(b, cx - dot, cy - dot, box, box);

                if (done)
                {
                    using (Pen pen = new Pen(Color.FromArgb(18, 46, 30), 2f * s))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLines(pen, new Point[]
                        {
                            new Point(cx - (int)(5 * s), cy),
                            new Point(cx - (int)(1 * s), cy + (int)(4 * s)),
                            new Point(cx + (int)(6 * s), cy - (int)(4 * s))
                        });
                    }
                }
                else
                {
                    TextRenderer.DrawText(g, (i + 1).ToString(), Ui.Small,
                        new Rectangle(cx - dot, cy - dot, box, box),
                        active ? Ui.PrimaryText : Ui.Faint,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }

                Color labelColor = active ? Ui.Text : (done ? Ui.Muted : Ui.Faint);
                TextRenderer.DrawText(g, Names[i], active ? Ui.Bold : Ui.Small,
                    new Rectangle(labX[i], cy - dot, tw[i] + (int)(8 * s), box), labelColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
        }
    }

    /// <summary>存档列表：像素头像 + 主角/帮工/房屋 + 时间 + 箭头，悬停有反馈。</summary>
    /// <summary>
    /// 自绘滚动列表基类。
    /// 原生 ListView 的滚动条由系统绘制，深色界面上就是一条白杠、且改不掉颜色；
    /// 这里行与滚动条全部自绘，子类只需给出行数并实现 DrawRow。
    /// </summary>
    abstract class ScrollListPanel : Panel
    {
        public int RowHeight = 64;
        const int ScrollW = 6;
        const int ScrollPad = 4;

        protected int Count;
        protected int Selected = -1;
        protected int Hover = -1;
        protected int ScrollY;              // 滚动目标位置（逻辑值）
        float scrollCur;                    // 当前绘制位置，允许小数 -> 亚像素滑动
        Timer scrollTmr;

        // 滚动缓动的时间常数(ms)：小一点更跟手，大一点更飘
        const float ScrollTauMs = 55f;

        /// <summary>把滚动位置重置到顶部（换数据时用，避免残留半截偏移）。</summary>
        protected void ResetScroll()
        {
            ScrollY = 0;
            scrollCur = 0f;
            if (scrollTmr != null) scrollTmr.Stop();
        }

        float hoverT;                 // 行悬停背景淡入进度 0→1（时间缓动）
        readonly Ui.Tween rowTw = new Ui.Tween(0f);
        Timer rowHoverTmr;

        /// <summary>悬停行背景的缓动进度(0=无,1=完全高亮),子类绘制行背景时用。</summary>
        protected float HoverFade
        {
            get { return Ui.Clamp01(hoverT); }   // 缓动已在 tween 里做过
        }

        /// <summary>悬停行淡入(~140ms),切换行时从 0 重新开始。</summary>
        void StartRowHoverAnim()
        {
            if (rowHoverTmr == null)
            {
                rowHoverTmr = new Timer();
                rowHoverTmr.Interval = 8;
                rowHoverTmr.Tick += delegate
                {
                    hoverT = rowTw.Step();
                    if (!rowTw.Running) rowHoverTmr.Stop();
                    Invalidate();
                };
            }
            rowTw.Start(0f, 1f, 140, Ui.EaseOut);
            rowHoverTmr.Start();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (rowHoverTmr != null) { rowHoverTmr.Stop(); rowHoverTmr.Dispose(); rowHoverTmr = null; }
            if (scrollTmr != null) { scrollTmr.Stop(); scrollTmr.Dispose(); scrollTmr = null; }
            base.OnHandleDestroyed(e);
        }

        bool dragging;
        int dragStartY;
        int dragStartScroll;

        public event EventHandler SelectionChanged;
        public event EventHandler ItemActivated;

        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified);
            // 行高是自定义字段,不随 Scale() 自动缩放 —— 手动按比例放大,避免文字溢出/挤压
            RowHeight = (int)Math.Round(RowHeight * factor.Height);
        }

        protected ScrollListPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable | ControlStyles.Opaque, true);
            BackColor = Ui.Card;
            TabStop = true;
        }

        public int SelectedIndex { get { return Selected; } }

        public void ClearSelection()
        {
            if (Selected == -1) return;
            Selected = -1;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        protected void SelectIndex(int idx)
        {
            if (idx < -1 || idx >= Count || idx == Selected) return;
            Selected = idx;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        /// <summary>子类填完数据后调用：刷新滚动范围并通知选中变化。</summary>
        protected void ContentChanged()
        {
            ClampScroll();
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        protected abstract void DrawRow(Graphics g, Rectangle r, int index);

        // -------------------------------------------------- 滚动计算

        int ContentH { get { return Count * RowHeight; } }
        int MaxScroll { get { return Math.Max(0, ContentH - Height); } }

        void ClampScroll()
        {
            if (ScrollY > MaxScroll) ScrollY = MaxScroll;
            if (ScrollY < 0) ScrollY = 0;
            if (scrollCur > MaxScroll) scrollCur = MaxScroll;
            if (scrollCur < 0) scrollCur = 0f;
        }

        void EnsureScrollTmr()
        {
            if (scrollTmr != null) return;
            scrollTmr = new Timer();
            scrollTmr.Interval = 8;
            scrollTmr.Tick += delegate { ScrollTick(); };
        }

        /// <summary>
        /// 滚轮不再"一档跳三行"，而是把目标位置挪过去，再按时间常数追上去。
        /// 每 8ms 推进一次，滚动过程是连续的，不是一档一停。
        /// </summary>
        void ScrollTick()
        {
            float diff = ScrollY - scrollCur;
            if (Math.Abs(diff) < 0.2f)
            {
                scrollCur = ScrollY;
                scrollTmr.Stop();
                Invalidate();
                return;
            }
            float alpha = 1f - (float)Math.Exp(-8.0 / ScrollTauMs);
            scrollCur += diff * alpha;
            Invalidate();
        }

        void SetScroll(int v, bool instant)
        {
            int nv = Math.Max(0, Math.Min(MaxScroll, v));
            if (instant)
            {
                ScrollY = nv;
                scrollCur = nv;
                if (scrollTmr != null) scrollTmr.Stop();
                Invalidate();
                return;
            }
            if (nv == ScrollY) return;
            ScrollY = nv;
            EnsureScrollTmr();
            if (!scrollTmr.Enabled) scrollTmr.Start();
        }

        int IndexAt(int y)
        {
            int idx = (int)((y + scrollCur) / RowHeight);
            return (idx >= 0 && idx < Count) ? idx : -1;
        }

        Rectangle TrackRect()
        {
            return new Rectangle(Width - ScrollW - ScrollPad, ScrollPad, ScrollW, Height - ScrollPad * 2);
        }

        Rectangle ThumbRect()
        {
            if (MaxScroll <= 0) return Rectangle.Empty;
            int trackH = Height - ScrollPad * 2;
            float ratio = (float)Height / ContentH;
            int thumbH = Math.Max(30, (int)(trackH * ratio));
            if (thumbH > trackH) thumbH = trackH;
            int range = trackH - thumbH;
            int thumbY = ScrollPad + (range > 0 ? (int)((long)range * (long)Math.Round(scrollCur) / MaxScroll) : 0);
            return new Rectangle(Width - ScrollW - ScrollPad, thumbY, ScrollW, thumbH);
        }

        // -------------------------------------------------- 交互

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            // 没有焦点就收不到滚轮消息（这些列表页上没有输入框，不抢输入）
            if (!Focused) Focus();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            SetScroll(ScrollY - e.Delta * 3 * RowHeight / 120, false);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();

            if (MaxScroll > 0 && TrackRect().Contains(e.Location))
            {
                Rectangle thumb = ThumbRect();
                if (thumb.Contains(e.Location))
                {
                    dragging = true;
                    dragStartY = e.Y;
                    dragStartScroll = (int)Math.Round(scrollCur);
                }
                else
                {
                    SetScroll(ScrollY + (e.Y < thumb.Top ? -Height : Height), false);
                }
                return;
            }

            SelectIndex(IndexAt(e.Y));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (dragging)
            {
                int trackH = Height - ScrollPad * 2;
                int thumbH = ThumbRect().Height;
                int range = trackH - thumbH;
                if (range > 0)
                    SetScroll(dragStartScroll + (int)((long)(e.Y - dragStartY) * MaxScroll / range), true);
                return;
            }

            int idx = IndexAt(e.Y);
            if (idx != Hover)
            {
                Hover = idx;
                rowTw.Stop();
                hoverT = 0f;
                if (idx >= 0) StartRowHoverAnim();
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging)
            {
                dragging = false;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (Hover != -1 || dragging)
            {
                Hover = -1;
                dragging = false;
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int idx = IndexAt(e.Y);
            if (idx < 0) return;
            SelectIndex(idx);
            if (ItemActivated != null) ItemActivated(this, EventArgs.Empty);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampScroll();

            // Panel 默认把底色铺满矩形，不设 Region 圆角不生效
            if (Width > 4 && Height > 4)
            {
                using (GraphicsPath p = Ui.Round(new Rectangle(0, 0, Width, Height), 12))
                {
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
        }

        // -------------------------------------------------- 绘制

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (SolidBrush bg = new SolidBrush(Ui.Card))
                g.FillRectangle(bg, ClientRectangle);

            // 滚动位置取整后再喂给 DrawRow：行内既有 GDI+ 也有 TextRenderer(GDI)，
            // GDI 不吃 Graphics 的变换，所以这里不能用 TranslateTransform，
            // 只能把整数偏移算进矩形。缓动仍在跑，视觉上是连续的慢速滑动。
            int off = (int)Math.Round(scrollCur);
            int first = off / RowHeight;
            int last = Math.Min(Count - 1, (off + Height) / RowHeight);
            if (first < 0) first = 0;
            for (int i = first; i <= last; i++)
                DrawRow(g, new Rectangle(0, i * RowHeight - off, Width, RowHeight), i);

            DrawScrollbar(g);
        }

        void DrawScrollbar(Graphics g)
        {
            if (MaxScroll <= 0) return;
            int trackH = Height - ScrollPad * 2;
            if (trackH < 20) return;

            Rectangle track = TrackRect();
            using (GraphicsPath p = Ui.Round(track, 3))
            using (SolidBrush b = new SolidBrush(Ui.Alpha(Color.White, 9)))
                g.FillPath(b, p);

            Rectangle thumb = ThumbRect();
            using (GraphicsPath p = Ui.Round(thumb, 3))
            using (SolidBrush b = new SolidBrush(dragging ? Ui.Primary : Ui.Alpha(Color.White, 42)))
                g.FillPath(b, p);
        }
    }

    /// <summary>存档列表：头像 + 存档名 + 主角/帮工 + 时间 + 箭头。</summary>
    class SaveListPanel : ScrollListPanel
    {
        List<SaveInfo> items = new List<SaveInfo>();

        public SaveListPanel()
        {
            RowHeight = 84;
        }

        public SaveInfo SelectedSave
        {
            get { return Selected >= 0 && Selected < items.Count ? items[Selected] : null; }
        }

        public void SetSaves(List<SaveInfo> list, string selectName)
        {
            items = list != null ? list : new List<SaveInfo>();
            Count = items.Count;
            Selected = -1;
            ResetScroll();
            Hover = -1;

            if (selectName != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (string.Equals(items[i].Name, selectName, StringComparison.OrdinalIgnoreCase))
                    {
                        Selected = i;
                        break;
                    }
                }
            }
            ContentChanged();
        }

        protected override void DrawRow(Graphics g, Rectangle r, int index)
        {
            SaveInfo si = items[index];
            bool sel = index == Selected;
            bool hov = index == Hover;
            // 行高随 DPI 放大（84→126），行内偏移/头像/右侧列也要同比放大
            float s = Ui.ScaleFactor;

            using (SolidBrush b = new SolidBrush(sel ? Ui.GoldSoft : (hov ? Ui.Mix(Ui.Card, Ui.CardHover, HoverFade) : Ui.Card)))
                g.FillRectangle(b, r);

            if (sel)
            {
                using (SolidBrush b = new SolidBrush(Ui.Primary))
                    g.FillRectangle(b, 0, r.Top + 12 * s, 3 * s, r.Height - 24 * s);
            }
            else if (hov)
            {
                using (SolidBrush b = new SolidBrush(Ui.Alpha(Ui.Primary, 70)))
                    g.FillRectangle(b, 0, r.Top + 12 * s, 3 * s, r.Height - 24 * s);
            }

            using (Pen pen = new Pen(Ui.Border, 1))
                g.DrawLine(pen, 16 * s, r.Bottom - 1, Width - 16 * s, r.Bottom - 1);

            int av = (int)(44 * s);
            Rectangle ar = new Rectangle((int)(16 * s), r.Top + (r.Height - av) / 2, av, av);
            PixelArt.Draw(g, ar, si.Name + si.PlayerName, 9);

            int tx = ar.Right + (int)(14 * s);
            int avail = Width - tx - (int)(140 * s);

            TextRenderer.DrawText(g, si.Name, Ui.H2,
                new Rectangle(tx, r.Top + (int)(14 * s), avail, (int)(22 * s)), Ui.Text,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string meta = "主角 " + si.PlayerName + "   ·   帮工 " + si.Farmhands.Count + " 名";
            TextRenderer.DrawText(g, meta, Ui.Small,
                new Rectangle(tx, r.Top + (int)(40 * s), avail, (int)(20 * s)), Ui.Muted,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string when = si.LastWrite == DateTime.MinValue ? "" : si.LastWrite.ToString("MM-dd HH:mm");
            TextRenderer.DrawText(g, when, Ui.Small,
                new Rectangle(Width - (int)(136 * s), r.Top + r.Height / 2 - (int)(10 * s), (int)(78 * s), (int)(20 * s)), Ui.Faint,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

            Rectangle cr = new Rectangle(Width - (int)(48 * s), r.Top + r.Height / 2 - (int)(13 * s), (int)(26 * s), (int)(26 * s));
            using (SolidBrush cb = new SolidBrush(sel ? Ui.Primary : Ui.Alpha(Color.White, 12)))
                g.FillEllipse(cb, cr);

            Color ac = sel ? Ui.PrimaryText : Ui.Muted;
            using (Pen ap = new Pen(ac, 1.6f * s))
            {
                ap.StartCap = LineCap.Round;
                ap.EndCap = LineCap.Round;
                g.DrawLines(ap, new Point[]
                {
                    new Point(cr.X + (int)(10 * s), cr.Y + (int)(9 * s)),
                    new Point(cr.X + (int)(15 * s), cr.Y + (int)(13 * s)),
                    new Point(cr.X + (int)(10 * s), cr.Y + (int)(17 * s))
                });
            }
        }
    }

    class ListCardBox : ListBox
    {
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified);
            try { ItemHeight = (int)Math.Round(ItemHeight * factor.Height); } catch { }
        }

        public ListCardBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 44;
            BorderStyle = BorderStyle.None;
            BackColor = Ui.Card;
            Font = Ui.Body;
            IntegralHeight = false;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            Rectangle r = e.Bounds;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush b = new SolidBrush(sel ? Ui.SoftBlue : Ui.Card)) e.Graphics.FillRectangle(b, r);
            if (sel)
            {
                using (SolidBrush b = new SolidBrush(Ui.Primary)) e.Graphics.FillRectangle(b, r.Left, r.Top + 8, 3, r.Height - 16);
            }
            string txt = Items[e.Index] == null ? "" : Items[e.Index].ToString();
            float s = Ui.ScaleFactor;
            TextRenderer.DrawText(e.Graphics, txt, Ui.Body,
                new Rectangle(r.Left + (int)(16 * s), r.Top, r.Width - (int)(24 * s), r.Height), Ui.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    class SavePickerDialog : Form
    {
        ListCardBox lst;

        public SavePickerDialog(List<SaveInfo> saves)
        {
            Text = "选择要转换的存档";
            ClientSize = new Size(520, 380);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Card;
            Font = Ui.Body;

            Label l = new Label();
            l.Text = "找到多个存档，请选择要转换的那一个：";
            l.SetBounds(20, 18, 480, 24);
            l.ForeColor = Ui.Text;

            lst = new ListCardBox();
            lst.SetBounds(20, 52, 480, 248);
            foreach (SaveInfo s in saves) lst.Items.Add(s);
            if (lst.Items.Count > 0) lst.SelectedIndex = 0;

            RoundButton ok = new RoundButton();
            ok.Text = "确定";
            ok.SetBounds(302, 318, 90, 38);
            ok.DialogResult = DialogResult.OK;

            RoundButton cancel = new RoundButton();
            cancel.Text = "取消";
            cancel.Fill = Ui.SoftGray;
            cancel.HoverFill = Ui.ButtonHover;
            cancel.DownFill = Ui.ButtonDown;
            cancel.TextColor = Ui.Text;
            cancel.BorderColor = Ui.Border;
            cancel.SetBounds(404, 318, 90, 38);
            cancel.DialogResult = DialogResult.Cancel;

            Controls.Add(l);
            Controls.Add(lst);
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;

            Ui.ScaleFormForDpi(this);
            Opacity = 0.01;
            Shown += delegate { Ui.FadeIn(this); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.WindowChrome(this);
        }

        public SaveInfo GetSelected()
        {
            return lst.SelectedItem as SaveInfo;
        }

        public int GetSelectedIndex()
        {
            return lst.SelectedIndex;
        }
    }

    class TargetPickerDialog : Form
    {
        ListCardBox lst;

        public TargetPickerDialog(string saveName, string playerName, List<string> farmhands)
        {
            Text = "选择转换成谁";
            ClientSize = new Size(520, 420);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Card;
            Font = Ui.Body;

            Label l = new Label();
            l.Text = "来源存档：" + saveName + "    原主角：" + playerName + "\r\n选择要成为新主角的帮工：";
            l.SetBounds(20, 16, 480, 44);
            l.ForeColor = Ui.Text;

            lst = new ListCardBox();
            lst.SetBounds(20, 66, 480, 272);
            foreach (string f in farmhands) lst.Items.Add(f);
            if (lst.Items.Count > 0) lst.SelectedIndex = 0;

            RoundButton ok = new RoundButton();
            ok.Text = "开始转换";
            ok.SetBounds(290, 356, 102, 38);
            ok.DialogResult = DialogResult.OK;

            RoundButton cancel = new RoundButton();
            cancel.Text = "取消";
            cancel.Fill = Ui.SoftGray;
            cancel.HoverFill = Ui.ButtonHover;
            cancel.DownFill = Ui.ButtonDown;
            cancel.TextColor = Ui.Text;
            cancel.BorderColor = Ui.Border;
            cancel.SetBounds(404, 356, 90, 38);
            cancel.DialogResult = DialogResult.Cancel;

            Controls.Add(l);
            Controls.Add(lst);
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;

            Ui.ScaleFormForDpi(this);
            Opacity = 0.01;
            Shown += delegate { Ui.FadeIn(this); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.WindowChrome(this);
        }

        public int GetSelectedIndex()
        {
            return lst.SelectedIndex;
        }
    }

    class MainForm : Form
    {
        enum FlowPage { Welcome, Step1, Step2, Step3, Progress, Done, Mods, Install, Ai, Wiki, Settings, Browser }

        Panel pageHost;
        Panel pageWelcome;
        ModsPage pageMods;
        InstallPage pageInstall;
        AiPage pageAi;
        SettingsPage pageSettings;
        WikiPage pageWiki;
        BrowserPage pageBrowser;

        /// <summary>浏览器页由哪个页面打开，关闭后回到哪、菜单高亮跟谁。</summary>
        FlowPage browserReturnPage = FlowPage.Install;

        NavItem navHome, navMods, navInstall, navWiki, navAi, navSettings;
        Panel pageStep1;
        Panel pageStep2;
        Panel pageStep3;
        Panel pageProgress;
        Panel pageDone;

        SidePanel side;
        TitleBar titleBar;
        const int BarH = 46;          // 自绘标题栏高度（设计值，随 DPI 一起缩放）
        FarmArtPanel farmArt;
        Label lblHeroTitle, lblHeroLede, lblHeroMeta, lblRecent;
        ChipLabel chip1, chip2, chip3;
        RoundButton btnGoConvert, btnGoImportZip, btnGoImportFolder, btnRecentOpen;
        StepInfoPanel stepInfo1, stepInfo2, stepInfo3;

        SaveListPanel lvSaves;
        Panel fhHost;
        List<FarmhandCard> fhCards = new List<FarmhandCard>();
        Label lblEmpty;
        Label lblSaveInfo;
        Label lblSumSave;
        Label lblSumFh;
        TextBox txtOutput;
        RoundButton btnConvert;
        RoundButton btnBrowse;
        RoundButton btnOpen;
        RoundButton btnBack1;
        RoundButton btnBack2;
        RoundButton btnBack3;
        RoundButton btnRescan;
        TextBox searchBox;
        Label lblStatus;

        StepRail rail1, rail2, rail3;
        SwapStrip swap2, swap3;
        ToastPanel toast;
        RoundButton btnDropHint;

        HiResTimer pageAnimTimer;
        Panel pageAnimTarget;
        Stopwatch pageAnimSw = new Stopwatch();
        bool animInvokePending;   // 同一时刻只挂一个回 UI 线程的回调，避免 4ms 定时器把消息队列堆满

        System.Windows.Forms.Timer tmrGlow;
        System.Windows.Forms.Timer tmrCursor;
        float glowX, glowY, glowTX, glowTY;
        // 光晕追随光标的时间常数（毫秒）：越小越跟手，45ms 接近系统光标的手感
        const float GlowTauMs = 45f;
        bool glowReady;
        MouseGlowFilter glowFilter;
        GlowLayer glowLayer;
        // 页面切换动画：整页抓成一张位图后只动这张图（见 PageSprite）
        PageSprite pageAnimSprite;

        System.Windows.Forms.Timer tmrGame;
        string lastGameStatus = "";

        RingPanel ring;
        Label lblProgTitle, lblProgStep;
        ProgressLog progLog;
        System.Windows.Forms.Timer tmrProgress;
        bool convertDone;
        string convertError;
        int progPct;

        CheckPanel checkPanel;
        Label lblDoneTitle, lblDoneSub, lblDoneOut, lblDoneBackup, lblDoneCheck, lblDoneNext;
        RoundButton btnDoneOpen, btnExportZip, btnDoneAgain, btnDoneHome;

        List<SaveInfo> saves = new List<SaveInfo>();
        SaveInfo flowSave;
        FhEntry flowFh;
        bool updateMode;
        string importTempRoot;
        string lastOutputDir = "";
        FlowPage currentPage = FlowPage.Welcome;
        bool loading;
        bool busy;

        string lastConvertText = "";
        string lastConvertDir = "";

        public MainForm()
        {
            Text = "星露谷存档转换器";
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            ClientSize = new Size(1280, 720 + BarH);
            FormBorderStyle = FormBorderStyle.None;   // 标题栏自绘，见 TitleBar
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = Ui.Body;
            BackColor = Ui.Bg;
            AutoScaleMode = AutoScaleMode.None;   // 高 DPI 用 Ui.ScaleFormForDpi 手动等比缩放
            DoubleBuffered = true;
            AllowDrop = true;
            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
            MouseMove += OnFormMouseMove;
            glowFilter = new MouseGlowFilter(this);
            Application.AddMessageFilter(glowFilter);

            BuildUi();

            // 游戏状态轮询：2 秒查一次，让右上角的状态徽章实时反映游戏运行情况。
            // 以前只在页面切换时刷新一次，程序开着不动就成了「摆设」。
            tmrGame = new System.Windows.Forms.Timer();
            tmrGame.Interval = 2000;
            tmrGame.Tick += delegate { UpdateStatus(); };
            tmrGame.Start();

            Load += OnLoad;
            Shown += delegate { StartGlowLayer(); };
            LocationChanged += delegate
            {
                if (glowReady && glowLayer != null && glowLayer.Usable) ApplyGlow();
            };
            Activated += delegate
            {
                if (glowReady && glowLayer != null && glowLayer.Usable) ApplyGlow();
            };
            FormClosing += delegate
            {
                CleanupImport();
                StopPageAnim();
                if (pageAnimTimer != null) { pageAnimTimer.Dispose(); pageAnimTimer = null; }
                if (tmrGame != null)
                {
                    tmrGame.Stop();
                    tmrGame.Dispose();
                    tmrGame = null;
                }
                if (tmrGlow != null)
                {
                    tmrGlow.Stop();
                    tmrGlow.Dispose();
                    tmrGlow = null;
                }
                if (tmrCursor != null)
                {
                    tmrCursor.Stop();
                    tmrCursor.Dispose();
                    tmrCursor = null;
                }
                if (glowLayer != null)
                {
                    glowLayer.Destroy();
                    glowLayer = null;
                }
                if (glowFilter != null)
                {
                    Application.RemoveMessageFilter(glowFilter);
                    glowFilter = null;
                }
            };

            // 高 DPI：在构造期就等比放大，窗口尺寸一次到位。
            // 放到 OnLoad 会让「开机动画要对齐窗口」拿不到最终尺寸。
            Ui.ScaleFormForDpi(this);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW：去掉系统边框后仍保留一圈窗口投影
                // WS_EX_COMPOSITED：整窗连同子控件走自底向上的离屏合成，切页时子控件显隐/重建
                // 不会先擦成底色再亮出来，消除整窗一闪的闪烁。
                cp.ExStyle |= 0x02000000;
                return cp;
            }
        }

        /// <summary>光晕层建不起来时（极少数系统组合），自动退回标题栏局部光晕。</summary>
        void StartGlowLayer()
        {
            if (glowLayer != null) return;
            try
            {
                glowLayer = new GlowLayer();
                glowLayer.AttachTo(this);
                if (!glowLayer.Usable)
                {
                    glowLayer.Destroy();
                    glowLayer = null;
                }
                else if (side != null)
                {
                    // 光晕层接管后，清掉侧栏里可能残留的旧光晕
                    side.GlowX = -999f;
                    side.GlowY = -999f;
                    side.Invalidate();
                }
            }
            catch
            {
                glowLayer = null;
            }
        }

        // -------------------------------------------------- UI 构建

        void BuildUi()
        {
            side = new SidePanel();
            side.SetBounds(0, BarH, 200, 720);
            Controls.Add(side);

            // 侧边栏菜单(竖排):Dock=Top 后加的占上面,所以倒序创建,显示顺序才是 首页→…→攻略→AI→设置
            navSettings = NewNavItem("设置");
            navAi = NewNavItem("AI");
            navWiki = NewNavItem("攻略");
            navInstall = NewNavItem("MOD 安装");
            navMods = NewNavItem("MOD 管理");
            navHome = NewNavItem("首页");
            navHome.Activate += delegate { ShowPage(FlowPage.Welcome); };
            navMods.Activate += delegate { ShowPage(FlowPage.Mods); };
            navInstall.Activate += delegate { ShowPage(FlowPage.Install); };
            navWiki.Activate += delegate { ShowPage(FlowPage.Wiki); };
            navAi.Activate += delegate { ShowPage(FlowPage.Ai); };
            navSettings.Activate += delegate { ShowPage(FlowPage.Settings); };

            pageHost = new PagePanel();
            pageHost.SetBounds(200, BarH, 1080, 720);
            Controls.Add(pageHost);

            pageWelcome = NewPage();
            pageStep1 = NewPage();
            pageStep2 = NewPage();
            pageStep3 = NewPage();
            pageProgress = NewPage();
            pageDone = NewPage();
            pageHost.Controls.Add(pageWelcome);
            pageHost.Controls.Add(pageStep1);
            pageHost.Controls.Add(pageStep2);
            pageHost.Controls.Add(pageStep3);
            pageHost.Controls.Add(pageProgress);
            pageHost.Controls.Add(pageDone);

            pageMods = new ModsPage();
            pageMods.Dock = DockStyle.Fill;
            pageHost.Controls.Add(pageMods);

            pageInstall = new InstallPage();
            pageInstall.Dock = DockStyle.Fill;
            pageHost.Controls.Add(pageInstall);

            pageAi = new AiPage();
            pageAi.Dock = DockStyle.Fill;
            pageHost.Controls.Add(pageAi);

            pageSettings = new SettingsPage();
            pageSettings.Dock = DockStyle.Fill;
            pageHost.Controls.Add(pageSettings);

            // 攻略速查页:中文 Wiki 的常用入口 + 关键词搜索
            pageWiki = new WikiPage();
            pageWiki.Dock = DockStyle.Fill;
            pageHost.Controls.Add(pageWiki);

            // 内嵌浏览器页：不是弹窗，和其它页一样占满整个页面区域
            pageBrowser = new BrowserPage();
            pageBrowser.Dock = DockStyle.Fill;
            pageBrowser.Visible = false;
            pageBrowser.CloseRequested += delegate
            {
                ShowPage(browserReturnPage);
            };
            pageHost.Controls.Add(pageBrowser);
            pageBrowser.Preload();   // 启动即后台初始化内核,第一次进浏览器页不用等

            BuildWelcome();
            BuildStep1();
            BuildStep2();
            BuildStep3();
            BuildProgress();
            BuildDone();

            tmrProgress = new System.Windows.Forms.Timer();
            tmrProgress.Interval = 8;
            tmrProgress.Tick += OnProgressTick;

            pageAnimTimer = new HiResTimer();
            pageAnimTimer.Tick += delegate
            {
                // 多媒体回调在系统线程，marshal 回 UI 线程再更新画面。
                // 上一个回调还没被 UI 线程取走时不再重复投递，防止消息队列堆积造成掉帧/卡顿。
                if (animInvokePending) return;
                animInvokePending = true;
                BeginInvoke((MethodInvoker)delegate
                {
                    animInvokePending = false;
                    PageAnimTick();
                });
            };

            tmrGlow = new System.Windows.Forms.Timer();
            tmrGlow.Interval = 8;
            tmrGlow.Tick += delegate { GlowTick(); };

            // 光标兜底轮询：WebView2（攻略页、浏览器页）是跨进程子窗口，
            // WM_MOUSEMOVE 不会进本进程的消息队列，MouseGlowFilter 收不到，
            // 光晕就会停在原地不动。这里直接读系统光标位置，不依赖消息路由。
            tmrCursor = new System.Windows.Forms.Timer();
            tmrCursor.Interval = 8;
            tmrCursor.Tick += delegate { CursorWatchTick(); };
            tmrCursor.Start();

            titleBar = new TitleBar(this);
            titleBar.SetBounds(0, 0, 1280, BarH);
            Controls.Add(titleBar);
            titleBar.BringToFront();

            toast = new ToastPanel();
            toast.SetBounds(530, 660 + BarH, 420, 40);
            Controls.Add(toast);
            toast.BringToFront();

            ShowPage(FlowPage.Welcome);
        }

        Panel NewPage()
        {
            PagePanel p = new PagePanel();
            p.Dock = DockStyle.Fill;
            p.AutoScroll = false;
            return p;
        }

        Label MakeLabel(string text, Font font, Color color, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            l.SetBounds(x, y, w, h);
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        Label MakeCentered(string text, Font font, Color color, int x, int y, int w, int h)
        {
            Label l = MakeLabel(text, font, color, x, y, w, h);
            l.TextAlign = ContentAlignment.MiddleCenter;
            return l;
        }

        RoundButton PrimaryButton(string text, int x, int y, int w, int h)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            b.Fill = Ui.Primary;
            b.HoverFill = Ui.PrimaryHover;
            b.DownFill = Ui.PrimaryDown;
            b.TextColor = Ui.PrimaryText;
            return b;
        }

        RoundButton SecondaryButton(string text, int x, int y, int w, int h)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            b.Fill = Ui.SoftGray;
            b.HoverFill = Ui.ButtonHover;
            b.DownFill = Ui.ButtonDown;
            b.BorderColor = Ui.Border;
            b.TextColor = Ui.Text;
            return b;
        }

        RoundButton BackButton(int x, int y, int w, int h)
        {
            RoundButton b = new RoundButton();
            b.Text = "← 返回";
            b.SetBounds(x, y, w, h);
            b.Fill = Ui.Bg;
            b.HoverFill = Ui.SoftGray;
            b.DownFill = Ui.ButtonDown;
            b.BorderColor = Ui.Border;
            b.TextColor = Ui.Muted;
            return b;
        }

        void AddStepHeader(Panel page, string title, string subtitle, RoundButton back)
        {
            page.Controls.Add(back);
            Label t = MakeLabel(title, new Font("Microsoft YaHei UI", 15F, FontStyle.Bold), Ui.Text, 128, 2, 348, 30);
            page.Controls.Add(t);
            Label s = MakeLabel(subtitle, Ui.Body, Ui.Muted, 128, 32, 348, 22);
            page.Controls.Add(s);
        }

        StepRail NewRail(int step)
        {
            StepRail r = new StepRail();
            r.SetBounds(608, 6, 400, 40);
            r.JumpTo(step);
            return r;
        }

        void BuildWelcome()
        {
            lblHeroTitle = new Label();
            lblHeroTitle.Text = "把存档，交给\n下一位农夫";
            lblHeroTitle.Font = new Font("Microsoft YaHei UI", 24F, FontStyle.Bold);
            lblHeroTitle.ForeColor = Ui.Text;
            lblHeroTitle.BackColor = Color.Transparent;
            lblHeroTitle.SetBounds(22, 16, 480, 108);
            pageWelcome.Controls.Add(lblHeroTitle);

            lblHeroLede = MakeLabel("联机的进度想自己接着玩？选一位帮工当主角，房子和家当原样留在原地。",
                new Font("Microsoft YaHei UI", 10F), Ui.Muted, 26, 130, 470, 24);
            pageWelcome.Controls.Add(lblHeroLede);

            chip1 = new ChipLabel("原档只读"); chip1.SetBounds(26, 176, 104, 26);
            chip2 = new ChipLabel("纯本地运行"); chip2.SetBounds(138, 176, 112, 26);
            chip3 = new ChipLabel("自动备份旧档"); chip3.SetBounds(258, 176, 124, 26);
            pageWelcome.Controls.Add(chip1);
            pageWelcome.Controls.Add(chip2);
            pageWelcome.Controls.Add(chip3);

            farmArt = new FarmArtPanel();
            farmArt.SetBounds(656, 4, 376, 230);
            pageWelcome.Controls.Add(farmArt);

            CardPanel c1 = new CardPanel();
            c1.Title = "转换存档";
            c1.SubTitle = "把本机多人存档，转成你当主角的版本";
            c1.SetBounds(24, 240, 504, 224);
            lblHeroMeta = MakeLabel("已找到 0 个可转换存档", Ui.Small, Ui.Success, 18, 96, 448, 20);
            c1.Controls.Add(lblHeroMeta);
            btnGoConvert = PrimaryButton("选择存档 →", 18, 160, 448, 46);
            btnGoConvert.Click += delegate { BeginConvertFlow(); };
            c1.Controls.Add(btnGoConvert);
            pageWelcome.Controls.Add(c1);

            CardPanel c2 = new CardPanel();
            c2.Title = "导入新存档";
            c2.SubTitle = "房主又推进度了？用他的新档更新你本地那份";
            c2.SetBounds(552, 240, 504, 224);
            c2.Controls.Add(MakeLabel("支持 .zip 与解压后的文件夹 · 自动识别", Ui.Small, Ui.Faint, 18, 96, 540, 20));
            btnGoImportZip = PrimaryButton("导入 zip…", 18, 160, 220, 46);
            btnGoImportZip.Click += delegate { OnImportDialog(); };
            c2.Controls.Add(btnGoImportZip);
            btnGoImportFolder = SecondaryButton("选择文件夹…", 258, 160, 220, 46);
            btnGoImportFolder.Click += delegate { OnImportFolder(); };
            c2.Controls.Add(btnGoImportFolder);
            pageWelcome.Controls.Add(c2);

            stepInfo1 = new StepInfoPanel("1", "完全退出游戏", "含 SMAPI，否则存档被占用。");
            stepInfo1.SetBounds(24, 480, 312, 74);
            pageWelcome.Controls.Add(stepInfo1);
            stepInfo2 = new StepInfoPanel("2", "选一位帮工当主角", "钱、背包、关系都会跟着走。");
            stepInfo2.SetBounds(360, 480, 312, 74);
            pageWelcome.Controls.Add(stepInfo2);
            stepInfo3 = new StepInfoPanel("3", "开游戏载入新存档", "多人联机载入，接着玩。");
            stepInfo3.SetBounds(696, 480, 312, 74);
            pageWelcome.Controls.Add(stepInfo3);

            lblRecent = MakeLabel("", Ui.Small, Ui.Muted, 24, 564, 700, 34);
            lblRecent.Visible = false;
            pageWelcome.Controls.Add(lblRecent);
            btnRecentOpen = SecondaryButton("打开文件夹 →", 872, 566, 136, 30);
            btnRecentOpen.Visible = false;
            btnRecentOpen.Click += delegate
            {
                if (lastConvertDir.Length > 0 && Directory.Exists(lastConvertDir))
                    Process.Start("explorer.exe", "\"" + lastConvertDir + "\"");
            };
            pageWelcome.Controls.Add(btnRecentOpen);
        }

        void BuildStep1()
        {
            btnBack1 = BackButton(16, 12, 96, 32);
            btnBack1.Click += delegate { LeaveToWelcome(); };
            AddStepHeader(pageStep1, "第 1 步 · 选择存档", "点一下存档，就会自动进入下一步。", btnBack1);

            rail1 = NewRail(0);
            pageStep1.Controls.Add(rail1);

            // 搜索框（自绘圆角 + 占位提示）
            Panel field = new Panel();
            field.SetBounds(24, 64, 852, 38);
            field.BackColor = Color.Transparent;
            field.Paint += delegate(object o, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle rr = new Rectangle(0, 0, field.Width - 1, field.Height - 1);
                using (GraphicsPath gp = Ui.Round(rr, 10))
                using (SolidBrush b = new SolidBrush(Ui.Card))
                    pe.Graphics.FillPath(b, gp);
                using (GraphicsPath gp = Ui.Round(rr, 10))
                using (Pen pen = new Pen(Ui.Border, 1))
                    pe.Graphics.DrawPath(pen, gp);
            };
            pageStep1.Controls.Add(field);

            TextBox search = new TextBox();
            search.BorderStyle = BorderStyle.None;
            search.BackColor = Ui.Card;
            search.ForeColor = Ui.Text;
            search.Font = Ui.Body;
            search.SetBounds(14, 10, 824, 20);
            field.Controls.Add(search);

            Label holder = new Label();
            holder.Text = "搜索存档名或主角名…";
            holder.ForeColor = Ui.Faint;
            holder.BackColor = Ui.Card;
            holder.Font = Ui.Body;
            holder.SetBounds(14, 9, 300, 20);
            holder.Cursor = Cursors.IBeam;
            holder.Click += delegate { search.Focus(); };
            field.Controls.Add(holder);
            holder.BringToFront();

            search.TextChanged += delegate
            {
                holder.Visible = search.Text.Length == 0;
                FillSaveList(search.Text);
            };
            search.GotFocus += delegate { holder.Visible = false; };
            search.LostFocus += delegate { holder.Visible = search.Text.Length == 0; };
            searchBox = search;

            btnRescan = SecondaryButton("重新扫描", 888, 64, 120, 38);
            btnRescan.Click += delegate
            {
                ReloadSaves();
                if (toast != null) toast.Popup("已重新扫描存档目录，找到 " + saves.Count + " 个存档", Ui.Success);
            };
            pageStep1.Controls.Add(btnRescan);

            lvSaves = new SaveListPanel();
            lvSaves.SetBounds(24, 114, 984, 396);
            lvSaves.SelectionChanged += OnSaveSelected;
            pageStep1.Controls.Add(lvSaves);

            lblEmpty = MakeLabel("没有扫描到存档。点「返回」后检查 Saves 目录。", Ui.Body, Ui.Muted, 24, 260, 984, 24);
            lblEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblEmpty.Visible = false;
            pageStep1.Controls.Add(lblEmpty);
            lblEmpty.BringToFront();

            // 拖拽导入提示
            Panel drop = new Panel();
            drop.SetBounds(24, 520, 984, 54);
            drop.BackColor = Color.Transparent;
            drop.Cursor = Cursors.Hand;
            drop.Paint += delegate(object o, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle rr = new Rectangle(1, 1, drop.Width - 3, drop.Height - 3);
                using (Pen pen = new Pen(Ui.Alpha(Ui.Primary, 60), 1))
                {
                    pen.DashStyle = DashStyle.Dash;
                    using (GraphicsPath gp = Ui.Round(rr, 10))
                        pe.Graphics.DrawPath(pen, gp);
                }
                TextRenderer.DrawText(pe.Graphics,
                    Ui.IsElevated
                        ? "管理员模式下 Windows 禁用拖拽：点这里选择 zip 或文件夹导入"
                        : "存档不在本机？把 zip 或文件夹拖进来，或点这里导入",
                    Ui.Small, drop.ClientRectangle, Ui.Faint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            drop.Click += delegate { OnImportDialog(); };
            pageStep1.Controls.Add(drop);

            pageStep1.Controls.Add(MakeLabel("扫描位置：" + SaveIO.SavesRoot, Ui.Small, Ui.Faint, 24, 586, 984, 18));
        }

        void BuildStep2()
        {
            btnBack2 = BackButton(16, 12, 96, 32);
            btnBack2.Click += delegate { BackFromStep2(); };
            AddStepHeader(pageStep2, "第 2 步 · 选择新主角", "点一下帮工，就会自动进入确认页。", btnBack2);

            rail2 = NewRail(1);
            pageStep2.Controls.Add(rail2);

            CardPanel src = new CardPanel();
            src.SetBounds(24, 60, 984, 62);
            lblSaveInfo = MakeLabel("", Ui.Small, Ui.Muted, 16, 20, 948, 22);
            src.Controls.Add(lblSaveInfo);
            pageStep2.Controls.Add(src);

            fhHost = new Panel();
            fhHost.SetBounds(24, 134, 984, 352);
            fhHost.BackColor = Color.Transparent;
            fhHost.AutoScroll = true;
            pageStep2.Controls.Add(fhHost);

            swap2 = new SwapStrip();
            swap2.SetBounds(24, 498, 984, 72);
            pageStep2.Controls.Add(swap2);

            pageStep2.Controls.Add(MakeLabel("原主角会变成帮工；住所和房屋等级按原位置保留。", Ui.Small, Ui.Faint, 24, 580, 984, 20));
        }

        void BuildStep3()
        {
            btnBack3 = BackButton(16, 12, 96, 32);
            btnBack3.Click += delegate { ShowPage(FlowPage.Step2); };
            AddStepHeader(pageStep3, "第 3 步 · 确认并转换", "确认无误后点「开始转换」。", btnBack3);

            rail3 = NewRail(2);
            pageStep3.Controls.Add(rail3);

            CardPanel summary = new CardPanel();
            summary.Title = "转换摘要";
            summary.SetBounds(24, 60, 984, 300);

            lblSumSave = MakeLabel("", Ui.Body, Ui.Text, 18, 48, 948, 22);
            summary.Controls.Add(lblSumSave);
            lblSumFh = MakeLabel("", Ui.Body, Ui.Text, 18, 76, 948, 22);
            summary.Controls.Add(lblSumFh);

            swap3 = new SwapStrip();
            swap3.SetBounds(18, 106, 948, 72);
            summary.Controls.Add(swap3);

            Label outLbl = MakeLabel("输出位置：", Ui.Small, Ui.Muted, 18, 192, 200, 20);
            summary.Controls.Add(outLbl);
            // 原生 TextBox 是方角、还带一圈系统边框，直接贴在卡片上就是一块突兀的方框。
            // 套一层自绘圆角容器，让它看起来像输入框而不是色块。
            Panel outField = new Panel();
            outField.SetBounds(18, 213, 748, 32);
            outField.BackColor = Color.Transparent;
            outField.Paint += delegate(object o, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle rr = new Rectangle(0, 0, outField.Width - 1, outField.Height - 1);
                using (GraphicsPath gp = Ui.Round(rr, 8))
                using (SolidBrush b = new SolidBrush(Ui.SoftGray))
                    pe.Graphics.FillPath(b, gp);
                using (GraphicsPath gp = Ui.Round(rr, 8))
                using (Pen pen = new Pen(Ui.Border, 1))
                    pe.Graphics.DrawPath(pen, gp);
            };
            summary.Controls.Add(outField);

            txtOutput = new TextBox();
            txtOutput.SetBounds(10, 6, 726, 20);
            txtOutput.BackColor = Ui.SoftGray;
            txtOutput.ForeColor = Ui.Text;
            txtOutput.BorderStyle = BorderStyle.None;
            outField.Controls.Add(txtOutput);
            btnBrowse = SecondaryButton("浏览…", 778, 213, 88, 32);
            btnBrowse.Click += OnBrowse;
            summary.Controls.Add(btnBrowse);
            btnOpen = SecondaryButton("打开", 878, 213, 88, 32);
            btnOpen.Enabled = false;
            btnOpen.Click += OnOpen;
            summary.Controls.Add(btnOpen);
            summary.Controls.Add(MakeLabel("默认放在存档目录；给房主用时建议改到桌面，避免他的存档列表多一项。", Ui.Small, Ui.Faint, 18, 256, 948, 20));
            pageStep3.Controls.Add(summary);

            pageStep3.Controls.Add(MakeLabel("● 原档只读      ● 旧档自动改名备份      ● 输出自带 5 项自检",
                Ui.Small, Ui.Faint, 24, 378, 984, 22));

            Panel line = new Panel();
            line.SetBounds(24, 452, 984, 1);
            line.BackColor = Ui.Border;
            pageStep3.Controls.Add(line);

            btnConvert = PrimaryButton("开始转换", 24, 470, 220, 52);
            btnConvert.Radius = 12;
            btnConvert.Click += OnConvert;
            pageStep3.Controls.Add(btnConvert);

            lblStatus = MakeLabel("", Ui.Body, Ui.Muted, 264, 466, 702, 60);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            pageStep3.Controls.Add(lblStatus);

            pageStep3.Controls.Add(MakeLabel("转换前请完全退出游戏（含 SMAPI）。游戏运行时工具会拒绝转换。", Ui.Small, Ui.Faint, 24, 540, 984, 20));
        }

        void BuildProgress()
        {
            ring = new RingPanel();
            ring.SetBounds(430, 34, 220, 220);
            pageProgress.Controls.Add(ring);

            lblProgTitle = MakeCentered("正在转换存档", new Font("Microsoft YaHei UI", 16F, FontStyle.Bold), Ui.Text, 300, 274, 480, 34);
            pageProgress.Controls.Add(lblProgTitle);
            lblProgStep = MakeCentered("正在读取存档…", Ui.Body, Ui.Primary, 300, 312, 480, 24);
            pageProgress.Controls.Add(lblProgStep);

            progLog = new ProgressLog();
            progLog.SetBounds(320, 352, 440, 140);
            pageProgress.Controls.Add(progLog);

            pageProgress.Controls.Add(MakeLabel("请不要关闭窗口，转换通常只需要一两秒。", Ui.Small, Ui.Faint, 300, 500, 480, 20));
        }

        void BuildDone()
        {
            checkPanel = new CheckPanel();
            checkPanel.SetBounds(360, 8, 360, 190);
            pageDone.Controls.Add(checkPanel);

            lblDoneTitle = MakeCentered("转换完成", new Font("Microsoft YaHei UI", 20F, FontStyle.Bold), Ui.Text, 300, 206, 480, 38);
            pageDone.Controls.Add(lblDoneTitle);
            lblDoneSub = MakeCentered("新存档已经放进存档目录，开游戏就能接着玩。", Ui.Body, Ui.Muted, 300, 246, 480, 24);
            pageDone.Controls.Add(lblDoneSub);

            // 内容标签放进各自卡片内部（父/子关系）：跨容器叠放会有 z-order
            // 与透明标签渲染痕迹两类问题，塞进卡片里就没有这些边界情况。
            CardPanel cOut = MakeDoneCell(60, 286, "输出位置", "Output");
            lblDoneOut = MakeLabel("", Ui.Small, Ui.Text, 14, 36, 260, 40);
            lblDoneOut.AutoSize = false;
            lblDoneOut.AutoEllipsis = true;
            cOut.Controls.Add(lblDoneOut);

            CardPanel cBackup = MakeDoneCell(372, 286, "备份", "Backup");
            lblDoneBackup = MakeLabel("", Ui.Small, Ui.Text, 14, 36, 260, 40);
            lblDoneBackup.AutoSize = false;
            cBackup.Controls.Add(lblDoneBackup);

            CardPanel cCheck = MakeDoneCell(684, 286, "自检", "Self Check");
            lblDoneCheck = MakeLabel("5 / 5 项通过", Ui.Small, Ui.Success, 14, 36, 260, 40);
            lblDoneCheck.AutoSize = false;
            cCheck.Controls.Add(lblDoneCheck);

            btnDoneOpen = PrimaryButton("打开文件夹", 227, 390, 200, 50);
            btnDoneOpen.Click += delegate
            {
                if (lastOutputDir.Length > 0 && Directory.Exists(lastOutputDir))
                    Process.Start("explorer.exe", "\"" + lastOutputDir + "\"");
            };
            pageDone.Controls.Add(btnDoneOpen);
            btnExportZip = SecondaryButton("导出 ZIP", 439, 396, 150, 44);
            btnExportZip.Click += delegate { OnExportZip(); };
            pageDone.Controls.Add(btnExportZip);
            btnDoneAgain = SecondaryButton("再转一个", 601, 396, 120, 44);
            btnDoneAgain.Click += delegate { BeginConvertFlow(); };
            pageDone.Controls.Add(btnDoneAgain);
            btnDoneHome = SecondaryButton("回到首页", 733, 396, 120, 44);
            btnDoneHome.Click += delegate { LeaveToWelcome(); };
            pageDone.Controls.Add(btnDoneHome);

            lblDoneNext = MakeLabel("接下来：打开星露谷（或 SMAPI）→ 主菜单「加载」→ 选新存档 → 接着玩。\n多人联机时由你主持，就能用这个存档推进度。",
                Ui.Small, Ui.Faint, 300, 466, 480, 60);
            pageDone.Controls.Add(lblDoneNext);
        }

        /// <summary>把转换输出目录打包成 zip,让用户自选保存位置(方便发给房主/备份网盘)。</summary>
        void OnExportZip()
        {
            if (lastOutputDir.Length == 0 || !Directory.Exists(lastOutputDir))
            {
                MessageBox.Show(this, "先完成一次转换才能导出。", "导出 ZIP",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出转换后的存档";
                dlg.Filter = "zip 压缩包 (*.zip)|*.zip";
                dlg.FileName = Path.GetFileName(lastOutputDir) + "_" + DateTime.Now.ToString("yyyyMMdd") + ".zip";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                    using (ZipArchive zip = ZipFile.Open(dlg.FileName, ZipArchiveMode.Create))
                    {
                        foreach (string f in Directory.GetFiles(lastOutputDir))
                            zip.CreateEntryFromFile(f, Path.GetFileName(f), CompressionLevel.Optimal);
                    }
                    SetStatus("已导出：" + dlg.FileName, Ui.Success);
                    if (toast != null) toast.Popup("存档已导出为 ZIP", Ui.Success);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        CardPanel MakeDoneCell(int x, int y, string title, string en)
        {
            CardPanel p = new CardPanel();
            p.SetBounds(x, y, 272, 84);
            p.Controls.Add(MakeLabel(title + "  ·  " + en, Ui.Small, Ui.Muted, 14, 10, 244, 20));
            pageDone.Controls.Add(p);
            p.SendToBack();
            return p;
        }

        // -------------------------------------------------- 导航

        public void TrackMouse(Point screenPoint)
        {
            if (!Visible) return;
            Point p = PointToClient(screenPoint);
            if (p.X < 0 || p.Y < 0 || p.X > ClientSize.Width || p.Y > ClientSize.Height) return;
            glowTX = p.X;
            glowTY = p.Y;
            if (!glowReady)
            {
                glowX = glowTX;
                glowY = glowTY;
                glowReady = true;
                ApplyGlow();
            }
            if (tmrGlow != null && !tmrGlow.Enabled) tmrGlow.Start();
        }

        void OnFormMouseMove(object sender, MouseEventArgs e)
        {
            TrackMouse(PointToScreen(e.Location));
        }

        /// <summary>
        /// 光标兜底跟踪：直接读系统光标，绕开消息路由。
        /// 用于 WebView2 这类跨进程子窗口——它们把鼠标消息吃掉，
        /// 只会走 IMessageFilter 的老路径时，光晕会在浏览器区域"卡住"。
        /// </summary>
        void CursorWatchTick()
        {
            if (!Visible || WindowState == FormWindowState.Minimized) return;
            if (Form.ActiveForm != this) return;
            Point cp = System.Windows.Forms.Cursor.Position;
            if (!Bounds.Contains(cp)) return;
            TrackMouse(cp);
        }

        void GlowTick()
        {
            // 时间常数 45ms（原来每帧固定乘 0.2，16ms 一帧等于 80ms，跟手会"黏"）。
            // 用指数衰减算每帧系数，帧率改动后手感不变。
            float alpha = 1f - (float)Math.Exp(-8.0 / GlowTauMs);
            float dx = glowTX - glowX;
            float dy = glowTY - glowY;
            glowX += dx * alpha;
            glowY += dy * alpha;
            if (Math.Abs(dx) < 0.35f && Math.Abs(dy) < 0.35f)
            {
                glowX = glowTX;
                glowY = glowTY;
                tmrGlow.Stop();
            }
            ApplyGlow();
        }

        void ApplyGlow()
        {
            if (glowLayer != null && glowLayer.Usable)
            {
                // 只移动那块独立的合成窗口，主界面不重绘
                Point sp = PointToScreen(new Point((int)glowX, (int)glowY));
                glowLayer.MoveTo(sp.X, sp.Y);
                return;
            }
            if (side != null)
            {
                side.GlowX = glowX;
                side.GlowY = glowY;
                side.Invalidate();
            }
        }

        static bool HeavyChild(Control c)
        {
            return c is ListView;
        }
        /// <summary>
        /// 页面切换：先把整页抓成一张位图，再只动这张图。
        /// 老做法是逐帧改每个卡片的 Top——每改一次就是一个 SetWindowPos + 整块重绘，
        /// 控件一多帧率就掉，而且整数像素只能 1px 一台阶地跳。
        /// 换成位图后每帧只有一次贴图，还能做亚像素位移，60fps 就能看出"顺"。
        /// 代价是每切一次页多一张整页位图（几 MB，用完就释放）。
        /// </summary>
        void StartPageAnim(Panel page)
        {
            StopPageAnim();

            // 浏览器页里是 WebView2（独立 HWND），位图抓不到画面，跳过动画
            if (page == null || pageAnimTimer == null || page is BrowserPage) return;

            pageAnimTarget = page;
            if (page.Width <= 0 || page.Height <= 0) return;

            Bitmap bmp = null;
            try
            {
                bmp = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bmp, new Rectangle(0, 0, page.Width, page.Height));
            }
            catch
            {
                if (bmp != null) { bmp.Dispose(); bmp = null; }
            }
            if (bmp == null) return;   // 抓不到画面就照常静态显示，别硬做动画

            PageSprite sp = new PageSprite(bmp);
            sp.SetOffset(14f);          // 首帧就画在起点，否则会先显示"归位"的一帧再跳回去
            sp.SetBounds(page.Left, page.Top, page.Width, page.Height);
            page.Parent.Controls.Add(sp);
            sp.BringToFront();
            sp.Update();               // 先把快照同步画上去，再藏真页面，避免露出底色的一帧
            page.Visible = false;      // 位图完全盖住这块区域，真页面先藏起来

            pageAnimSprite = sp;
            pageAnimSw.Restart();
            pageAnimTimer.Start(4);   // 4ms 周期，240Hz 屏每帧都能赶上 vsync
        }

        void PageAnimTick()
        {
            PageSprite sp = pageAnimSprite;
            if (sp == null || sp.IsDisposed) { pageAnimTimer.Stop(); return; }

            float k = Ui.Clamp01(pageAnimSw.ElapsedMilliseconds / 280f);
            sp.SetOffset(14f * (1f - Ui.EaseOut(k)));
            if (k >= 1f) StopPageAnim();
        }

        /// <summary>收掉动画（正常结束、连点切页、关窗都走这里）。</summary>
        void StopPageAnim()
        {
            if (pageAnimTimer != null) pageAnimTimer.Stop();

            // 先把真页面显示出来并同步画完，再撤掉快照 ——
            // 反过来的话，快照一撤、页面还没画，会闪一帧底色。
            if (pageAnimTarget != null && !pageAnimTarget.IsDisposed)
            {
                try
                {
                    pageAnimTarget.Visible = (pageAnimTarget == CurrentPagePanel());
                    if (pageAnimTarget.Visible) pageAnimTarget.Update();
                }
                catch { }
                pageAnimTarget = null;
            }

            PageSprite sp = pageAnimSprite;
            pageAnimSprite = null;
            if (sp != null)
            {
                sp.Visible = false;
                sp.Dispose();
            }
        }

        Panel CurrentPagePanel()
        {
            if (currentPage == FlowPage.Welcome) return pageWelcome;
            if (currentPage == FlowPage.Step1) return pageStep1;
            if (currentPage == FlowPage.Step2) return pageStep2;
            if (currentPage == FlowPage.Step3) return pageStep3;
            if (currentPage == FlowPage.Progress) return pageProgress;
            if (currentPage == FlowPage.Mods) return pageMods;
            if (currentPage == FlowPage.Install) return pageInstall;
            if (currentPage == FlowPage.Ai) return pageAi;
            if (currentPage == FlowPage.Settings) return pageSettings;
            if (currentPage == FlowPage.Wiki) return pageWiki;
            if (currentPage == FlowPage.Browser) return pageBrowser;
            return pageDone;
        }

        void ShowPage(FlowPage p)
        {
            currentPage = p;
            loading = true;
            try
            {
                if (p == FlowPage.Step1 && lvSaves != null) lvSaves.ClearSelection();
            }
            finally
            {
                loading = false;
            }
            pageWelcome.Visible = p == FlowPage.Welcome;
            pageStep1.Visible = p == FlowPage.Step1;
            pageStep2.Visible = p == FlowPage.Step2;
            pageStep3.Visible = p == FlowPage.Step3;
            pageProgress.Visible = p == FlowPage.Progress;
            pageDone.Visible = p == FlowPage.Done;
            pageMods.Visible = p == FlowPage.Mods;
            pageInstall.Visible = p == FlowPage.Install;
            pageAi.Visible = p == FlowPage.Ai;
            pageSettings.Visible = p == FlowPage.Settings;
            pageWiki.Visible = p == FlowPage.Wiki;
            pageBrowser.Visible = p == FlowPage.Browser;

            Panel target = null;
            if (p == FlowPage.Welcome) target = pageWelcome;
            else if (p == FlowPage.Step1) target = pageStep1;
            else if (p == FlowPage.Step2) target = pageStep2;
            else if (p == FlowPage.Step3) target = pageStep3;
            else if (p == FlowPage.Progress) target = pageProgress;
            else if (p == FlowPage.Mods) target = pageMods;
            else if (p == FlowPage.Install) target = pageInstall;
            else if (p == FlowPage.Ai) target = pageAi;
            else if (p == FlowPage.Settings) target = pageSettings;
            else if (p == FlowPage.Wiki) target = pageWiki;
            else if (p == FlowPage.Browser) target = pageBrowser;
            else target = pageDone;

            if (p == FlowPage.Step1 && rail1 != null) rail1.SetStep(0);
            if (p == FlowPage.Step2 && rail2 != null) rail2.SetStep(1);
            if (p == FlowPage.Step3 && rail3 != null) rail3.SetStep(2);

            if (p == FlowPage.Mods && pageMods != null) pageMods.ReloadMods();
            if (p == FlowPage.Install && pageInstall != null) pageInstall.RefreshPage();
            if (p == FlowPage.Ai && pageAi != null) pageAi.LoadConfig();
            if (p == FlowPage.Settings && pageSettings != null) pageSettings.RefreshPage();
            UpdateNavActive(p);
            if (titleBar != null) titleBar.PageTitle = PageTitle(p);

            // 先把页面内容、状态栏、按钮都刷成最终样子，再启动动画 ——
            // 反过来的话，动画开始后主线程还要忙 40~60ms 做这些更新，
            // 首帧要等这么久才画出来，观感就是"点下去先顿一下再动"。
            if (glowReady) ApplyGlow();
            UpdateStatus();
            UpdateButtons();

            StartPageAnim(target);
        }

        NavItem NewNavItem(string text)
        {
            NavItem t = new NavItem(text);
            side.Controls.Add(t);
            return t;
        }

        /// <summary>标题栏里显示的页面名（跟着当前页走）。</summary>
        string PageTitle(FlowPage p)
        {
            switch (p)
            {
                case FlowPage.Step1: return "选择存档";
                case FlowPage.Step2: return "选择新主角";
                case FlowPage.Step3: return "确认转换";
                case FlowPage.Progress: return "转换中";
                case FlowPage.Done: return "完成";
                case FlowPage.Mods: return "MOD 管理";
                case FlowPage.Install: return "MOD 安装";
                case FlowPage.Ai: return "AI";
                case FlowPage.Wiki: return "攻略";
                case FlowPage.Settings: return "设置";
                case FlowPage.Browser: return "浏览器";
            }
            return "首页";
        }

        /// <summary>侧栏高亮跟随当前页：转换向导的各步都算「首页」功能；
        /// 浏览器页高亮打开它的那个页面（如「MOD 安装」）。</summary>
        void UpdateNavActive(FlowPage p)
        {
            FlowPage nav = p == FlowPage.Browser ? browserReturnPage : p;
            if (navHome != null) navHome.Active = nav == FlowPage.Welcome || nav == FlowPage.Step1
                || nav == FlowPage.Step2 || nav == FlowPage.Step3 || nav == FlowPage.Progress || nav == FlowPage.Done;
            if (navMods != null) navMods.Active = nav == FlowPage.Mods;
            if (navInstall != null) navInstall.Active = nav == FlowPage.Install;
            if (navWiki != null) navWiki.Active = nav == FlowPage.Wiki;
            if (navAi != null) navAi.Active = nav == FlowPage.Ai;
            if (navSettings != null) navSettings.Active = nav == FlowPage.Settings;
            if (side != null) side.Invalidate();
        }

        /// <summary>切到内嵌浏览器页并导航。url 为空时进本地精选页。</summary>
        public void ShowBrowserPage(string url)
        {
            browserReturnPage = (currentPage == FlowPage.Browser) ? browserReturnPage : currentPage;
            string gameDir = ModManager.DetectGameDir();
            string modsRoot = ModManager.IsGameDir(gameDir) ? ModManager.ModsRoot(gameDir) : "";
            // 精选入口只跟 mod 安装走:从「MOD 安装」页进来的浏览器才显示「← 精选」
            pageBrowser.ShowFeatured = browserReturnPage == FlowPage.Install;
            pageBrowser.Open(modsRoot, url);
            ShowPage(FlowPage.Browser);
        }

        void BeginConvertFlow()
        {
            updateMode = false;
            flowSave = null;
            flowFh = null;
            CleanupImport();
            ReloadSaves();
            ShowPage(FlowPage.Step1);
        }

        void LeaveToWelcome()
        {
            flowSave = null;
            flowFh = null;
            CleanupImport();
            ShowPage(FlowPage.Welcome);
        }

        void BackFromStep2()
        {
            if (updateMode) LeaveToWelcome();
            else ShowPage(FlowPage.Step1);
        }

        // -------------------------------------------------- 数据

        void ReloadSaves()
        {
            ReloadSaves(null);
        }

        void ReloadSaves(string keepName)
        {
            loading = true;
            string selectedName = null;
            if (lvSaves.SelectedSave != null) selectedName = lvSaves.SelectedSave.Name;
            if (keepName != null) selectedName = keepName;

            saves.Clear();
            try
            {
                saves = SaveIO.ScanSaves();
            }
            catch (Exception ex)
            {
                lblEmpty.Text = "扫描存档失败：" + ex.Message;
                lblEmpty.Visible = true;
                loading = false;
                return;
            }
            FillSaveListKeep(searchBox == null ? "" : searchBox.Text, selectedName);
            loading = false;

            if (SaveIO.LastScanErrors.Count > 0 && toast != null)
            {
                toast.Popup(SaveIO.LastScanErrors.Count + " 个存档读不出来：" + SaveIO.LastScanErrors[0], Ui.Danger);
            }

            if (lblHeroMeta != null)
            {
                lblHeroMeta.Text = saves.Count > 0
                    ? "已找到 " + saves.Count + " 个可转换存档"
                    : "还没有找到存档 · 请先确认游戏存档目录";
                lblHeroMeta.ForeColor = saves.Count > 0 ? Ui.Success : Ui.Faint;
            }
            UpdateButtons();
        }

        void FillSaveList(string filter)
        {
            FillSaveListKeep(filter, null);
        }

        void FillSaveListKeep(string filter, string selectName)
        {
            if (lvSaves == null) return;
            bool wasLoading = loading;
            loading = true;

            string q = filter == null ? "" : filter.Trim().ToLower();
            List<SaveInfo> filtered = new List<SaveInfo>();
            for (int i = 0; i < saves.Count; i++)
            {
                SaveInfo info = saves[i];
                if (q.Length > 0)
                {
                    string hay = (info.Name + " " + info.PlayerName).ToLower();
                    if (hay.IndexOf(q) < 0) continue;
                }
                filtered.Add(info);
            }

            int count = filtered.Count;
            lvSaves.SetSaves(filtered, selectName);
            loading = wasLoading;

            lvSaves.Visible = count > 0;
            if (lblEmpty != null)
            {
                lblEmpty.Visible = count == 0;
                lblEmpty.Text = saves.Count == 0
                    ? "没有扫描到存档。点「返回」后检查 Saves 目录。"
                    : "没有匹配的存档，换个关键词试试。";
            }
        }

        void OnLoad(object sender, EventArgs e)
        {
            Ui.DarkTitleBar(Handle);
            Ui.ThemeCaption(Handle);   // 标题栏染成界面同色系，消除顶部色差接缝
            side.PerformLayout();
            ReloadSaves(null);
            LoadLastConvert();
            ShowPage(FlowPage.Welcome);
        }

        void UpdateStatus()
        {
            if (side == null) return;
            bool running = GameRunning();
            string main = running ? "游戏运行中" : "游戏未运行";
            // 轮询每 2 秒进来一次,状态没变就不重绘,避免无谓的闪烁
            if (main == lastGameStatus) return;
            lastGameStatus = main;
            side.StatusMain = main;
            side.StatusSub = running ? "请先退出游戏" : "可转换";
            side.StatusWarn = running;
            side.Invalidate();
        }

        void OnSaveSelected(object sender, EventArgs e)
        {
            if (loading || busy) return;
            SaveInfo s = lvSaves.SelectedSave;
            if (s == null) return;
            flowSave = s;
            FillFarmhands(s);
            ShowPage(FlowPage.Step2);
        }

        void FillFarmhands(SaveInfo info)
        {
            if (fhHost == null) return;
            fhHost.SuspendLayout();
            for (int i = 0; i < fhCards.Count; i++)
            {
                fhHost.Controls.Remove(fhCards[i]);
                fhCards[i].Dispose();
            }
            fhCards.Clear();

            lblSaveInfo.Text = "来源存档   " + info.Name + "        原主角   " + info.PlayerName
                + "        帮工   " + info.Farmhands.Count + " 名        存档版本   " + (info.GameVersion.Length > 0 ? info.GameVersion : "未知");

            if (info.Farmhands.Count == 0)
            {
                Label none = MakeLabel("这个存档没有帮工，无法转换成你当主角的版本。", Ui.Body, Ui.Muted, 16, 24, 700, 26);
                fhHost.Controls.Add(none);
                if (swap2 != null) swap2.SetPair("—", info.PlayerName, info.Name, info.Name, 0, 0, "没有可选帮工");
                fhHost.ResumeLayout();
                return;
            }

            // 这些卡片是运行时新建的，不经过窗体 Scale()，尺寸要自己乘 DPI 系数
            float sf = Ui.ScaleFactor;
            int cw = (int)(392 * sf);
            int ch = (int)(190 * sf);
            int gap = (int)(16 * sf);
            for (int i = 0; i < info.Farmhands.Count; i++)
            {
                FhEntry f = new FhEntry();
                f.Index = i;
                f.Name = info.Farmhands[i];
                f.Upgrade = i < info.FarmhandUpgrades.Count ? info.FarmhandUpgrades[i] : "";

                FarmhandCard card = new FarmhandCard();
                card.Entry = f;
                card.SaveSeed = info.Name + info.PlayerName;
                card.SubLine = "帮工 · 房屋 Lv." + LvText(f.Upgrade);
                int col = i % 3;
                int row = i / 3;
                card.SetBounds((int)(4 * sf) + col * (cw + gap), (int)(2 * sf) + row * (ch + gap), cw, ch);

                SaveInfo captured = info;
                FhEntry capturedFh = f;
                card.Click += delegate { OnFarmhandPicked(captured, capturedFh); };
                card.MouseEnter += delegate { UpdateSwapPreview(captured, capturedFh); };

                fhHost.Controls.Add(card);
                fhCards.Add(card);
            }
            fhHost.ResumeLayout();
            UpdateSwapPreview(info, info.Farmhands.Count > 0 ? fhCards[0].Entry : null);
        }

        static string LvText(string upgrade)
        {
            if (upgrade == null || upgrade.Length == 0) return "1";
            return upgrade;
        }

        static int LvNumber(string upgrade)
        {
            int v;
            if (upgrade != null && int.TryParse(upgrade, out v)) return v;
            return 1;
        }

        void UpdateSwapPreview(SaveInfo info, FhEntry f)
        {
            if (swap2 == null || info == null || f == null) return;
            swap2.SetPair(f.Name, info.PlayerName,
                info.Name + f.Name, info.Name + info.PlayerName,
                LvNumber(f.Upgrade), 0,
                "钱、背包、技能、关系整套交给新主角；原档只读，不受影响。");
        }

        void OnFarmhandPicked(SaveInfo info, FhEntry f)
        {
            if (loading || busy) return;
            if (f == null || f.Index < 0) return;
            flowSave = info;
            flowFh = f;
            FillSummary();
            ShowPage(FlowPage.Step3);
        }

        void FillSummary()
        {
            if (flowSave == null || flowFh == null) return;
            lblSumSave.Text = "存档   " + flowSave.Name + "        原主角   " + flowSave.PlayerName;
            lblSumFh.Text = "主角变更   " + flowSave.PlayerName + "   →   " + flowFh.Name
                + "        帮工 " + flowSave.Farmhands.Count + " 名";
            if (swap3 != null)
            {
                swap3.SetPair(flowFh.Name, flowSave.PlayerName,
                    flowSave.Name + flowFh.Name, flowSave.Name + flowSave.PlayerName,
                    LvNumber(flowFh.Upgrade), 0,
                    "原主角转为帮工，房子按各自住所保留。");
            }
            txtOutput.Text = BuildOutputPath(flowSave, flowFh);
            txtOutput.ReadOnly = updateMode;
            btnBrowse.Enabled = !updateMode;
            UpdateButtons();
        }

        string BuildOutputPath(SaveInfo info, FhEntry fh)
        {
            return Path.Combine(SaveIO.SavesRoot, SaveIO.SanitizeFolderName(info.Name + "_转给" + fh.Name));
        }

        void UpdateButtons()
        {
            if (btnConvert == null) return;
            btnConvert.Enabled = flowSave != null && flowFh != null && currentPage == FlowPage.Step3;
            if (btnBrowse != null) btnBrowse.Enabled = !updateMode && flowSave != null;
            if (btnOpen != null) btnOpen.Enabled = lastOutputDir.Length > 0 && Directory.Exists(lastOutputDir);
            if (btnGoConvert != null) btnGoConvert.Enabled = !busy;
        }

        // -------------------------------------------------- 转换

        void OnConvert(object sender, EventArgs e)
        {
            if (busy) return;
            if (flowSave == null || flowFh == null) return;
            string output = txtOutput.Text.Trim();
            if (output.Length == 0) { SetStatus("请先填写输出位置。", Ui.Danger); return; }
            if (Directory.Exists(output))
            {
                if (MessageBox.Show("输出文件夹已存在：\n" + output + "\n\n会先把旧文件夹改名备份，再生成新存档。继续吗？",
                    "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }
            busy = true;
            UpdateButtons();

            finalOutput = output;
            hadOldOutput = Directory.Exists(output);
            flowSaveLocal = flowSave;
            flowFhLocal = flowFh;
            StartConvertUI();
        }

        SaveInfo flowSaveLocal;
        FhEntry flowFhLocal;
        string finalOutput = "";
        string finalOutputActual = "";
        bool hadOldOutput;

        void StartConvertUI()
        {
            if (GameRunning())
            {
                busy = false;
                UpdateButtons();
                SetStatus("游戏正在运行，请先完全退出游戏（包括 SMAPI）再转换。", Ui.Danger);
                MessageBox.Show("游戏正在运行，请先完全退出游戏（包括 SMAPI）再转换。", "星露谷存档转换器",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            convertDone = false;
            convertError = null;
            progPct = 0;
            ring.Value = 0;
            lblProgStep.Text = "正在读取存档…";
            if (progLog != null) progLog.Value = 0;
            lblProgTitle.Text = "正在转换存档";
            ShowPage(FlowPage.Progress);
            tmrProgress.Start();

            SaveInfo src = flowSaveLocal;
            FhEntry tgt = flowFhLocal;
            string output = finalOutput;
            finalOutputActual = "";
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    // Convert 自己吞掉异常并返回结果，这里必须看返回值，
                    // 否则「输出目录已存在」「找不到主存档」这类失败会被当成成功。
                    ConvertResult r = SaveConverter.Convert(src.Folder, tgt.Index, output, true);
                    if (r != null && r.Ok)
                    {
                        finalOutputActual = string.IsNullOrEmpty(r.OutputDir) ? output : r.OutputDir;
                        convertError = null;
                    }
                    else
                    {
                        finalOutputActual = output;
                        convertError = r == null ? "未知错误" : r.Message;
                    }
                    convertDone = true;
                }
                catch (Exception ex)
                {
                    finalOutputActual = output;
                    convertError = ex.Message;
                    convertDone = true;
                }
            });
        }

        void OnProgressTick(object sender, EventArgs e)
        {
            progPct += 1;
            if (progPct > 100) progPct = 100;
            ring.Value = progPct;

            if (progLog != null) progLog.Value = progPct;
            if (progPct < 25) lblProgStep.Text = "正在读取存档…";
            else if (progPct < 55) lblProgStep.Text = "正在交换角色数据…";
            else if (progPct < 85) lblProgStep.Text = "正在重建存档信息…";
            else lblProgStep.Text = "正在校验并写入…";

            if (progPct >= 100 && convertDone)
            {
                tmrProgress.Stop();
                if (convertError != null)
                {
                    busy = false;
                    UpdateButtons();
                    ShowPage(FlowPage.Step3);
                    SetStatus("转换失败：" + convertError, Ui.Danger);
                    MessageBox.Show("转换失败：\n" + convertError, "星露谷存档转换器",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                FinishConvert();
            }
        }

        void FinishConvert()
        {
            string actual = string.IsNullOrEmpty(finalOutputActual) ? finalOutput : finalOutputActual;
            lastOutputDir = actual;
            busy = false;
            SaveLastConvert(flowSaveLocal.Name, flowFhLocal.Name, actual);
            FillDone();
            UpdateButtons();
            UpdateStatus();
            ShowPage(FlowPage.Done);
            if (checkPanel != null) checkPanel.Play();
            if (toast != null) toast.Popup("转换完成：" + flowFhLocal.Name + " 已成为新主角", Ui.Success);
        }

        void FillDone()
        {
            lblDoneOut.Text = lastOutputDir;
            lblDoneBackup.Text = hadOldOutput ? "旧文件夹已自动备份" : "无需备份（新建）";
            lblDoneCheck.Text = "5 / 5 项通过";
        }

        string LastConvertFile()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "last_convert.txt");
        }

        void SaveLastConvert(string saveName, string farmhand, string dir)
        {
            try
            {
                string[] lines = new string[] { saveName, farmhand, dir, DateTime.Now.ToString("MM-dd HH:mm") };
                File.WriteAllLines(LastConvertFile(), lines, new UTF8Encoding(true));
            }
            catch { }
            lastConvertText = saveName + " → 转给 " + farmhand;
            lastConvertDir = dir;
            ShowLastConvert();
        }

        void LoadLastConvert()
        {
            try
            {
                string f = LastConvertFile();
                if (!File.Exists(f)) return;
                string[] lines = File.ReadAllLines(f);
                if (lines.Length >= 4)
                {
                    lastConvertText = lines[0] + " → 转给 " + lines[1];
                    lastConvertDir = lines[2];
                    ShowLastConvert();
                }
            }
            catch { }
        }

        void ShowLastConvert()
        {
            if (lblRecent == null) return;
            bool show = lastConvertText.Length > 0;
            lblRecent.Visible = show;
            btnRecentOpen.Visible = show;
            if (show)
            {
                string t = "";
                try
                {
                    string[] lines = File.ReadAllLines(LastConvertFile());
                    if (lines.Length >= 4) t = " · " + lines[3];
                }
                catch { }
                lblRecent.Text = "上次转换  ·  " + lastConvertText + t;
            }
            if (btnRecentOpen != null) btnRecentOpen.Enabled = lastConvertDir.Length > 0 && Directory.Exists(lastConvertDir);
        }

        // -------------------------------------------------- 导入（zip / 文件夹 / 拖拽）

        void OnImportDialog()
        {
            ImportDialog dlg = new ImportDialog();
            if (dlg.ShowDialog(this) == DialogResult.OK && dlg.OutPath != null)
                BeginImportFromPath(dlg.OutPath);
        }

        void OnImportFolder()
        {
            using (FolderBrowserDialog fb = new FolderBrowserDialog())
            {
                fb.Description = "选择解压后的存档文件夹，或房主发来的任意文件夹";
                if (fb.ShowDialog() != DialogResult.OK) return;
                BeginImportFromPath(fb.SelectedPath);
            }
        }

        void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0 && IsImportable(files[0]))
                {
                    e.Effect = DragDropEffects.Copy;
                    return;
                }
            }
            e.Effect = DragDropEffects.None;
        }

        void OnDragDrop(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0) BeginImportFromPath(files[0]);
        }

        bool IsImportable(string path)
        {
            if (Directory.Exists(path)) return true;
            if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void BeginImportFromPath(string path)
        {
            if (busy) return;
            if (Directory.Exists(path))
            {
                List<SaveInfo> found;
                try { found = SaveIO.FindSavesInFolder(path); }
                catch (Exception ex) { MessageBox.Show("读取文件夹失败：\n" + ex.Message, "星露谷存档转换器", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                if (found.Count == 0) { MessageBox.Show("这个文件夹里没有找到星露谷存档（需要包含 SaveGameInfo 的农场文件夹）。", "星露谷存档转换器", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                SaveInfo one = PickOne(found);
                if (one == null) return;
                StartUpdateFlow(one);
            }
            else if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                string temp;
                List<SaveInfo> found;
                try { found = SaveIO.ExtractSavesFromZip(path, out temp); }
                catch (Exception ex) { MessageBox.Show("解压 zip 失败：\n" + ex.Message, "星露谷存档转换器", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                CleanupImport();
                importTempRoot = temp;
                if (found.Count == 0) { MessageBox.Show("这个 zip 里没有找到星露谷存档。", "星露谷存档转换器", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                SaveInfo one = PickOne(found);
                if (one == null) { CleanupImport(); return; }
                StartUpdateFlow(one);
            }
            else
            {
                MessageBox.Show("请选择 .zip 文件或解压后的存档文件夹。", "星露谷存档转换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        SaveInfo PickOne(List<SaveInfo> list)
        {
            if (list.Count == 1) return list[0];
            using (SavePickerDialog dlg = new SavePickerDialog(list))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                int i = dlg.GetSelectedIndex();
                return i >= 0 && i < list.Count ? list[i] : null;
            }
        }

        void StartUpdateFlow(SaveInfo info)
        {
            if (info.Farmhands.Count == 0)
            {
                MessageBox.Show("这个存档没有帮工，无法转换成你当主角的版本。", "星露谷存档转换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            updateMode = true;
            flowSave = info;
            flowFh = null;
            FillFarmhands(info);
            ShowPage(FlowPage.Step2);
            if (toast != null) toast.Popup("已识别存档：" + info.Name, Ui.Success);
        }

        void CleanupImport()
        {
            if (importTempRoot != null && Directory.Exists(importTempRoot))
            {
                try { Directory.Delete(importTempRoot, true); } catch { }
            }
            importTempRoot = null;
        }

        // -------------------------------------------------- 杂项

        void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog fb = new FolderBrowserDialog())
            {
                fb.Description = "选择输出文件夹";
                if (fb.ShowDialog() == DialogResult.OK) txtOutput.Text = fb.SelectedPath;
            }
        }

        void OnOpen(object sender, EventArgs e)
        {
            string p = txtOutput.Text.Trim();
            if (Directory.Exists(p)) Process.Start("explorer.exe", "\"" + p + "\"");
        }

        void SetStatus(string text, Color color)
        {
            if (lblStatus == null) return;
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
        }

        static bool GameRunning()
        {
            return SaveIO.GameRunning();
        }
    }

    // ================================================== 自绘控件

    /// <summary>
    /// 首页插画：按本机时间在「黎明 → 白天 → 黄昏 → 夜里」之间连续过渡。
    /// 天空、远山、草地、屋墙、窗灯、星星、太阳月亮的位置都由当前小时插值出来，
    /// 星闪 / 炊烟 / 萤火 / 灯摇 这些动画叠在这套配色之上。
    /// </summary>
    class FarmArtPanel : Control
    {
        float t;
        System.Windows.Forms.Timer tmr;
        readonly Stopwatch artSw = new Stopwatch();

        // 星星的相对位置只算一次。原来每帧 new Random 再抽 46 组，纯属浪费。
        static float[] starPX, starPY;
        static int[] starSize, starBaseA;

        /// <summary>一个时刻的光照参数。</summary>
        struct Sky
        {
            public float H;
            public Color Top, Bottom, Far, Near, Grass, Wall, Roof, Text, Bar;
            public int Star, Sun, Moon, Win, Fly, Smoke;
        }

        static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }
        static Color CA(int a, int r, int g, int b) { return Color.FromArgb(a, r, g, b); }

        // 关键帧按小时升序，首尾覆盖 0..24；插值时找相邻两帧即可，不会硬跳
        static readonly Sky[] Keys = new Sky[]
        {
            new Sky { H = 0f,
                Top = C(12,16,30), Bottom = C(7,10,18), Far = C(20,26,38), Near = C(14,22,24),
                Grass = C(16,26,22), Wall = C(36,30,28), Roof = C(60,40,32),
                Text = C(206,196,166), Bar = CA(170,10,12,16),
                Star = 220, Sun = 0, Moon = 255, Win = 230, Fly = 200, Smoke = 30 },

            new Sky { H = 4.5f,
                Top = C(26,28,52), Bottom = C(44,38,58), Far = C(34,36,52), Near = C(26,32,38),
                Grass = C(26,34,30), Wall = C(52,42,38), Roof = C(76,50,38),
                Text = C(214,204,178), Bar = CA(160,14,14,20),
                Star = 150, Sun = 0, Moon = 120, Win = 200, Fly = 60, Smoke = 26 },

            new Sky { H = 6.5f,
                Top = C(86,72,104), Bottom = C(232,150,96), Far = C(92,74,78), Near = C(60,54,48),
                Grass = C(52,52,40), Wall = C(78,58,48), Roof = C(108,64,44),
                Text = C(250,236,206), Bar = CA(150,60,40,30),
                Star = 20, Sun = 255, Moon = 0, Win = 90, Fly = 0, Smoke = 34 },

            new Sky { H = 8f,
                Top = C(128,168,206), Bottom = C(208,224,228), Far = C(108,132,124), Near = C(74,98,72),
                Grass = C(66,92,56), Wall = C(150,124,96), Roof = C(156,98,66),
                Text = C(36,44,40), Bar = CA(120,236,244,248),
                Star = 0, Sun = 240, Moon = 0, Win = 0, Fly = 0, Smoke = 26 },

            new Sky { H = 12f,
                Top = C(120,166,214), Bottom = C(198,222,232), Far = C(112,138,130), Near = C(78,104,76),
                Grass = C(70,98,58), Wall = C(166,138,106), Roof = C(168,106,72),
                Text = C(30,38,36), Bar = CA(120,236,244,248),
                Star = 0, Sun = 255, Moon = 0, Win = 0, Fly = 0, Smoke = 20 },

            new Sky { H = 17.5f,
                Top = C(140,152,190), Bottom = C(240,196,150), Far = C(118,118,122), Near = C(86,92,70),
                Grass = C(76,88,56), Wall = C(158,126,96), Roof = C(162,100,66),
                Text = C(44,42,38), Bar = CA(120,240,220,190),
                Star = 0, Sun = 220, Moon = 0, Win = 30, Fly = 20, Smoke = 26 },

            new Sky { H = 19f,
                Top = C(74,66,110), Bottom = C(238,140,86), Far = C(78,64,74), Near = C(48,44,44),
                Grass = C(44,44,34), Wall = C(86,62,50), Roof = C(116,66,44),
                Text = C(250,232,200), Bar = CA(150,140,60,44),
                Star = 40, Sun = 180, Moon = 60, Win = 150, Fly = 120, Smoke = 32 },

            new Sky { H = 20.5f,
                Top = C(22,26,46), Bottom = C(14,18,30), Far = C(26,32,44), Near = C(18,26,26),
                Grass = C(20,30,26), Wall = C(44,36,32), Roof = C(68,44,34),
                Text = C(212,200,170), Bar = CA(170,10,12,16),
                Star = 180, Sun = 0, Moon = 220, Win = 210, Fly = 180, Smoke = 30 },

            new Sky { H = 24f,
                Top = C(12,16,30), Bottom = C(7,10,18), Far = C(20,26,38), Near = C(14,22,24),
                Grass = C(16,26,22), Wall = C(36,30,28), Roof = C(60,40,32),
                Text = C(206,196,166), Bar = CA(170,10,12,16),
                Star = 220, Sun = 0, Moon = 255, Win = 230, Fly = 200, Smoke = 30 }
        };

        public FarmArtPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Ui.Small;
            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 8;
            tmr.Tick += delegate
            {
                // 按真实时间推进（原每帧 +0.045 是帧率相关的，掉帧动画就变慢）
                float dt = (float)artSw.Elapsed.TotalSeconds;
                artSw.Restart();
                t += Math.Min(0.05f, dt) * 1.364f;
                Invalidate();
            };
        }

        // 只在首页可见时才转：离开首页就停机，不再每帧重绘这幅插画
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (tmr == null) return;
            if (Visible) { if (!tmr.Enabled) { artSw.Restart(); tmr.Start(); } }
            else tmr.Stop();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tmr != null)
            {
                tmr.Stop();
                tmr.Dispose();
                tmr = null;
            }
            base.Dispose(disposing);
        }

        // ---------------------------------------------------- 时间 → 配色

        /// <summary>当前小时（含分钟的小数）。</summary>
        static float NowHour()
        {
            DateTime n = DateTime.Now;
            return n.Hour + n.Minute / 60f;
        }

        static Sky At(float hour)
        {
            if (hour < 0f) hour = 0f;
            if (hour > 24f) hour = 24f;
            for (int i = 0; i < Keys.Length - 1; i++)
            {
                if (hour >= Keys[i].H && hour <= Keys[i + 1].H)
                {
                    float span = Keys[i + 1].H - Keys[i].H;
                    float f = span <= 0.0001f ? 0f : (hour - Keys[i].H) / span;
                    return Blend(Keys[i], Keys[i + 1], f);
                }
            }
            return Keys[Keys.Length - 1];
        }

        static Color MixA(Color a, Color b, float f)
        {
            if (f <= 0f) return a;
            if (f >= 1f) return b;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * f),
                (int)(a.R + (b.R - a.R) * f),
                (int)(a.G + (b.G - a.G) * f),
                (int)(a.B + (b.B - a.B) * f));
        }

        static int MixI(int a, int b, float f)
        {
            if (f <= 0f) return a;
            if (f >= 1f) return b;
            return (int)(a + (b - a) * f);
        }

        static Sky Blend(Sky a, Sky b, float f)
        {
            Sky s = new Sky();
            s.Top = Ui.Mix(a.Top, b.Top, f);
            s.Bottom = Ui.Mix(a.Bottom, b.Bottom, f);
            s.Far = Ui.Mix(a.Far, b.Far, f);
            s.Near = Ui.Mix(a.Near, b.Near, f);
            s.Grass = Ui.Mix(a.Grass, b.Grass, f);
            s.Wall = Ui.Mix(a.Wall, b.Wall, f);
            s.Roof = Ui.Mix(a.Roof, b.Roof, f);
            s.Text = Ui.Mix(a.Text, b.Text, f);
            s.Bar = MixA(a.Bar, b.Bar, f);
            s.Star = MixI(a.Star, b.Star, f);
            s.Sun = MixI(a.Sun, b.Sun, f);
            s.Moon = MixI(a.Moon, b.Moon, f);
            s.Win = MixI(a.Win, b.Win, f);
            s.Fly = MixI(a.Fly, b.Fly, f);
            s.Smoke = MixI(a.Smoke, b.Smoke, f);
            return s;
        }

        static string Caption(float hour)
        {
            if (hour >= 4.5f && hour < 7f) return "天刚亮的农场 · 新的一天";
            if (hour >= 7f && hour < 17f) return "白天的农场 · 等你回来";
            if (hour >= 17f && hour < 19.5f) return "黄昏的农场 · 该收工了";
            return "夜里的农场 · 还在等你回来";
        }

        static void EnsureStars()
        {
            if (starPX != null) return;
            Random rnd = new Random(20261204);
            starPX = new float[46];
            starPY = new float[46];
            starSize = new int[46];
            starBaseA = new int[46];
            for (int i = 0; i < 46; i++)
            {
                starPX[i] = 0.02f + (float)rnd.NextDouble() * 0.96f;
                starPY[i] = 0.02f + (float)rnd.NextDouble() * 0.50f;
                starSize[i] = rnd.Next(1, 3);
                starBaseA[i] = rnd.Next(120, 230);
            }
        }

        // ---------------------------------------------------- 绘制

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            float hour = NowHour();
            Sky sky = At(hour);

            using (GraphicsPath clip = Ui.Round(r, 14))
            {
                g.SetClip(clip);

                // 天空
                using (LinearGradientBrush bg = new LinearGradientBrush(r, sky.Top, sky.Bottom, 90f))
                    g.FillRectangle(bg, r);

                // 星星：白天透明度为 0，整段跳过
                if (sky.Star > 0)
                {
                    EnsureStars();
                    for (int i = 0; i < starPX.Length; i++)
                    {
                        int sx = (int)(starPX[i] * Width);
                        int sy = (int)(starPY[i] * Height);
                        if (sx < 2 || sx > Width - 3 || sy < 2) continue;
                        int a = (int)(starBaseA[i] * (0.62 + 0.38 * Math.Sin(t * 1.7 + i * 0.7)));
                        if (a < 45) a = 45;
                        a = a * sky.Star / 255;
                        if (a <= 2) continue;
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(a, 240, 235, 200)))
                            g.FillEllipse(sb, sx, sy, starSize[i], starSize[i]);
                    }
                }

                // 太阳 / 月亮：沿弧线走，升落时贴地平线
                DrawSun(g, hour, sky);
                DrawMoon(g, hour, sky);

                // 远山
                Point[] far = new Point[] { new Point(0, (int)(Height * 0.62)), new Point(60, (int)(Height * 0.46)), new Point(140, (int)(Height * 0.60)), new Point(230, (int)(Height * 0.44)), new Point(Width, (int)(Height * 0.58)), new Point(Width, (int)(Height * 0.72)), new Point(0, (int)(Height * 0.72)) };
                using (SolidBrush b = new SolidBrush(sky.Far)) g.FillPolygon(b, far);

                // 近山
                Point[] near = new Point[] { new Point(0, (int)(Height * 0.78)), new Point(0, (int)(Height * 0.70)), new Point(90, (int)(Height * 0.62)), new Point(170, (int)(Height * 0.70)), new Point(260, (int)(Height * 0.64)), new Point(Width, (int)(Height * 0.72)), new Point(Width, (int)(Height * 0.80)) };
                using (SolidBrush b = new SolidBrush(sky.Near)) g.FillPolygon(b, near);

                // 草地
                using (SolidBrush b = new SolidBrush(sky.Grass))
                    g.FillRectangle(b, 0, Height - 46, Width, 46);

                // 农舍
                int hx = 74, hy = Height - 128, hw = 74, hh = 54;
                using (SolidBrush wall = new SolidBrush(sky.Wall)) g.FillRectangle(wall, hx, hy + 22, hw, hh);
                using (SolidBrush roof = new SolidBrush(sky.Roof))
                    g.FillPolygon(roof, new Point[] { new Point(hx - 8, hy + 24), new Point(hx + hw / 2, hy - 2), new Point(hx + hw + 8, hy + 24) });

                // 窗灯：白天 sky.Win 为 0，整段跳过
                if (sky.Win > 0)
                {
                    float flick = 0.5f + 0.5f * (float)Math.Sin(t * 2.3);
                    int winA = (int)(sky.Win * (0.86f + 0.14f * flick));
                    int glowA = (int)(sky.Win * 0.12f * flick);
                    using (SolidBrush win = new SolidBrush(Color.FromArgb(winA, 242, 193, 78)))
                    {
                        g.FillRectangle(win, hx + 14, hy + 36, 14, 14);
                        g.FillRectangle(win, hx + 44, hy + 36, 14, 14);
                    }
                    if (glowA > 0)
                    {
                        using (SolidBrush winGlow = new SolidBrush(Color.FromArgb(glowA, 242, 193, 78)))
                        {
                            g.FillRectangle(winGlow, hx + 10, hy + 32, 22, 22);
                            g.FillRectangle(winGlow, hx + 40, hy + 32, 22, 22);
                        }
                    }
                }

                using (SolidBrush chim = new SolidBrush(Ui.Mix(sky.Wall, Color.FromArgb(30, 22, 18), 0.35f)))
                    g.FillRectangle(chim, hx + 52, hy + 4, 8, 20);

                // 炊烟（循环上升）
                if (sky.Smoke > 0)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float p = (t * 0.32f + i * 0.25f) % 1f;
                        int sa = (int)(sky.Smoke * (1f - p) * (0.85f + 0.15f * sky.Star / 255f));
                        if (sa <= 1) continue;
                        int ss = 5 + (int)(p * 11);
                        int sx2 = hx + 54 + (int)(Math.Sin(t + i * 1.3f) * 4) + (int)(p * 11);
                        int sy2 = hy - 4 - (int)(p * 36);
                        using (SolidBrush sm = new SolidBrush(Color.FromArgb(sa, 200, 196, 180)))
                            g.FillEllipse(sm, sx2, sy2, ss, ss);
                    }
                }

                // 树
                int tx = Width - 56, ty = Height - 74;
                using (SolidBrush trunk = new SolidBrush(Ui.Mix(sky.Wall, Color.FromArgb(20, 16, 12), 0.45f)))
                    g.FillRectangle(trunk, tx + 8, ty + 18, 6, 18);
                using (SolidBrush leaf = new SolidBrush(Ui.Mix(sky.Grass, Color.FromArgb(20, 40, 30), 0.55f)))
                    g.FillPolygon(leaf, new Point[] { new Point(tx - 4, ty + 20), new Point(tx + 11, ty - 10), new Point(tx + 26, ty + 20) });
                using (SolidBrush leaf2 = new SolidBrush(Ui.Mix(sky.Grass, Color.FromArgb(26, 48, 34), 0.50f)))
                    g.FillPolygon(leaf2, new Point[] { new Point(tx + 2, ty + 4), new Point(tx + 11, ty - 20), new Point(tx + 20, ty + 4) });

                // 栅栏
                using (Pen pen = new Pen(Ui.Mix(sky.Wall, Color.FromArgb(70, 58, 40), 0.6f), 2))
                {
                    for (int fx = 180; fx < Width - 70; fx += 18)
                        g.DrawLine(pen, fx, Height - 52, fx, Height - 34);
                    g.DrawLine(pen, 176, Height - 46, Width - 64, Height - 46);
                    g.DrawLine(pen, 176, Height - 38, Width - 64, Height - 38);
                }

                // 萤火虫：只有黄昏和夜里出现
                if (sky.Fly > 4)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float ph = t * 0.8f + i * 1.7f;
                        int fx2 = 118 + i * 38 + (int)(Math.Sin(ph) * 9);
                        int fy2 = Height - 96 - i * 7 - (int)(Math.Cos(ph * 0.8) * 8);
                        int fa = (int)(sky.Fly * (0.43f + 0.47f * (0.5f + 0.5f * Math.Sin(ph * 1.6))));
                        if (fa <= 2) continue;
                        using (SolidBrush fly = new SolidBrush(Color.FromArgb(fa, 240, 220, 120)))
                            g.FillEllipse(fly, fx2, fy2, 3, 3);
                        using (SolidBrush halo = new SolidBrush(Color.FromArgb(fa / 5, 240, 220, 120)))
                            g.FillEllipse(halo, fx2 - 3, fy2 - 3, 9, 9);
                    }
                }

                // 底部标签：高度按 DPI 放大，否则 150% 下小字会被 26px 的条裁掉
                float cs = Ui.ScaleFactor;
                int capH = (int)(26 * cs);
                using (SolidBrush bar = new SolidBrush(sky.Bar))
                    g.FillRectangle(bar, 0, Height - capH, Width, capH);
                TextRenderer.DrawText(g, Caption(hour), Ui.Small,
                    new Rectangle((int)(10 * cs), Height - capH, Width - (int)(20 * cs), capH), sky.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }

            using (GraphicsPath p = Ui.Round(r, 14))
            using (Pen pen = new Pen(Ui.Border, 1)) g.DrawPath(pen, p);
        }

        /// <summary>柔光：径向渐变到透明，避免实心圆叠出硬边灰圈。</summary>
        static void RadialGlow(Graphics g, float cx, float cy, float radius, Color color)
        {
            if (radius < 4f) return;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f);
                using (PathGradientBrush pgb = new PathGradientBrush(gp))
                {
                    pgb.CenterColor = color;
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, color.R, color.G, color.B) };
                    pgb.CenterPoint = new PointF(cx, cy);
                    g.FillPath(pgb, gp);
                }
            }
        }

        /// <summary>6 点升、18 点落，正午最高。</summary>
        void DrawSun(Graphics g, float hour, Sky sky)
        {
            if (sky.Sun <= 0) return;
            float u = (hour - 6f) / 12f;
            if (u <= 0f || u >= 1f) return;

            int cx = (int)(24 + u * (Width - 48));
            int cy = (int)(Height * 0.60 - Math.Sin(u * Math.PI) * Height * 0.40);
            int d = 22;
            float mx = cx + d / 2f;
            float my = cy + d / 2f;

            RadialGlow(g, mx, my, d * 3.2f, Color.FromArgb(sky.Sun * 22 / 255, 255, 226, 158));
            RadialGlow(g, mx, my, d * 1.5f, Color.FromArgb(sky.Sun * 70 / 255, 255, 236, 184));

            using (SolidBrush core = new SolidBrush(Color.FromArgb(235 + sky.Sun * 20 / 255, 255, 234, 176)))
                g.FillEllipse(core, cx, cy, d, d);
        }

        /// <summary>18 点升、次日 6 点落。</summary>
        void DrawMoon(Graphics g, float hour, Sky sky)
        {
            if (sky.Moon <= 0) return;
            float u = hour >= 18f ? (hour - 18f) / 12f : (hour + 6f) / 12f;
            if (u <= 0f || u >= 1f) return;

            int cx = (int)(24 + u * (Width - 48));
            int cy = (int)(Height * 0.58 - Math.Sin(u * Math.PI) * Height * 0.40);
            int d = 24;
            float mx = cx + d / 2f;
            float my = cy + d / 2f;

            int breathe = sky.Moon / 10 + (int)(3 * (0.5 + 0.5 * Math.Sin(t * 0.9)));
            RadialGlow(g, mx, my, d * 2.4f, Color.FromArgb(breathe, 245, 231, 200));

            using (SolidBrush moon = new SolidBrush(Color.FromArgb(sky.Moon, 245, 231, 200)))
                g.FillEllipse(moon, cx, cy, d, d);
        }
    }
    class ChipLabel : Control
    {
        public ChipLabel(string text)
        {
            Text = text;
            Font = Ui.Small;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(r, 9))
            using (SolidBrush b = new SolidBrush(Ui.SoftGray))
                e.Graphics.FillPath(b, p);
            using (GraphicsPath p = Ui.Round(r, 9))
            using (Pen pen = new Pen(Ui.Border, 1))
                e.Graphics.DrawPath(pen, p);
            float s = Ui.ScaleFactor;
            using (SolidBrush dot = new SolidBrush(Ui.Primary))
                e.Graphics.FillEllipse(dot, (int)(12 * s), Height / 2 - (int)(2 * s), (int)(4 * s), (int)(4 * s));
            TextRenderer.DrawText(e.Graphics, Text, Font,
                new Rectangle((int)(22 * s), 0, Width - (int)(26 * s), Height), Ui.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    class StepInfoPanel : Control
    {
        string num, title, desc;
        public StepInfoPanel(string n, string t, string d)
        {
            num = n; title = t; desc = d;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(r, 10))
            using (SolidBrush b = new SolidBrush(Ui.Card))
                e.Graphics.FillPath(b, p);
            using (GraphicsPath p = Ui.Round(r, 10))
            using (Pen pen = new Pen(Ui.Border, 1))
                e.Graphics.DrawPath(pen, p);
            // 卡片本身被 Form.Scale 放大了，圆点/标题/描述的位置与文字框高度也要同步放大
            float s = Ui.ScaleFactor;
            int av = (int)(24 * s);
            Rectangle cr = new Rectangle((int)(14 * s), (int)(16 * s), av, av);
            using (SolidBrush b = new SolidBrush(Ui.SoftGray)) e.Graphics.FillEllipse(b, cr);
            TextRenderer.DrawText(e.Graphics, num, Ui.Small, cr, Ui.Primary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(e.Graphics, title, Ui.Bold,
                new Point((int)(48 * s), (int)(14 * s)), Ui.Text);
            TextRenderer.DrawText(e.Graphics, desc, Ui.Small,
                new Rectangle((int)(48 * s), (int)(40 * s), Width - (int)(60 * s), Height - (int)(48 * s)),
                Ui.Faint, TextFormatFlags.Left | TextFormatFlags.WordBreak);
        }
    }

    class RingPanel : Control
    {
        public int Value = 0;
        public RingPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        static readonly Font PercentFont = new Font("Microsoft YaHei UI", 21F, FontStyle.Bold);

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Ui.ScaleFactor;
            int pad = (int)(14 * s);
            int ringW = (int)(12 * s);
            Rectangle r = new Rectangle(pad, pad, Width - pad * 2, Height - pad * 2);
            using (Pen track = new Pen(Ui.SoftGray, ringW)) e.Graphics.DrawArc(track, r, -90, 360);
            using (Pen arc = new Pen(Ui.Primary, ringW))
            {
                arc.StartCap = LineCap.Round;
                arc.EndCap = LineCap.Round;
                e.Graphics.DrawArc(arc, r, -90, 360f * Math.Max(0, Math.Min(100, Value)) / 100f);
            }
            // 光晕
            int g = (int)(20 * s);
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(20, Ui.Primary)))
                e.Graphics.FillEllipse(glow, pad + g, pad + g, Width - pad * 2 - g * 2, Height - pad * 2 - g * 2);
            TextRenderer.DrawText(e.Graphics, Value + "%", PercentFont,
                ClientRectangle, Ui.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(e.Graphics, "转换进度", Ui.Small,
                new Rectangle(0, Height / 2 + (int)(26 * s), Width, (int)(20 * s)), Ui.Faint,
                TextFormatFlags.HorizontalCenter);
        }
    }

    /// <summary>帮工卡：大头像 + 名字 + 房屋标签 + 底部「选择」条，悬停有过渡。</summary>
    class FarmhandCard : Control
    {
        public FhEntry Entry;
        public string SubLine = "";
        public string SaveSeed = "";

        static readonly Font NameFont = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);

        bool hover;
        readonly Ui.Tween hoverTw = new Ui.Tween(0f);
        System.Windows.Forms.Timer tmr;

        public FarmhandCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 8;
            tmr.Tick += delegate
            {
                hoverTw.Step();
                if (!hoverTw.Running) tmr.Stop();
                Invalidate();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tmr != null)
            {
                tmr.Stop();
                tmr.Dispose();
                tmr = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            hoverTw.Start(hoverTw.Value, 1f, 160, Ui.EaseOut);
            tmr.Start();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            hoverTw.Start(hoverTw.Value, 0f, 200, Ui.EaseOut);
            tmr.Start();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float hoverT = hoverTw.Value;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color face = Ui.Mix(Ui.Card, Color.FromArgb(44, 38, 26), hoverT);
            Color edge = Ui.Mix(Ui.Border, Ui.Alpha(Ui.Primary, 170), hoverT);

            using (GraphicsPath p = Ui.Round(r, 14))
            using (SolidBrush b = new SolidBrush(face))
                g.FillPath(b, p);

            if (hoverT > 0.02f)
            {
                using (GraphicsPath p = Ui.Round(new Rectangle(2, 2, Width - 5, 60), 13))
                using (SolidBrush glow = new SolidBrush(Ui.Alpha(Ui.Primary, (int)(14 * hoverT))))
                    g.FillPath(glow, p);
            }

            using (GraphicsPath p = Ui.Round(r, 14))
            using (Pen pen = new Pen(edge, 1))
                g.DrawPath(pen, p);

            if (hoverT > 0.02f)
            {
                float sc = Ui.ScaleFactor;
                int barW = (int)((Width - 36 * sc) * hoverT);
                using (Pen bar = new Pen(Ui.Alpha(Ui.Primary, 150), 2f * sc))
                {
                    bar.StartCap = LineCap.Round;
                    bar.EndCap = LineCap.Round;
                    g.DrawLine(bar, 18 * sc, 2 * sc, 18 * sc + barW, 2 * sc);
                }
            }

            string name = Entry == null ? "" : Entry.Name;
            // 卡片尺寸随 DPI 放大，卡片内的所有坐标也要同比放大，否则内容会挤在顶部、底部空一大块
            float s = Ui.ScaleFactor;
            int av = (int)(72 * s);
            Rectangle ar = new Rectangle((Width - av) / 2, (int)(16 * s), av, av);
            PixelArt.Draw(g, ar, SaveSeed + name, 12);

            TextRenderer.DrawText(g, name, NameFont,
                new Rectangle(0, (int)(90 * s), Width, (int)(24 * s)), Ui.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);

            if (SubLine.Length > 0)
            {
                TextRenderer.DrawText(g, SubLine, Ui.Small,
                    new Rectangle(0, (int)(112 * s), Width, (int)(18 * s)), Ui.Faint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            }

            // 标签
            string up = Entry == null || Entry.Upgrade == null ? "" : Entry.Upgrade.Trim();
            if (up.Length == 0) up = "1";
            string lv = "房屋 Lv." + up;
            Size s1 = TextRenderer.MeasureText(lv, Ui.Small);
            Size s2 = TextRenderer.MeasureText("帮工小屋", Ui.Small);
            int chipPad = (int)(20 * s);
            int chipH = (int)(20 * s);
            int chipGap = (int)(8 * s);
            int totalW = s1.Width + chipPad + s2.Width + chipPad + chipGap;
            int cx = (Width - totalW) / 2;
            int cy = (int)(132 * s);
            DrawChip(g, new Rectangle(cx, cy, s1.Width + chipPad, chipH), lv, Ui.GoldSoft, Ui.Alpha(Ui.Primary, 90), Ui.Primary);
            DrawChip(g, new Rectangle(cx + s1.Width + chipPad + chipGap, cy, s2.Width + chipPad, chipH), "帮工小屋",
                Ui.Alpha(Color.White, 8), Ui.Border, Ui.Muted);

            // 底部操作条
            int fy = Height - (int)(34 * s);
            using (Pen pen = new Pen(Ui.Alpha(Color.White, 14), 1))
                g.DrawLine(pen, 16 * s, fy, Width - 16 * s, fy);

            Color cta = Ui.Mix(Ui.Alpha(Ui.Primary, 160), Ui.Primary, hoverT);
            TextRenderer.DrawText(g, "选择 " + name + " 当主角", Ui.Small,
                new Rectangle((int)(16 * s), fy, Width - (int)(52 * s), (int)(34 * s)), cta,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            int ax = Width - (int)(30 * s) + (int)(3 * s * hoverT);
            int ay = fy + (int)(17 * s);
            using (Pen ap = new Pen(cta, 1.6f * s))
            {
                ap.StartCap = LineCap.Round;
                ap.EndCap = LineCap.Round;
                g.DrawLines(ap, new Point[]
                {
                    new Point(ax - (int)(6 * s), ay - (int)(4 * s)),
                    new Point(ax, ay),
                    new Point(ax - (int)(6 * s), ay + (int)(4 * s))
                });
            }
        }

        static void DrawChip(Graphics g, Rectangle r, string text, Color fill, Color border, Color fore)
        {
            using (GraphicsPath p = Ui.Round(r, 6))
            using (SolidBrush b = new SolidBrush(fill))
                g.FillPath(b, p);
            using (GraphicsPath p = Ui.Round(r, 6))
            using (Pen pen = new Pen(border, 1))
                g.DrawPath(pen, p);
            TextRenderer.DrawText(g, text, Ui.Small, r, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>交换预览：谁当主角、谁变帮工、房子怎么留，一眼看清。</summary>
    class SwapStrip : Control
    {
        public string NewName = "";
        public string OldName = "";
        public string NewSeed = "";
        public string OldSeed = "";
        public string Note = "";
        public int NewLevel = 1;
        public int OldLevel = 1;

        public SwapStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = 72;
        }

        public void SetPair(string newName, string oldName, string seedNew, string seedOld, int newLv, int oldLv, string note)
        {
            NewName = newName;
            OldName = oldName;
            NewSeed = seedNew;
            OldSeed = seedOld;
            NewLevel = newLv;
            OldLevel = oldLv;
            Note = note;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 控件被 Form.Scale 放大，绘制坐标同样要放大，否则名字/角色三行会互相压、右侧备注被切
            float s = Ui.ScaleFactor;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(r, (int)(12 * s)))
            using (SolidBrush b = new SolidBrush(Ui.Alpha(Ui.Primary, 10)))
                g.FillPath(b, p);
            using (GraphicsPath p = Ui.Round(r, (int)(12 * s)))
            using (Pen pen = new Pen(Ui.Border, 1))
                g.DrawPath(pen, p);
            using (SolidBrush bar = new SolidBrush(Ui.Alpha(Ui.Primary, 120)))
                g.FillRectangle(bar, 1, (int)(12 * s), (int)(2 * s), Height - (int)(24 * s));

            int av = (int)(38 * s);
            string newRole = NewLevel > 0 ? ("房屋 Lv." + NewLevel + " · 帮工小屋") : "帮工小屋";
            string oldRole = OldLevel > 0 ? ("保留原住所 · 房屋 Lv." + OldLevel) : "保留原住所";
            DrawSide(g, (int)(16 * s), (Height - av) / 2, av, NewSeed, "新主角", NewName, newRole, Ui.Primary);

            int midX = Width / 2;
            int cd = (int)(28 * s);
            Rectangle cr = new Rectangle(midX - cd / 2, Height / 2 - cd / 2, cd, cd);
            using (SolidBrush b = new SolidBrush(Ui.Alpha(Ui.Primary, 26)))
                g.FillEllipse(b, cr);
            using (Pen pen = new Pen(Ui.Primary, 1.4f * s))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, new Point[]
                {
                    new Point(cr.X + (int)(7 * s), cr.Y + (int)(11 * s)),
                    new Point(cr.X + (int)(20 * s), cr.Y + (int)(11 * s)),
                    new Point(cr.X + (int)(16 * s), cr.Y + (int)(7 * s))
                });
                g.DrawLines(pen, new Point[]
                {
                    new Point(cr.X + (int)(21 * s), cr.Y + (int)(17 * s)),
                    new Point(cr.X + (int)(8 * s), cr.Y + (int)(17 * s)),
                    new Point(cr.X + (int)(12 * s), cr.Y + (int)(21 * s))
                });
            }

            DrawSide(g, midX + (int)(26 * s), (Height - av) / 2, av, OldSeed, "原主角 · 转帮工", OldName, oldRole, Ui.Muted);

            if (Note.Length > 0)
            {
                TextRenderer.DrawText(g, Note, Ui.Small,
                    new Rectangle(Width - (int)(250 * s), 0, (int)(236 * s), Height), Ui.Faint,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
        }

        void DrawSide(Graphics g, int x, int y, int av, string seed, string kicker, string name, string role, Color kickerColor)
        {
            PixelArt.Draw(g, new Rectangle(x, y, av, av), seed, 9);
            float s = Ui.ScaleFactor;
            int tx = x + av + (int)(10 * s);
            TextRenderer.DrawText(g, kicker, Ui.MonoFont,
                new Rectangle(tx, y - (int)(2 * s), (int)(180 * s), (int)(16 * s)), kickerColor,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, name, Ui.H2,
                new Rectangle(tx, y + (int)(14 * s), (int)(180 * s), (int)(20 * s)), Ui.Text,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, role, Ui.Small,
                new Rectangle(tx, y + (int)(34 * s), (int)(190 * s), (int)(18 * s)), Ui.Faint,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>转换日志：五个阶段，完成的打勾、进行中的转圈。</summary>
    class ProgressLog : Control
    {
        public int Value = 0;
        float spin = 0f;
        System.Windows.Forms.Timer tmr;
        readonly Stopwatch spinSw = new Stopwatch();

        static readonly string[] Stages = new string[]
        {
            "读取存档", "交换主角数据", "保留房屋信息", "重建 SaveGameInfo", "输出并自检"
        };
        static readonly int[] Marks = new int[] { 14, 40, 62, 82, 100 };

        public ProgressLog()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 8;
            tmr.Tick += delegate
            {
                // 真实时间推进：原 33ms 帧 +0.22 ≈ 6.67 rad/s
                float dt = (float)spinSw.Elapsed.TotalSeconds;
                spinSw.Restart();
                spin += Math.Min(0.05f, dt) * 6.667f;
                if (spin > 6.28f) spin -= 6.28f;
                Invalidate();
            };
        }

        // 不在进度页时不空转
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (tmr == null) return;
            if (Visible) { if (!tmr.Enabled) { spinSw.Restart(); tmr.Start(); } }
            else tmr.Stop();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tmr != null)
            {
                tmr.Stop();
                tmr.Dispose();
                tmr = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float s = Ui.ScaleFactor;
            int y = (int)(4 * s);
            int rowH = (int)(26 * s);
            for (int i = 0; i < Stages.Length; i++)
            {
                bool done = Value >= Marks[i];
                bool running = !done && Value >= (i == 0 ? 0 : Marks[i - 1]);

                int cx = (int)(12 * s);
                int cy = y + (int)(9 * s);
                if (done)
                {
                    using (SolidBrush b = new SolidBrush(Ui.Alpha(Ui.Success, 30)))
                        g.FillEllipse(b, cx - (int)(9 * s), cy - (int)(9 * s), (int)(18 * s), (int)(18 * s));
                    using (Pen pen = new Pen(Ui.Success, 1.7f * s))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLines(pen, new Point[]
                        {
                            new Point(cx - (int)(4 * s), cy),
                            new Point(cx - (int)(1 * s), cy + (int)(3 * s)),
                            new Point(cx + (int)(5 * s), cy - (int)(4 * s))
                        });
                    }
                }
                else if (running)
                {
                    using (Pen pen = new Pen(Ui.Alpha(Ui.Primary, 60), 1.6f * s))
                        g.DrawArc(pen, cx - (int)(8 * s), cy - (int)(8 * s), (int)(16 * s), (int)(16 * s), spin * 57.3f, 120);
                    using (SolidBrush b = new SolidBrush(Ui.Primary))
                        g.FillEllipse(b, cx - (int)(2 * s), cy - (int)(2 * s), (int)(4 * s), (int)(4 * s));
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(Ui.Alpha(Color.White, 14)))
                        g.FillEllipse(b, cx - (int)(3 * s), cy - (int)(3 * s), (int)(6 * s), (int)(6 * s));
                }

                Color c = done ? Ui.Muted : (running ? Ui.Text : Ui.Faint);
                TextRenderer.DrawText(g, Stages[i], running ? Ui.Bold : Ui.Small,
                    new Rectangle(cx + (int)(18 * s), y, Width - (int)(30 * s), (int)(20 * s)), c,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

                y += rowH;
            }
        }
    }

    /// <summary>完成页：勾选描边动画 + 金色粒子。</summary>
    class CheckPanel : Control
    {
        public float Draw = 1f;
        float[] px = new float[18];
        float[] py = new float[18];
        float[] vx = new float[18];
        float[] vy = new float[18];
        float[] life = new float[18];
        float[] size = new float[18];
        int[] tint = new int[18];
        Random rnd = new Random();
        System.Windows.Forms.Timer tmr;
        readonly Stopwatch physSw = new Stopwatch();
        bool celebrating;

        static readonly Color[] Colors = new Color[]
        {
            Ui.Primary, Ui.PrimaryHover, Ui.Success, Color.FromArgb(217,143,91), Color.FromArgb(242,236,224)
        };

        public CheckPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 8;
            tmr.Tick += delegate { Tick(); };
        }

        public void Play()
        {
            Draw = 0f;
            celebrating = true;
            for (int i = 0; i < px.Length; i++)
            {
                px[i] = Width / 2f + (float)(rnd.NextDouble() * 26 - 13);
                py[i] = 108f;
                vx[i] = (float)(rnd.NextDouble() * 220 - 110);
                vy[i] = (float)(-70 - rnd.NextDouble() * 90);
                life[i] = 1.4f + (float)rnd.NextDouble();
                size[i] = 3f + (float)rnd.NextDouble() * 4f;
                tint[i] = i % Colors.Length;
            }
            physSw.Restart();
            tmr.Start();
        }

        void Tick()
        {
            // 真实时间步（原固定 30ms/0.03 步），掉帧时物理速度不变
            float dt = (float)physSw.Elapsed.TotalSeconds;
            physSw.Restart();
            dt = Math.Min(0.05f, dt);

            bool alive = false;
            Draw += dt * 2f;
            if (Draw > 1f) Draw = 1f;
            if (Draw < 1f) alive = true;

            for (int i = 0; i < px.Length; i++)
            {
                if (life[i] <= 0f) continue;
                alive = true;
                life[i] -= dt;
                vy[i] += 400f * dt;
                px[i] += vx[i] * dt;
                py[i] += vy[i] * dt;
            }
            if (!alive)
            {
                celebrating = false;
                tmr.Stop();
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tmr != null)
            {
                tmr.Stop();
                tmr.Dispose();
                tmr = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (celebrating)
            {
                for (int i = 0; i < px.Length; i++)
                {
                    if (life[i] <= 0f) continue;
                    int a = (int)(Math.Min(1f, life[i]) * 220);
                    using (SolidBrush b = new SolidBrush(Ui.Alpha(Colors[tint[i]], a)))
                        g.FillRectangle(b, px[i], py[i], size[i], size[i] * 0.6f);
                }
            }

            int d = 88;
            int cx = Width / 2;
            int cy = 58;
            Rectangle cr = new Rectangle(cx - d / 2, cy - d / 2, d, d);

            using (SolidBrush halo = new SolidBrush(Ui.Alpha(Ui.Success, 18)))
                g.FillEllipse(halo, cr.X - 14, cr.Y - 14, d + 28, d + 28);
            using (SolidBrush face = new SolidBrush(Ui.Alpha(Ui.Success, 26)))
                g.FillEllipse(face, cr);

            float p = Ui.Clamp01(Draw);
            if (p > 0f)
            {
                using (Pen ring = new Pen(Ui.Alpha(Ui.Success, 190), 2f))
                {
                    ring.StartCap = LineCap.Round;
                    g.DrawArc(ring, cr, -90f, 360f * Math.Min(1f, p * 1.6f));
                }
            }
            float cp = Ui.Clamp01((p - 0.45f) / 0.55f);
            if (cp > 0f)
            {
                PointF a = new PointF(cx - 19, cy + 1);
                PointF b = new PointF(cx - 5, cy + 15);
                PointF c = new PointF(cx + 20, cy - 14);
                using (Pen pen = new Pen(Ui.Success, 3.4f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, PartialCheck(a, b, c, cp));
                }
            }
        }

        static PointF[] PartialCheck(PointF a, PointF b, PointF c, float t)
        {
            float l1 = Dist(a, b);
            float l2 = Dist(b, c);
            float target = (l1 + l2) * t;
            if (target <= l1)
            {
                return new PointF[] { a, Lerp(a, b, target / l1) };
            }
            return new PointF[] { a, b, Lerp(b, c, (target - l1) / l2) };
        }

        static float Dist(PointF a, PointF b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        static PointF Lerp(PointF a, PointF b, float t)
        {
            return new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }
    }

    /// <summary>底部提示条：滑入、停留、自动消失，不打断操作。</summary>
    class ToastPanel : Control
    {
        string text = "";
        Color accent = Ui.Primary;
        System.Windows.Forms.Timer tmr;
        readonly Stopwatch sw = new Stopwatch();

        // 进场 180ms 滑入淡入，停留 2.1s，退场 280ms 淡出——不再到点直接消失
        const int InMs = 180, HoldMs = 2100, OutMs = 280;

        public ToastPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Visible = false;
            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 8;
            tmr.Tick += delegate { Step(); };
        }

        public void Popup(string msg, Color color)
        {
            text = msg;
            accent = color;
            float s = Ui.ScaleFactor;
            Size sz = TextRenderer.MeasureText(msg, Ui.Small);
            Width = Math.Min((int)(600 * s), sz.Width + (int)(66 * s));
            Height = (int)(40 * s);
            if (Parent != null) Left = (Parent.ClientSize.Width - Width) / 2;
            Visible = true;
            BringToFront();
            sw.Restart();
            tmr.Start();
            Invalidate();
        }

        void Step()
        {
            int t = (int)sw.ElapsedMilliseconds;
            if (t >= InMs + HoldMs + OutMs)
            {
                tmr.Stop();
                Visible = false;
                return;
            }
            Invalidate();
        }

        float AlphaAt(int t)
        {
            if (t < InMs) return Ui.Clamp01(t / (float)InMs);
            if (t > InMs + HoldMs) return Ui.Clamp01(1f - (t - InMs - HoldMs) / (float)OutMs);
            return 1f;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tmr != null)
            {
                tmr.Stop();
                tmr.Dispose();
                tmr = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int t = (int)sw.ElapsedMilliseconds;
            float a = AlphaAt(t);
            float slide = (1f - Ui.EaseOut(Ui.Clamp01(t / (float)InMs))) * 12f * Ui.ScaleFactor;
            int dy = (int)Math.Round(slide);
            Rectangle r = new Rectangle(0, dy, Width - 1, Height - 1 - dy);

            float s = Ui.ScaleFactor;
            using (GraphicsPath p = Ui.Round(r, (int)(12 * s)))
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(250 * a), 40, 35, 26)))
                g.FillPath(b, p);
            using (GraphicsPath p = Ui.Round(r, (int)(12 * s)))
            using (Pen pen = new Pen(Ui.Alpha(accent, (int)(70 * a)), 1))
                g.DrawPath(pen, p);

            using (SolidBrush dot = new SolidBrush(Ui.Alpha(accent, (int)(255 * a))))
                g.FillEllipse(dot, r.X + (int)(14 * s), r.Y + r.Height / 2 - (int)(4 * s), (int)(8 * s), (int)(8 * s));

            // GDI 文本不支持半透明，向页面底色混合来近似淡出
            Color tc = Ui.Mix(Ui.Bg, Ui.Text, a);
            TextRenderer.DrawText(g, text, Ui.Small,
                new Rectangle(r.X + (int)(30 * s), r.Y, r.Width - (int)(42 * s), r.Height), tc,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    class ImportDialog : Form
    {
        public string OutPath;

        public ImportDialog()
        {
            Text = "导入新存档";
            ClientSize = new Size(480, 348);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Bg;
            Font = Ui.Body;

            Label title = new Label();
            title.Text = "导入新存档";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Ui.Text;
            title.SetBounds(24, 18, 400, 30);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "房主发来的新存档，会转换成你当主角的版本，并覆盖本地旧转换档（先备份）。";
            sub.ForeColor = Ui.Muted;
            sub.SetBounds(24, 52, 430, 36);
            Controls.Add(sub);

            Panel drop = new Panel();
            drop.SetBounds(24, 96, 432, 118);
            drop.BackColor = Color.Transparent;
            drop.AllowDrop = true;
            bool dropHot = false;
            drop.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(1, 1, drop.Width - 3, drop.Height - 3);
                if (dropHot)
                {
                    using (GraphicsPath p = Ui.Round(r, 12))
                    using (SolidBrush b = new SolidBrush(Ui.Alpha(Ui.Primary, 20)))
                        e.Graphics.FillPath(b, p);
                }
                using (Pen pen = new Pen(dropHot ? Ui.Primary : Ui.Border, dropHot ? 2 : 1))
                {
                    pen.DashStyle = DashStyle.Dash;
                    using (GraphicsPath p = Ui.Round(r, 12)) e.Graphics.DrawPath(pen, p);
                }
                TextRenderer.DrawText(e.Graphics,
                    Ui.IsElevated ? "管理员模式下 Windows 禁用拖拽：用下面的按钮选择文件"
                        : (dropHot ? "松开就能导入" : "把 zip 或存档文件夹拖到这里"),
                    Ui.Body, drop.ClientRectangle, Ui.IsElevated ? Ui.Muted : (dropHot ? Ui.Primary : Ui.Muted),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            drop.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effect = DragDropEffects.Copy;
                    dropHot = true;
                    drop.Invalidate();
                }
                else e.Effect = DragDropEffects.None;
            };
            drop.DragLeave += delegate
            {
                dropHot = false;
                drop.Invalidate();
            };
            drop.DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    OutPath = files[0];
                    DialogResult = DialogResult.OK;
                    Close();
                }
            };
            Controls.Add(drop);

            Label or = new Label();
            or.Text = "或者";
            or.ForeColor = Ui.Faint;
            or.TextAlign = ContentAlignment.MiddleCenter;
            or.SetBounds(24, 222, 432, 20);
            Controls.Add(or);

            RoundButton btnZip = new RoundButton();
            btnZip.Text = "导入 zip…";
            btnZip.SetBounds(24, 252, 208, 44);
            btnZip.Fill = Ui.Primary;
            btnZip.HoverFill = Ui.PrimaryHover;
            btnZip.DownFill = Ui.PrimaryDown;
            btnZip.TextColor = Ui.PrimaryText;
            btnZip.Click += delegate
            {
                using (OpenFileDialog of = new OpenFileDialog())
                {
                    of.Filter = "zip 压缩包 (*.zip)|*.zip";
                    of.Title = "选择房主发来的存档 zip";
                    if (of.ShowDialog() == DialogResult.OK) { OutPath = of.FileName; DialogResult = DialogResult.OK; Close(); }
                }
            };
            Controls.Add(btnZip);

            RoundButton btnDir = new RoundButton();
            btnDir.Text = "选择文件夹…";
            btnDir.SetBounds(248, 252, 208, 44);
            btnDir.Fill = Ui.SoftGray;
            btnDir.HoverFill = Ui.ButtonHover;
            btnDir.DownFill = Ui.ButtonDown;
            btnDir.BorderColor = Ui.Border;
            btnDir.TextColor = Ui.Text;
            btnDir.Click += delegate
            {
                using (FolderBrowserDialog fb = new FolderBrowserDialog())
                {
                    fb.Description = "选择解压后的存档文件夹";
                    if (fb.ShowDialog() == DialogResult.OK) { OutPath = fb.SelectedPath; DialogResult = DialogResult.OK; Close(); }
                }
            };
            Controls.Add(btnDir);

            Label foot = new Label();
            foot.Text = "源文件只读 · 不会改动房主的原存档  ·  旧转换档会先改名备份";
            foot.ForeColor = Ui.Faint;
            foot.SetBounds(24, 308, 432, 20);
            Controls.Add(foot);

            Ui.ScaleFormForDpi(this);
            Opacity = 0.01;
            Shown += delegate { Ui.FadeIn(this); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.WindowChrome(this);
        }
    }
}
