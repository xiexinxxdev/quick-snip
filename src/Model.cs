using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace QuickSnip
{
    public class Snippet
    {
        public const int MaxKeywordLength = 20;   // 每个关键字最多 20 个字符（兼容旧版较长的关键字）
        public string Id = "";
        public string Title = "";
        public string Keywords = "";
        public string Content = "";
        public string Group = "";
        public bool Enabled = true;
        public int PasteMode = 0;    // 0 = 模拟 Ctrl+V, 1 = 键盘逐字键入, 2 = 终端命令
        public bool EnterAfter = false;
        public int ClipAction = 0;   // 0 = 还原剪贴板, 1 = 保留剪贴板, 2 = 仅复制不粘贴
        public string Hotkey = "";   // 单条片段自己的快捷键（留空 = 不用）
        public int UseCount = 0;
        public DateTime Created = DateTime.Now;

        string _keyCacheSrc;
        string[] _keyCache;
        public string[] KeyList()
        {
            // 搜索/排序每条片段会反复取关键字；关键字字符串引用没变时复用解析结果
            if (_keyCache != null && object.ReferenceEquals(_keyCacheSrc, Keywords)) return _keyCache;
            _keyCacheSrc = Keywords;
            _keyCache = KeyList(Keywords);
            return _keyCache;
        }

        public static string[] KeyList(string kw)
        {
            if (kw == null) return new string[0];
            string[] raw = kw.Split(new char[] { ',', '，', ';', '；', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> list = new List<string>();
            for (int i = 0; i < raw.Length; i++)
            {
                string s = raw[i].Trim();
                if (s.Length > 0) list.Add(s);
            }
            return list.ToArray();
        }
    }

    public class Store
    {
        public const int FormatVersion = 2;

        public List<Snippet> Snippets = new List<Snippet>();
        /// <summary>分组是一等对象：这里的顺序就是左栏显示顺序，允许空分组。</summary>
        public List<string> GroupList = new List<string>();
        public string Hotkey = "Ctrl+Alt+Space";
        public string ThemeMode = "system";     // system / light / dark
        public string JsonHotkey = "Ctrl+Alt+J"; // 打开主页并切到 JSON 格式化
        public string ClipHotkey = "Alt+V";     // 打开剪贴板面板
        public string LibHotkey = "Ctrl+Alt+Space"; // 打开主页文本快贴
        public string Sm4Hotkey = "Ctrl+Alt+M";  // 打开主页加解密
        public string SitesHotkey = "Ctrl+Alt+O"; // 打开主页并切到网址快贴
        public string TabOrder = "lib,clip,sites,json,sm4";
        public bool TabJson = true;
        public bool TabClip = true;
        public bool TabLib = true;
        public bool TabSm4 = true;
        public bool TabSites = true;
        // 加解密页上次用过的参数（明文 / 密文内容不落盘）
        public string Sm4Key = "";
        public string Sm4Iv = "";
        public int Sm4Mode = 0;     // 0 = ECB，1 = CBC
        public int Sm4Pad = 0;      // 0 = Pkcs7，1 = 不填充
        public int Sm4KeyFmt = 0;   // 0 = UTF-8，1 = Hex，2 = Base64
        public int Sm4DataFmt = 0;  // 0 = Base64，1 = Hex
        // 解密块自己的参数：以前两块共用上面这一份，改了加密的密钥，
        // 解密的密钥也跟着变，来回切换很别扭。两块分开存，老数据没有这些键就走默认值。
        public string Sm4Key2 = "";
        public string Sm4Iv2 = "";
        public int Sm4Mode2 = 0;
        public int Sm4Pad2 = 0;
        public int Sm4KeyFmt2 = 0;
        public int Sm4DataFmt2 = 0;
        public bool AutoStart = false;
        /// <summary>本次运行是否测过数据目录可写；false 时不弹窗，只在启动/设置里提示一次。</summary>
        public bool DataWritable = true;
        public const int MaxClipKeepDays = 3650;   // 数据文件里保留天数的上限，防止非法大值让日期计算溢出
        public int ClipKeepDays = 0;   // 剪贴板历史保留天数，0 = 永久（收藏条目永远保留）
        public string ClipExcludeRules = "";   // 剪贴板不记录的程序/窗口关键字，换行或逗号分隔
        public int AutoBackupMode = 0;         // 0 关闭 / 1 每次退出 / 2 每周一次
        public string AutoBackupDir = "";      // 留空 = 数据目录下 backups 子目录
        public int AutoBackupKeep = 5;         // 自动备份保留份数
        public int DefaultPasteMode = 0;
        public bool RestoreClipboard = true;
        public bool AutoEnter = false;

        public string DataPath = "";
        /// <summary>读档失败时为 true：本次会话绝不自动保存，避免用空库覆盖掉还能抢救的旧数据。</summary>
        public bool SaveLocked;
        /// <summary>自动恢复成功时向界面提示的来源说明；空字符串表示没有发生恢复。</summary>
        public string RecoveryNotice = "";

        // ---------------- 路径 ----------------

        public static string ExeDir()
        {
            return Path.GetDirectoryName(Application.ExecutablePath);
        }

        static string cachedDataPath;

        public static string ResolveDataPath()
        {
            // 每次调用都往 exe 目录写删探测文件太浪费（启动期会被调十几次），进程内只探一次
            if (cachedDataPath != null) return cachedDataPath;
            cachedDataPath = ResolveDataPathCore();
            return cachedDataPath;
        }

        static string ResolveDataPathCore()
        {
            string env = Environment.GetEnvironmentVariable("QS_DATA");
            if (!string.IsNullOrEmpty(env)) return env;
            string exeDir = ExeDir();
            if (RootWritable(exeDir))
            {
                string exePath = UseDataLayout(exeDir);
                if (!string.IsNullOrEmpty(exePath)) return exePath;
            }
            string fallbackRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickSnip");
            try { Directory.CreateDirectory(fallbackRoot); } catch { }
            string fallbackPath = UseDataLayout(fallbackRoot);
            if (!string.IsNullOrEmpty(fallbackPath)) return fallbackPath;
            return Path.Combine(fallbackRoot, "QuickSnip.data.json");
        }

        public static string DataDirForRoot(string root)
        {
            return Path.Combine(root, "data");
        }

        public static string DataPathUnder(string root)
        {
            return Path.Combine(DataDirForRoot(root), "QuickSnip.data.json");
        }

        const string MigrateTempPrefix = ".quicksnip-migrate-";
        static readonly string[] LegacyDataBases = new string[]
        {
            "QuickSnip.data.json",
            "QuickSnip.sites.json",
            "QuickSnip.clipboard.json",
            "QuickSnip.achievements.json",
            "QuickSnip.jsonhistory.json",
            "QuickSnip.sm4history.json"
        };
        static readonly string[] LegacyDataDirs = new string[]
        {
            "clips",
            "QuickSnip.sites.favicons",
            "backups"
        };

        static bool RootWritable(string root)
        {
            try
            {
                string probe = Path.Combine(root, ".qs_write_test");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        // 运行数据统一放到 <根目录>\data。旧版数据只在 data 还不存在时迁移一次：
        // 先复制到临时目录并校验，再整体改名成 data，成功后才删除老数据；不做永久迁移标记。
        static string UseDataLayout(string root)
        {
            string dataDir = DataDirForRoot(root);
            string dataPath = DataPathUnder(root);
            try
            {
                if (Directory.Exists(dataDir))
                {
                    if (Directory.GetFileSystemEntries(dataDir).Length == 0)
                    {
                        Directory.Delete(dataDir);
                    }
                    else
                    {
                        CleanupMigrateTemps(root);
                        CleanupLegacyDuplicates(root, dataDir);
                        return dataPath;
                    }
                }
                CleanupMigrateTemps(root);
                List<string> files = new List<string>();
                List<string> dirs = new List<string>();
                CollectLegacy(root, files, dirs);
                if (files.Count == 0 && dirs.Count == 0)
                {
                    Directory.CreateDirectory(dataDir);
                    return dataPath;
                }

                string temp = Path.Combine(root, MigrateTempPrefix + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(temp);
                    for (int i = 0; i < files.Count; i++)
                    {
                        string src = files[i];
                        File.Copy(src, Path.Combine(temp, Path.GetFileName(src)), true);
                    }
                    for (int i = 0; i < dirs.Count; i++)
                    {
                        string src = dirs[i];
                        CopyDirectory(src, Path.Combine(temp, Path.GetFileName(src)));
                    }
                    if (!VerifyCopy(temp, files, dirs))
                        throw new IOException("data migration verification failed");
                    Directory.Move(temp, dataDir);
                }
                catch (Exception ex)
                {
                    try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                    Log.W("data migration failed: " + ex.Message);
                    return Path.Combine(root, "QuickSnip.data.json");
                }

                // 整体切换成功后删掉老数据；个别文件删不掉不影响软件使用，下次启动会按同名副本补删。
                for (int i = 0; i < files.Count; i++)
                {
                    try { if (File.Exists(files[i])) File.Delete(files[i]); } catch { }
                }
                for (int i = 0; i < dirs.Count; i++)
                {
                    try { if (Directory.Exists(dirs[i])) Directory.Delete(dirs[i], true); } catch { }
                }
                Log.W("data migrated to " + dataDir + " files=" + files.Count + " dirs=" + dirs.Count);
                return dataPath;
            }
            catch (Exception ex)
            {
                Log.W("data layout failed: " + ex.Message);
                string legacyMain = Path.Combine(root, "QuickSnip.data.json");
                return File.Exists(legacyMain) ? legacyMain : null;
            }
        }

        static void CleanupMigrateTemps(string root)
        {
            try
            {
                string[] stale = Directory.GetDirectories(root, MigrateTempPrefix + "*");
                for (int i = 0; i < stale.Length; i++)
                {
                    try { Directory.Delete(stale[i], true); } catch { }
                }
            }
            catch { }
        }

        static void CollectLegacy(string root, List<string> files, List<string> dirs)
        {
            try
            {
                string[] all = Directory.GetFiles(root);
                Array.Sort(all, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < all.Length; i++)
                {
                    string name = Path.GetFileName(all[i]);
                    if (IsLegacyDataFile(name)) files.Add(all[i]);
                }
            }
            catch { }
            for (int i = 0; i < LegacyDataDirs.Length; i++)
            {
                string d = Path.Combine(root, LegacyDataDirs[i]);
                if (Directory.Exists(d)) dirs.Add(d);
            }
        }

        static bool IsLegacyDataFile(string name)
        {
            if (name.Equals("QuickSnip.version", StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < LegacyDataBases.Length; i++)
            {
                string b = LegacyDataBases[i];
                if (name.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
                if (name.StartsWith(b + ".", StringComparison.OrdinalIgnoreCase))
                {
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return false;
                    return true;
                }
            }
            return false;
        }

        static void CopyDirectory(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            string[] files = Directory.GetFiles(src);
            for (int i = 0; i < files.Length; i++)
                File.Copy(files[i], Path.Combine(dst, Path.GetFileName(files[i])), true);
            string[] dirs = Directory.GetDirectories(src);
            for (int i = 0; i < dirs.Length; i++)
                CopyDirectory(dirs[i], Path.Combine(dst, Path.GetFileName(dirs[i])));
        }

        static bool VerifyCopy(string temp, List<string> files, List<string> dirs)
        {
            for (int i = 0; i < files.Count; i++)
            {
                string src = files[i];
                string dst = Path.Combine(temp, Path.GetFileName(src));
                if (!File.Exists(dst)) return false;
                if (new FileInfo(src).Length != new FileInfo(dst).Length) return false;
            }
            for (int i = 0; i < dirs.Count; i++)
            {
                string src = dirs[i];
                string dst = Path.Combine(temp, Path.GetFileName(src));
                if (!DirectoryMirrors(src, dst)) return false;
            }
            return true;
        }

        static bool DirectoryMirrors(string src, string dst)
        {
            if (!Directory.Exists(dst)) return false;
            string[] files = Directory.GetFiles(src);
            for (int i = 0; i < files.Length; i++)
            {
                string target = Path.Combine(dst, Path.GetFileName(files[i]));
                if (!File.Exists(target)) return false;
                if (new FileInfo(files[i]).Length != new FileInfo(target).Length) return false;
            }
            string[] dirs = Directory.GetDirectories(src);
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!DirectoryMirrors(dirs[i], Path.Combine(dst, Path.GetFileName(dirs[i])))) return false;
            }
            return true;
        }

        static void CleanupLegacyDuplicates(string root, string dataDir)
        {
            try
            {
                string[] all = Directory.GetFiles(root);
                for (int i = 0; i < all.Length; i++)
                {
                    string src = all[i];
                    string name = Path.GetFileName(src);
                    if (!IsLegacyDataFile(name)) continue;
                    string dst = Path.Combine(dataDir, name);
                    try
                    {
                        if (File.Exists(dst) && new FileInfo(src).Length == new FileInfo(dst).Length)
                            File.Delete(src);
                    }
                    catch { }
                }
            }
            catch { }
            for (int i = 0; i < LegacyDataDirs.Length; i++)
            {
                string src = Path.Combine(root, LegacyDataDirs[i]);
                if (!Directory.Exists(src)) continue;
                string dst = Path.Combine(dataDir, LegacyDataDirs[i]);
                try
                {
                    if (DirectoryMirrors(src, dst)) Directory.Delete(src, true);
                }
                catch { }
            }
        }

        // ---------------- 读写 ----------------

        public static Store Load()
        {
            Store s = null;
            string path = ResolveDataPath();
            if (File.Exists(path))
            {
                try
                {
                    string raw = File.ReadAllText(path, Encoding.UTF8);
                    // 1.2.0 首次迁移前留一份原件，迁移规则出错时还能回到老配置。
                    if (raw.IndexOf("\"tabSites\"", StringComparison.Ordinal) < 0)
                    {
                        string mb = path + ".bak-premigrate";
                        if (!File.Exists(mb)) File.Copy(path, mb, true);
                    }
                    s = FromText(raw);
                }
                catch (Exception ex)
                {
                    string broken = Backup(path);
                    Store recovered = null;
                    string from = TryRecover(path, out recovered);
                    if (recovered != null)
                    {
                        recovered.DataPath = path;
                        recovered.RecoveryNotice = "主数据文件读取失败，已自动从备份恢复：" + Path.GetFileName(from);
                        bool written = WriteRecovered(path, recovered.ToJson());
                        if (!written)
                        {
                            recovered.SaveLocked = true;
                            recovered.RecoveryNotice = "已从备份读取，但主文件暂时无法写入；本次运行不会自动保存。";
                        }
                        s = recovered;
                    }
                    else
                    {
                        ConfirmForm.Tell(null, "QuickSnip", "数据文件读取失败，已备份为 .broken 文件；没有找到可用的自动备份。\n本次运行不会自动保存，原来的文件不会被覆盖。\n\n" + ex.Message);
                        s = new Store();
                        s.SaveLocked = true;
                    }
                }
            }
            if (s == null) s = new Store();
            s.DataPath = path;
            if (s.Snippets == null) s.Snippets = new List<Snippet>();
            return s;
        }

        static string Backup(string path)
        {
            string target = path + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            try { File.Copy(path, target, true); return target; }
            catch { return ""; }
        }

        /// <summary>按“最近的轮转备份优先”的顺序查找一个可解析的备份。</summary>
        static string TryRecover(string path, out Store recovered)
        {
            recovered = null;
            List<string> files = new List<string>();
            string[] fixedNames = { path + ".bak1", path + ".bak2", path + ".bak" };
            for (int i = 0; i < fixedNames.Length; i++) if (File.Exists(fixedNames[i])) files.Add(fixedNames[i]);
            try
            {
                string dir = Path.GetDirectoryName(path);
                string pat = Path.GetFileName(path) + ".bak-*";
                string[] stamped = Directory.GetFiles(dir, pat);
                Array.Sort(stamped, StringComparer.OrdinalIgnoreCase);
                for (int i = stamped.Length - 1; i >= 0; i--)
                {
                    string n = Path.GetFileName(stamped[i]);
                    if (n.IndexOf(".broken-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    // .bak-premigrate 也匹配 .bak-*，但它是最老的迁移前原件，必须排在时间戳备份之后（下方单独补入）
                    if (n.EndsWith(".bak-premigrate", StringComparison.OrdinalIgnoreCase)) continue;
                    files.Add(stamped[i]);
                }
            }
            catch { }
            string premigrate = path + ".bak-premigrate";
            if (File.Exists(premigrate)) files.Add(premigrate);
            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    string txt = File.ReadAllText(files[i], Encoding.UTF8);
                    Store st = FromText(txt);
                    if (st != null) { recovered = st; return files[i]; }
                }
                catch { }
            }
            return "";
        }

        static bool WriteRecovered(string path, string json)
        {
            try
            {
                string tmp = path + ".recover.tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                try { File.Replace(tmp, path, null); }
                catch { File.Copy(tmp, path, true); try { File.Delete(tmp); } catch { } }
                return true;
            }
            catch { return false; }
        }

        /// <summary>启动时探一次数据目录及已有数据文件是否可写（便携 exe 可能被放到 Program Files，或数据文件被设为只读/占用）。</summary>
        public bool ProbeWritable()
        {
            try
            {
                if (string.IsNullOrEmpty(DataPath)) DataPath = ResolveDataPath();
                string dir = Path.GetDirectoryName(DataPath);
                // QS_DATA 可能指向一个还没创建的目录：先建出来，再探写；相对路径（无目录部分）按当前目录算
                if (string.IsNullOrEmpty(dir)) dir = ".";
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".qs_write_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                // 目录可写不代表已有数据文件可写：只读属性、独占占用都会让保存失败。
                // 只检查本次会用到的正式数据文件，不碰 .bak / .broken 等历史备份。
                string[] activeFiles = new string[]
                {
                    DataPath,
                    SitesStore.DataPath(),
                    ClipStore.JsonPath(),
                    JsonHistory.FilePath(),
                    Sm4History.FilePath(),
                    Achievements.FilePath()
                };
                for (int i = 0; i < activeFiles.Length; i++)
                {
                    string f = activeFiles[i];
                    if (string.IsNullOrEmpty(f) || !File.Exists(f)) continue;
                    FileAttributes attr = File.GetAttributes(f);
                    if ((attr & FileAttributes.ReadOnly) != 0)
                        throw new UnauthorizedAccessException("data file is read-only: " + f);
                    using (FileStream fs = File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                    {
                        // 能打开就说明当前进程可以写，立刻关闭，不修改内容
                    }
                }
                DataWritable = true;
            }
            catch (Exception ex)
            {
                DataWritable = false;
                Log.W("data not writable: " + ex.Message + " path=" + DataPath);
            }
            return DataWritable;
        }

        public bool Save()
        {
            // 读档失败的会话里数据是空的/不完整的，写回去等于把用户原来的库清空；
            // 这里直接跳过，保留磁盘上的原文件与 .broken 备份，让用户有机会手工恢复。
            if (SaveLocked) { Log.W("store save skipped (load failed)"); return false; }
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (string.IsNullOrEmpty(DataPath)) DataPath = ResolveDataPath();
                string tmp = DataPath + ".tmp";
                File.WriteAllText(tmp, ToJson(), new UTF8Encoding(false));
                if (File.Exists(DataPath))
                {
                    // 先留一份昨天的备份，再原子替换，避免杀软/断电导致数据全丢
                    // 备份轮转：bak2 ← bak1 ← 当前，避免某次坏数据把唯一的好备份覆盖掉
                    try
                    {
                        string b1 = DataPath + ".bak1", b2 = DataPath + ".bak2", oldBak = DataPath + ".bak";
                        if (!File.Exists(b1) && File.Exists(oldBak)) File.Move(oldBak, b1);
                        if (File.Exists(b1))
                        {
                            if (File.Exists(b2)) File.Delete(b2);
                            File.Move(b1, b2);
                        }
                        File.Copy(DataPath, b1, true);
                    }
                    catch { }
                    try { File.Replace(tmp, DataPath, null); }
                    catch
                    {
                        // 绝不先删原文件：复制失败顶多这次没存上，删了就全丢了
                        File.Copy(tmp, DataPath, true);
                        try { File.Delete(tmp); } catch { }
                    }
                }
                else File.Move(tmp, DataPath);
                if (sw.ElapsedMilliseconds >= 50) Log.W("store save slow: " + sw.ElapsedMilliseconds + "ms snippets=" + Snippets.Count);
                return true;
            }
            catch (Exception ex)
            {
                // 保存在热键/剪贴板回调链上，弹窗会打断粘贴流程，只记日志
                Log.W("store save failed (" + sw.ElapsedMilliseconds + "ms): " + ex.Message);
                return false;
            }
        }

        public string ToJson()
        {
            JsonWriter w = new JsonWriter();
            w.BeginObject(null);
            w.Int("version", FormatVersion);
            w.Str("hotkey", Hotkey);
            w.Str("theme", ThemeMode);
            w.Str("jsonHotkey", JsonHotkey);
            w.Str("clipHotkey", ClipHotkey);
            w.Str("libHotkey", LibHotkey);
            w.Str("sm4Hotkey", Sm4Hotkey);
            w.Str("sitesHotkey", SitesHotkey);
            w.Str("tabOrder", TabOrder);
            w.BeginArray("groups");
            for (int gi = 0; gi < GroupList.Count; gi++) w.Val(GroupList[gi]);
            w.EndArray();
            w.Bool("tabSm4", TabSm4);
            w.Bool("tabJson", TabJson);
            w.Bool("tabClip", TabClip);
            w.Bool("tabLib", TabLib);
            w.Bool("tabSites", TabSites);
            w.Str("sm4Key", Sm4Key);
            w.Str("sm4Iv", Sm4Iv);
            w.Int("sm4Mode", Sm4Mode);
            w.Int("sm4Pad", Sm4Pad);
            w.Int("sm4KeyFmt", Sm4KeyFmt);
            w.Int("sm4DataFmt", Sm4DataFmt);
            w.Str("sm4Key2", Sm4Key2);
            w.Str("sm4Iv2", Sm4Iv2);
            w.Int("sm4Mode2", Sm4Mode2);
            w.Int("sm4Pad2", Sm4Pad2);
            w.Int("sm4KeyFmt2", Sm4KeyFmt2);
            w.Int("sm4DataFmt2", Sm4DataFmt2);
            w.Bool("autoStart", AutoStart);
            w.Int("defaultPasteMode", DefaultPasteMode);
            w.Bool("restoreClipboard", RestoreClipboard);
            w.Int("clipKeepDays", ClipKeepDays);
            w.Str("clipExcludeRules", ClipExcludeRules ?? "");
            w.Int("autoBackupMode", AutoBackupMode);
            w.Str("autoBackupDir", AutoBackupDir ?? "");
            w.Int("autoBackupKeep", AutoBackupKeep);
            w.Bool("autoEnter", AutoEnter);
            w.Int("count", Snippets.Count);
            w.BeginArray("snippets");
            for (int i = 0; i < Snippets.Count; i++)
            {
                Snippet s = Snippets[i];
                w.BeginObject(null);
                w.Str("id", s.Id);
                w.Str("title", s.Title);
                w.Str("keywords", s.Keywords);
                w.Str("content", s.Content);
                w.Str("group", s.Group);
                w.Bool("enabled", s.Enabled);
                w.Int("pasteMode", s.PasteMode);
                w.Bool("enterAfter", s.EnterAfter);
                w.Int("clipAction", s.ClipAction);
                w.Str("hotkey", s.Hotkey);
                w.Int("useCount", s.UseCount);
                w.Date("created", s.Created);
                w.EndObject();
            }
            w.EndArray();
            w.EndObject();
            return w.ToString();
        }

        public static Store FromText(string text)
        {
            string t = (text ?? "").TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            if (t.Length == 0) throw new FormatException("数据文件内容为空");
            object root = Json.Parse(t);
            Dictionary<string, object> o = root as Dictionary<string, object>;
            if (o == null) throw new FormatException("数据文件根节点不是 JSON 对象");
            object rawSnippets;
            if (!o.TryGetValue("snippets", out rawSnippets) || !(rawSnippets is List<object>))
                throw new FormatException("数据文件缺少 snippets 数组");
            Store st = FromJson(o);
            st.SyncGroups();   // 老数据没有 groups 字段：把片段里出现过的分组补进有序列表
            return st;
        }

        public static string MigrateTabOrder(string raw, bool legacyData)
        {
            if (raw == null) raw = "lib,clip,sites,json,sm4";
            string[] allKeys = { "lib", "clip", "sites", "json", "sm4" };
            List<string> tokens = new List<string>();
            string[] parts = raw.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string k = parts[i].Trim().ToLowerInvariant();
                if (k.Length == 0) continue;
                bool valid = false;
                for (int j = 0; j < allKeys.Length; j++) if (allKeys[j] == k) { valid = true; break; }
                if (!valid || tokens.Contains(k)) continue;
                tokens.Add(k);
            }
            if (!tokens.Contains("sites"))
            {
                int at = tokens.IndexOf("clip");
                if (at >= 0) tokens.Insert(at + 1, "sites");
                else
                {
                    at = tokens.IndexOf("lib");
                    if (at >= 0) tokens.Insert(at + 1, "sites");
                    else tokens.Insert(0, "sites");
                }
            }
            for (int i = 0; i < allKeys.Length; i++)
                if (!tokens.Contains(allKeys[i])) tokens.Add(allKeys[i]);
            return string.Join(",", tokens.ToArray());
        }

        public static Store FromJson(object root)
        {
            Dictionary<string, object> o = Json.Obj(root);
            Store s = new Store();
            s.Hotkey = Json.Str(o, "hotkey", "Ctrl+Alt+Space");
            s.ThemeMode = Json.Str(o, "theme", "system");
            s.JsonHotkey = Json.Str(o, "jsonHotkey", "Ctrl+Alt+J");
            if (string.IsNullOrEmpty(s.JsonHotkey)) s.JsonHotkey = "Ctrl+Alt+J";
            s.ClipHotkey = Json.Str(o, "clipHotkey", "Alt+V");
            if (string.IsNullOrEmpty(s.ClipHotkey)) s.ClipHotkey = "Alt+V";
            s.LibHotkey = Json.Str(o, "libHotkey", "Ctrl+Alt+Space");
            if (string.IsNullOrEmpty(s.LibHotkey)) s.LibHotkey = "Ctrl+Alt+Space";
            s.Sm4Hotkey = Json.Str(o, "sm4Hotkey", "Ctrl+Alt+M");
            if (string.IsNullOrEmpty(s.Sm4Hotkey)) s.Sm4Hotkey = "Ctrl+Alt+M";
            s.SitesHotkey = Json.Str(o, "sitesHotkey", "Ctrl+Alt+O");
            if (string.IsNullOrEmpty(s.SitesHotkey)) s.SitesHotkey = "Ctrl+Alt+O";
            bool hasTabOrder = o.ContainsKey("tabOrder");
            s.TabOrder = Json.Str(o, "tabOrder", "lib,clip,sites,json,sm4");
            s.GroupList.Clear();
            List<object> grps = Json.Arr(o, "groups");
            for (int gi = 0; gi < grps.Count; gi++)
            {
                string gname = Convert.ToString(grps[gi]);
                if (!string.IsNullOrEmpty(gname) && !s.GroupList.Contains(gname)) s.GroupList.Add(gname);
            }
            s.TabJson = Json.Bool(o, "tabJson", true);
            s.TabClip = Json.Bool(o, "tabClip", true);
            s.TabLib = Json.Bool(o, "tabLib", true);
            s.TabSm4 = Json.Bool(o, "tabSm4", true);
            s.TabSites = Json.Bool(o, "tabSites", true);
            s.Sm4Key = Json.Str(o, "sm4Key", "");
            s.Sm4Iv = Json.Str(o, "sm4Iv", "");
            s.Sm4Mode = Json.Int(o, "sm4Mode", 0);
            s.Sm4Pad = Json.Int(o, "sm4Pad", 0);
            s.Sm4KeyFmt = Json.Int(o, "sm4KeyFmt", 0);
            s.Sm4DataFmt = Json.Int(o, "sm4DataFmt", 0);
            s.Sm4Key2 = Json.Str(o, "sm4Key2", "");
            s.Sm4Iv2 = Json.Str(o, "sm4Iv2", "");
            s.Sm4Mode2 = Json.Int(o, "sm4Mode2", 0);
            s.Sm4Pad2 = Json.Int(o, "sm4Pad2", 0);
            s.Sm4KeyFmt2 = Json.Int(o, "sm4KeyFmt2", 0);
            s.Sm4DataFmt2 = Json.Int(o, "sm4DataFmt2", 0);
            s.TabOrder = MigrateTabOrder(s.TabOrder, hasTabOrder);
            if (string.Equals(s.LibHotkey, "Alt+Z", StringComparison.OrdinalIgnoreCase)) s.LibHotkey = "Ctrl+Alt+Space";
            s.AutoStart = Json.Bool(o, "autoStart", false);
            s.DefaultPasteMode = Json.Int(o, "defaultPasteMode", 0);
            s.RestoreClipboard = Json.Bool(o, "restoreClipboard", true);
            s.ClipKeepDays = Json.Int(o, "clipKeepDays", 0);
            if (s.ClipKeepDays < 0) s.ClipKeepDays = 0;
            if (s.ClipKeepDays > MaxClipKeepDays) s.ClipKeepDays = MaxClipKeepDays;
            s.ClipExcludeRules = Json.Str(o, "clipExcludeRules", "");
            if (s.ClipExcludeRules != null && s.ClipExcludeRules.Length > 4000) s.ClipExcludeRules = s.ClipExcludeRules.Substring(0, 4000);
            s.AutoBackupMode = Json.Int(o, "autoBackupMode", 0);
            if (s.AutoBackupMode < 0 || s.AutoBackupMode > 2) s.AutoBackupMode = 0;
            s.AutoBackupDir = Json.Str(o, "autoBackupDir", "");
            if (s.AutoBackupDir != null && s.AutoBackupDir.Length > 1000) s.AutoBackupDir = s.AutoBackupDir.Substring(0, 1000);
            s.AutoBackupKeep = Json.Int(o, "autoBackupKeep", 5);
            if (s.AutoBackupKeep < 1) s.AutoBackupKeep = 5;
            if (s.AutoBackupKeep > 50) s.AutoBackupKeep = 50;
            s.AutoEnter = Json.Bool(o, "autoEnter", false);
            List<object> arr = Json.Arr(o, "snippets");
            for (int i = 0; i < arr.Count; i++)
            {
                Dictionary<string, object> d = Json.Obj(arr[i]);
                if (d.Count == 0) continue;
                Snippet sn = new Snippet();
                sn.Id = Json.Str(d, "id", Guid.NewGuid().ToString("N"));
                sn.Title = Json.Str(d, "title", "");
                sn.Keywords = Json.Str(d, "keywords", "");
                sn.Content = Json.Str(d, "content", "");
                sn.Group = Json.Str(d, "group", "");
                sn.Enabled = Json.Bool(d, "enabled", true);
                sn.PasteMode = Json.Int(d, "pasteMode", 0);
                sn.EnterAfter = Json.Bool(d, "enterAfter", false);
                sn.ClipAction = Json.Int(d, "clipAction", 0);
                sn.Hotkey = Json.Str(d, "hotkey", "");
                sn.UseCount = Json.Int(d, "useCount", 0);
                sn.Created = Json.Date(d, "created", DateTime.Now);
                s.Snippets.Add(sn);
            }
            return s;
        }

        // ---------------- 导入导出 ----------------

        public void ExportTo(string path)
        {
            File.WriteAllText(path, ToJson(), new UTF8Encoding(false));
        }

        bool HasId(string id)
        {
            for (int i = 0; i < Snippets.Count; i++)
                if (Snippets[i].Id == id) return true;
            return false;
        }

        /// <summary>把另一个备份文件里的片段并进来，返回新增条数。只支持 JSON。</summary>
        public int ImportMerge(string path)
        {
            Store other = FromText(File.ReadAllText(path, Encoding.UTF8));
            // 写盘失败时要把内存里的片段和分组一起退回导入前，不能留下“界面显示已导入、重启却消失”的半截状态
            List<Snippet> oldSnippets = new List<Snippet>(Snippets);
            List<string> oldGroups = new List<string>(GroupList);
            int added = 0;
            try
            {
                for (int i = 0; i < other.Snippets.Count; i++)
                {
                    Snippet s = other.Snippets[i];
                    if (s == null) continue;
                    if (string.IsNullOrEmpty(s.Id)) s.Id = Guid.NewGuid().ToString("N");
                    while (HasId(s.Id)) s.Id = Guid.NewGuid().ToString("N");
                    // 导入的片段不能抢走已有片段的关键字/热键：重复关键字会让搜索同时命中两条、
                    // 编辑时还被“关键字重复了”拦下；重复热键（含页面热键）会让后注册的那个悄悄失效。
                    s.Keywords = FilterImportKeywords(s.Keywords);
                    string hk = (s.Hotkey ?? "").Trim();
                    if (hk.Length > 0 && IsHotkeyTaken(hk))
                    {
                        Log.W("import: drop conflicting hotkey [" + hk + "] of snippet [" + s.Title + "]");
                        s.Hotkey = "";
                    }
                    Snippets.Add(s);
                    added++;
                }
                SyncGroups();
                if (!Save())
                    throw new IOException("导入的片段未能写入磁盘，已取消导入。请检查数据目录是否可写或被占用。");
                return added;
            }
            catch
            {
                Snippets.Clear();
                Snippets.AddRange(oldSnippets);
                GroupList.Clear();
                GroupList.AddRange(oldGroups);
                throw;
            }
        }

        /// <summary>
        /// 应用统一备份里的文本快贴数据（只改内存，不写盘由调用方负责保存和回滚）。
        /// replace=true 时完整替换片段与分组（保留空分组和原顺序）；否则按导入合并规则去重。
        /// </summary>
        public int ApplyBackupSnippets(List<string> groups, List<Snippet> items, bool replace)
        {
            if (replace)
            {
                Snippets.Clear();
                GroupList.Clear();
            }
            if (groups != null)
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    string g = groups[i] ?? "";
                    if (g.Length == 0) continue;
                    if (!GroupList.Contains(g)) GroupList.Add(g);
                }
            }
            int added = 0;
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    Snippet s = items[i];
                    if (s == null) continue;
                    if (string.IsNullOrEmpty(s.Id)) s.Id = Guid.NewGuid().ToString("N");
                    while (HasId(s.Id)) s.Id = Guid.NewGuid().ToString("N");
                    if (!replace)
                    {
                        // 合并导入不能抢已有片段的关键字/热键（和旧版导入规则一致）
                        s.Keywords = FilterImportKeywords(s.Keywords);
                    }
                    string hk = (s.Hotkey ?? "").Trim();
                    if (hk.Length > 0 && Hotkeys.IsBuiltinSearchKey(hk))
                    {
                        // 内置 Ctrl+K / Ctrl+F 是主窗口内搜索快捷键，备份里即使带了也不能恢复成全局热键
                        Log.W("backup import: drop builtin-search hotkey [" + hk + "] of snippet [" + s.Title + "]");
                        s.Hotkey = "";
                    }
                    else if (hk.Length > 0 && IsHotkeyTaken(hk))
                    {
                        Log.W("backup import: drop conflicting hotkey [" + hk + "] of snippet [" + s.Title + "]");
                        s.Hotkey = "";
                    }
                    Snippets.Add(s);
                    added++;
                }
            }
            SyncGroups();
            return added;
        }

        /// <summary>导入时只保留库里还没被别的片段占用的关键字（大小写不敏感，同批导入内部也去重）。</summary>
        string FilterImportKeywords(string csv)
        {
            string[] ks = Snippet.KeyList(csv);
            List<string> keep = new List<string>();
            for (int k = 0; k < ks.Length; k++)
            {
                string key = ks[k];
                if (key.Length == 0) continue;
                bool dup = false;
                for (int j = 0; j < keep.Count; j++)
                    if (string.Equals(keep[j], key, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (dup) continue;
                bool taken = false;
                for (int i = 0; i < Snippets.Count && !taken; i++)
                {
                    Snippet sn = Snippets[i];
                    if (sn == null) continue;
                    string[] mine = sn.KeyList();
                    for (int m = 0; m < mine.Length; m++)
                        if (string.Equals(mine[m], key, StringComparison.OrdinalIgnoreCase)) { taken = true; break; }
                }
                if (!taken) keep.Add(key);
            }
            return string.Join(", ", keep.ToArray());
        }

        /// <summary>该热键是否已被现有片段（含同批先导入的）或页面热键占用。</summary>
        bool IsHotkeyTaken(string hk)
        {
            hk = (hk ?? "").Trim();
            if (hk.Length == 0) return false;
            if (Hotkeys.IsBuiltinSearchKey(hk)) return true;
            for (int i = 0; i < Snippets.Count; i++)
            {
                Snippet sn = Snippets[i];
                if (sn == null) continue;
                if (Hotkeys.Same(sn.Hotkey, hk)) return true;
            }
            if (Hotkeys.Same(LibHotkey, hk)) return true;
            if (Hotkeys.Same(ClipHotkey, hk)) return true;
            if (Hotkeys.Same(JsonHotkey, hk)) return true;
            if (Hotkeys.Same(Sm4Hotkey, hk)) return true;
            if (Hotkeys.Same(SitesHotkey, hk)) return true;
            return false;
        }

        // ---------------- 查询 ----------------

        /// <summary>把搜索框内容拆成空格分隔的关键词（忽略重复词，最多 8 个）。</summary>
        public static string[] SplitSearchTerms(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return new string[0];
            string[] raw = q.Split(new char[] { ' ', '\t', '\r', '\n', '\u3000' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> terms = new List<string>();
            for (int i = 0; i < raw.Length && terms.Count < 8; i++)
            {
                string t = raw[i].Trim();
                if (t.Length == 0) continue;
                bool seen = false;
                for (int j = 0; j < terms.Count; j++)
                    if (string.Equals(terms[j], t, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                if (!seen) terms.Add(t);
            }
            return terms.ToArray();
        }

        public static bool ContainsAllTerms(string[] terms, string a, string b, string c)
        {
            if (terms == null || terms.Length == 0) return true;
            for (int i = 0; i < terms.Length; i++)
            {
                string t = terms[i];
                if (!ContainsText(a, t) && !ContainsText(b, t) && !ContainsText(c, t)) return false;
            }
            return true;
        }

        static bool ContainsText(string s, string q)
        {
            return s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public List<Snippet> Search(string query)
        {
            List<Snippet> hits = new List<Snippet>();
            string q = (query ?? "").Trim();
            string[] terms = SplitSearchTerms(q);
            // 分数只算一次：以前排序比较器里又调 Score，n 条片段排一次序会把正文
            // ToLower 几十次，正文一长搜索框每敲一个字都明显卡。
            Dictionary<Snippet, int> scores = new Dictionary<Snippet, int>();
            for (int i = 0; i < Snippets.Count; i++)
            {
                Snippet s = Snippets[i];
                if (!s.Enabled) continue;
                int score = 0;
                if (q.Length > 0)
                {
                    bool all = true;
                    for (int k = 0; k < terms.Length; k++)
                    {
                        int one = Score(s, terms[k]);
                        if (one <= 0) { all = false; break; }
                        score += one;
                    }
                    if (!all) continue;
                }
                hits.Add(s); scores[s] = score;
            }
            hits.Sort(delegate (Snippet a, Snippet b)
            {
                int sa, sb;
                scores.TryGetValue(a, out sa);
                scores.TryGetValue(b, out sb);
                if (sa != sb) return sb.CompareTo(sa);
                if (a.UseCount != b.UseCount) return b.UseCount.CompareTo(a.UseCount);
                return string.Compare(a.Title, b.Title, StringComparison.CurrentCulture);
            });
            return hits;
        }

        static int Score(Snippet s, string q)
        {
            int best = 0;
            string[] keys = s.KeyList();
            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                if (string.Equals(k, q, StringComparison.OrdinalIgnoreCase)) best = Math.Max(best, 100);
                else if (k.StartsWith(q, StringComparison.OrdinalIgnoreCase)) best = Math.Max(best, 85);
                else if (k.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) best = Math.Max(best, 65);
            }
            string title = s.Title ?? "";
            if (string.Equals(title, q, StringComparison.OrdinalIgnoreCase)) best = Math.Max(best, 80);
            else if (title.StartsWith(q, StringComparison.OrdinalIgnoreCase)) best = Math.Max(best, 60);
            else if (title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) best = Math.Max(best, 45);
            string content = s.Content ?? "";
            if (content.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) best = Math.Max(best, 20);
            return best;
        }

        public List<string> Groups()
        {
            // 分组是独立实体，顺序由 GroupList 决定（不再从片段去重推导）
            return new List<string>(GroupList);
        }

        /// <summary>确保 GroupList 与片段一致：片段里出现但列表里没有的分组补到末尾。</summary>
        public void SyncGroups()
        {
            for (int i = 0; i < Snippets.Count; i++)
            {
                string g = Snippets[i].Group ?? "";
                if (g.Length > 0 && !GroupList.Contains(g)) GroupList.Add(g);
            }
        }

        public int CountInGroup(string g)
        {
            int n = 0;
            for (int i = 0; i < Snippets.Count; i++)
                if ((Snippets[i].Group ?? "") == (g ?? "")) n++;
            return n;
        }

        /// <summary>检查这批关键字是否已被别的片段占用（excludeId 是自己），占用则返回那个关键字。</summary>
        public string FindKeywordOwner(string csv, string excludeId)
        {
            if (string.IsNullOrEmpty(csv)) return null;
            // 必须和 Snippet.KeyList 用同一套分隔符，否则中文逗号/分号/空格写的重复关键字查不出来
            string[] ks = Snippet.KeyList(csv);
            for (int k = 0; k < ks.Length; k++)
            {
                string key = ks[k];
                if (key.Length == 0) continue;
                for (int i = 0; i < Snippets.Count; i++)
                {
                    Snippet sn = Snippets[i];
                    if (sn.Id == excludeId) continue;
                    string[] mine = Snippet.KeyList(sn.Keywords);
                    for (int m = 0; m < mine.Length; m++)
                        if (string.Equals(mine[m], key, StringComparison.OrdinalIgnoreCase)) return key;
                }
            }
            return null;
        }

        public void SeedIfEmpty()
        {
            if (Snippets.Count > 0) return;
            GroupList.Add("常用");
            GroupList.Add("工作");
            Snippets.Add(New("邮箱", "mail, youxiang", "your.name@example.com", "常用"));
            Snippets.Add(New("今日日期", "date, rq", "{date}", "常用"));
            Snippets.Add(New("邮件签名", "sign, qm", "此致\n敬礼\n\n{input:你的名字}\n{date}", "常用"));
            Snippets.Add(New("工作周报模板", "week, zb", "【本周完成】\n1. {input:本周事项一}\n\n【下周计划】\n1. {input:下周事项一}\n\n【风险与问题】\n- 暂无", "工作"));
        }

        static Snippet New(string title, string keys, string content, string group)
        {
            Snippet s = new Snippet();
            s.Id = Guid.NewGuid().ToString("N");
            s.Title = title;
            s.Keywords = keys;
            s.Content = content;
            s.Group = group;
            s.Created = DateTime.Now;
            return s;
        }
    }

    internal static class Placeholders
    {
        public delegate string PromptHandler(string message);

        /// <summary>Expands placeholders. caret is the index of {cursor} in the result, or -1.
        /// canceled 为 true 表示用户在 {input} 弹窗里点了取消，调用方应中止本次插入。</summary>
        public static string Expand(string content, PromptHandler prompt, out int caret, out bool canceled)
        {
            caret = -1;
            canceled = false;
            if (content == null) return "";
            StringBuilder sb = new StringBuilder(content.Length + 32);
            int i = 0;
            while (i < content.Length)
            {
                char c = content[i];
                if (c != '{') { sb.Append(c); i++; continue; }
                if (i + 1 < content.Length && content[i + 1] == '{') { sb.Append('{'); i += 2; continue; }
                int end = content.IndexOf('}', i + 1);
                if (end < 0) { sb.Append(c); i++; continue; }
                string token = content.Substring(i + 1, end - i - 1).Trim();
                string value = null;
                if (IsToken(token, "date", "日期")) value = SafeDate(FormatOf(token, "yyyy-MM-dd"));
                else if (IsToken(token, "time", "时间")) value = SafeDate(FormatOf(token, "HH:mm"));
                else if (IsToken(token, "datetime", "现在")) value = SafeDate(FormatOf(token, "yyyy-MM-dd HH:mm:ss"));
                else if (IsToken(token, "clipboard", "剪贴板")) { try { value = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { value = ""; } }
                else if (IsToken(token, "uuid", "guid")) value = Guid.NewGuid().ToString("D");
                else if (IsToken(token, "cursor", "光标")) { caret = sb.Length; value = ""; }
                else if (IsToken(token, "input", "输入"))
                {
                    if (prompt == null) value = "";
                    else
                    {
                        value = prompt(ArgOf(token) ?? "请输入内容");
                        if (value == null) { canceled = true; return null; }
                    }
                }
                else if (IsToken(token, "random", "随机")) value = RandomValue(ArgOf(token));
                if (value == null)
                {
                    // 不认识的 {...} 原样保留，但只输出第一个 '{' 继续往后扫。
                    // 不能直接整段跳到 '}'：JSON/代码里的字面量 '{' 会把后面真正有效的占位符
                    // 一起当成未知 token 吞掉，例如 {"d":"{date}"} 里的 {date} 原本不会展开。
                    sb.Append(c);
                    i++;
                    continue;
                }
                sb.Append(value);
                i = end + 1;
            }
            return sb.ToString();
        }

        static bool IsToken(string token, string en, string cn)
        {
            if (token.Equals(en, StringComparison.OrdinalIgnoreCase)) return true;
            if (token.Equals(cn, StringComparison.CurrentCultureIgnoreCase)) return true;
            string lower = token.ToLowerInvariant();
            if (lower.StartsWith(en + ":") || lower.StartsWith(en + "：")) return true;
            string cnLower = cn.ToLowerInvariant();
            if (lower.StartsWith(cnLower + "：") || lower.StartsWith(cnLower + ":")) return true;
            return false;
        }

        static string ArgOf(string token)
        {
            // 参数分隔符可能是英文冒号或中文全角冒号，且参数本身也可能带冒号
            // （例如 {日期：yyyy-MM-dd HH:mm}），必须取位置更靠前的那个分隔符。
            int ascii = token.IndexOf(':');
            int full = token.IndexOf('：');
            int idx = ascii < 0 ? full : (full < 0 ? ascii : Math.Min(ascii, full));
            if (idx < 0) return null;
            string a = token.Substring(idx + 1);
            return a.Length == 0 ? null : a;
        }

        static string FormatOf(string token, string def)
        {
            string a = ArgOf(token);
            return string.IsNullOrEmpty(a) ? def : a;
        }

        // 用户写的格式串可能是非法的（例如 {date:q}），不能让它抛异常把整次插入搞挂
        static string SafeDate(string fmt)
        {
            try { return DateTime.Now.ToString(fmt); } catch { return DateTime.Now.ToString("yyyy-MM-dd"); }
        }

        static string RandomValue(string arg)
        {
            Random r = new Random(Guid.NewGuid().GetHashCode());
            if (string.IsNullOrEmpty(arg)) return r.Next(1, 100).ToString();
            // 区间两端都可能是负数（如 -5--1）：跳过开头的负号再找区间分隔的 '-'，
            // 否则 dash=0 会被当成“不是区间”，结果变成从参数字符里随机抽一个字符。
            int dash = arg[0] == '-' ? arg.IndexOf('-', 1) : arg.IndexOf('-');
            if (dash > 0)
            {
                int lo, hi;
                if (int.TryParse(arg.Substring(0, dash), out lo) && int.TryParse(arg.Substring(dash + 1), out hi))
                {
                    if (hi < lo) { int t = lo; lo = hi; hi = t; }
                    long span = (long)hi - (long)lo + 1L;
                    long v = lo + (long)(r.NextDouble() * span);
                    if (v > hi) v = hi;
                    return v.ToString();
                }
            }
            // 按“字符”（含完整代理对）随机取，不能直接取 UTF-16 code unit，
            // 否则列表里有 emoji 等增补平面字符时会抽到半个代理项，生成乱码
            int count = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                if (char.IsHighSurrogate(arg[i]) && i + 1 < arg.Length && char.IsLowSurrogate(arg[i + 1])) i++;
                count++;
            }
            int pick = r.Next(0, count);
            for (int i = 0; i < arg.Length; i++)
            {
                bool pair = char.IsHighSurrogate(arg[i]) && i + 1 < arg.Length && char.IsLowSurrogate(arg[i + 1]);
                if (pick == 0) return pair ? arg.Substring(i, 2) : arg.Substring(i, 1);
                if (pair) i++;
                pick--;
            }
            return arg.Substring(arg.Length - 1);
        }
    }
}
