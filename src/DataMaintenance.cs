using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace QuickSnip
{
    public sealed class DataStats
    {
        public long MainBytes, ClipBytes, SitesBytes, JsonHistBytes, Sm4HistBytes, AchBytes, ClipsBytes, FaviconsBytes, BackupBytes;
        public int ClipFiles, FaviconFiles, BackupFiles;
        public long CleanableBytes;
        public int CleanableFiles;      // .bak-* / .broken-* / .corrupt-* / .restore-* / .before-restore-* / 根目录 .tmp 临时文件
        public int OrphanClipFiles;
        public int OrphanFaviconFiles;

        public long TotalBytes
        {
            get
            {
                return MainBytes + ClipBytes + SitesBytes + JsonHistBytes + Sm4HistBytes + AchBytes
                    + ClipsBytes + FaviconsBytes + BackupBytes;
            }
        }
    }

    public sealed class CleanupResult
    {
        public int DeletedFiles;
        public long FreedBytes;
    }

    public sealed class AutoBackupResult
    {
        public bool Ran;
        public bool Ok;
        public string Path = "";
        public string Error = "";
        public int Pruned;
    }

    /// <summary>自动完整备份：按天/每周导出，保留最近 N 份，与手动「导出完整备份」内容一致。</summary>
    public static class AutoBackupService
    {
        public const string Prefix = "QuickSnip-完整备份-";
        const int MaxKeep = 50;

        public static string ResolveDir(Store s)
        {
            string dir = s != null ? (s.AutoBackupDir ?? "").Trim() : "";
            if (dir.Length > 0) return dir;
            try
            {
                string dataDir = Path.GetDirectoryName(s != null && !string.IsNullOrEmpty(s.DataPath) ? s.DataPath : Store.ResolveDataPath());
                if (string.IsNullOrEmpty(dataDir)) dataDir = Path.GetDirectoryName(Store.ResolveDataPath());
                return Path.Combine(dataDir ?? "", "backups");
            }
            catch { return Path.Combine(Path.GetTempPath(), "QuickSnip-backups"); }
        }

        public static int NormalizeKeep(int keep)
        {
            if (keep < 1) keep = 5;
            if (keep > MaxKeep) keep = MaxKeep;
            return keep;
        }

        public static string SafeFileName(DateTime now)
        {
            return Prefix + now.ToString("yyyyMMdd-HHmmss");
        }

        /// <summary>解析自动备份文件名：前缀 + yyyyMMdd-HHmmss + 可选 "-2/-3..." 重名序号。不匹配的忽略。</summary>
        static bool TryParseBackupName(string path, out string stamp, out int seq)
        {
            stamp = "";
            seq = 1;
            string name = Path.GetFileNameWithoutExtension(path ?? "");
            if (name.Length < Prefix.Length + 15 || !name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string rest = name.Substring(Prefix.Length);
            string st = rest.Substring(0, 15);
            for (int i = 0; i < st.Length; i++)
            {
                if (i == 8)
                {
                    if (st[i] != '-') return false;
                }
                else if (st[i] < '0' || st[i] > '9') return false;
            }
            if (rest.Length == 15) { stamp = st; return true; }
            if (rest[15] != '-') return false;
            string tail = rest.Substring(16);
            if (tail.Length == 0 || tail.Length > 9) return false;
            for (int i = 0; i < tail.Length; i++) if (tail[i] < '0' || tail[i] > '9') return false;
            int n;
            if (!int.TryParse(tail, out n) || n < 1) return false;
            stamp = st;
            seq = n;
            return true;
        }

        static string[] ListBackups(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return new string[0];
                string[] files = Directory.GetFiles(dir, Prefix + "*.json");
                List<string> valid = new List<string>();
                for (int i = 0; i < files.Length; i++)
                {
                    string stamp; int seq;
                    if (TryParseBackupName(files[i], out stamp, out seq)) valid.Add(files[i]);
                }
                // 必须按“时间戳 + 重名序号数值”排，不能直接按完整文件名排：
                // 同一秒内第二次备份 ...-2.json 里的 '-' 比基础文件的 '.' 小，按整串排会把它当成最旧一份，
                // 清理旧备份时反而把刚写出的新备份删掉；-10 也会排到 -2 前面。
                valid.Sort(delegate(string a, string b)
                {
                    string sa, sb; int qa, qb;
                    TryParseBackupName(a, out sa, out qa);
                    TryParseBackupName(b, out sb, out qb);
                    int c = string.CompareOrdinal(sa, sb);
                    if (c != 0) return c;
                    c = qa.CompareTo(qb);
                    if (c != 0) return c;
                    return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                });
                return valid.ToArray();
            }
            catch { return new string[0]; }
        }

        public static DateTime LatestBackupTime(string dir)
        {
            string[] files = ListBackups(dir);
            if (files.Length == 0) return DateTime.MinValue;
            try { return File.GetLastWriteTime(files[files.Length - 1]); }
            catch { return DateTime.MinValue; }
        }

        /// <summary>mode: 0 关闭，1 每次退出，2 每周一次。</summary>
        public static bool ShouldRun(Store s, bool exiting, DateTime now)
        {
            if (s == null || s.AutoBackupMode == 0) return false;
            if (s.AutoBackupMode == 1) return exiting;
            DateTime latest = LatestBackupTime(ResolveDir(s));
            if (latest == DateTime.MinValue) return true;
            return (now - latest).TotalDays >= 7;
        }

        public static AutoBackupResult Run(Store s, string appVersion, DateTime now)
        {
            AutoBackupResult r = new AutoBackupResult();
            if (s == null || s.AutoBackupMode == 0) return r;
            r.Ran = true;
            try
            {
                string dir = ResolveDir(s);
                Directory.CreateDirectory(dir);
                // 同一秒内连续备份时，序号必须接着已有最大值往后排：
                // 旧逻辑找“第一个不存在的文件名”，保留 N 份裁掉基础文件后，下一次会重用 base 名，
                // 在按时间+序号排序里它反而成了最旧一份，刚写出的新备份马上会被裁掉。
                string stem = SafeFileName(now);
                string basePath = Path.Combine(dir, stem + ".json");
                int maxSeq = File.Exists(basePath) ? 1 : 0;
                string[] sameSecond = Directory.GetFiles(dir, stem + "-*.json");
                for (int i = 0; i < sameSecond.Length; i++)
                {
                    string stamp; int seq;
                    if (TryParseBackupName(sameSecond[i], out stamp, out seq) && seq > maxSeq)
                        maxSeq = seq;
                }
                string path = maxSeq == 0 ? basePath : Path.Combine(dir, stem + "-" + (maxSeq + 1) + ".json");
                BackupService.WriteBackupFile(path, s, appVersion);
                r.Path = path;
                r.Ok = true;
                int keep = NormalizeKeep(s.AutoBackupKeep);
                string[] files = ListBackups(dir);
                if (files.Length > keep)
                {
                    for (int i = 0; i < files.Length - keep; i++)
                    {
                        try { File.Delete(files[i]); r.Pruned++; } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Error = ex.Message;
            }
            return r;
        }

        public static AutoBackupResult RunIfDue(Store s, string appVersion, bool exiting, DateTime now)
        {
            if (!ShouldRun(s, exiting, now)) return new AutoBackupResult();
            return Run(s, appVersion, now);
        }
    }

    /// <summary>数据目录占用统计与安全清理（只删明确属于本程序的旧备份/损坏副本和无主图片）。</summary>
    public static class DataMaintenanceService
    {
        static long FileBytes(string path)
        {
            try { FileInfo fi = new FileInfo(path); return fi.Exists ? fi.Length : 0; }
            catch { return 0; }
        }

        static long BackupDirBytes(string dir, out int count)
        {
            count = 0;
            long bytes = 0;
            try
            {
                if (!Directory.Exists(dir)) return 0;
                string[] files = Directory.GetFiles(dir, AutoBackupService.Prefix + "*.json");
                for (int i = 0; i < files.Length; i++)
                {
                    count++;
                    bytes += FileBytes(files[i]);
                }
            }
            catch { }
            return bytes;
        }

        static long DirBytes(string dir, out int count)
        {
            count = 0;
            long total = 0;
            try
            {
                if (!Directory.Exists(dir)) return 0;
                string[] files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    try { total += new FileInfo(files[i]).Length; count++; } catch { }
                }
            }
            catch { }
            return total;
        }

        static string DataDir(Store s)
        {
            string p = s != null && !string.IsNullOrEmpty(s.DataPath) ? s.DataPath : Store.ResolveDataPath();
            return Path.GetDirectoryName(p) ?? "";
        }

        static bool IsOldBackupFile(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (!name.StartsWith("QuickSnip.", StringComparison.OrdinalIgnoreCase)) return false;
            if (name.EndsWith(".bak1", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".bak2", StringComparison.OrdinalIgnoreCase)) return false;
            // 原子写入/恢复中途留下的临时文件（如 QuickSnip.data.json.recover.tmp）没有恢复价值，一并算作残留
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return true;
            return name.IndexOf(".bak-", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf(".broken-", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf(".corrupt-", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf(".before-restore-", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf(".restore-", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static DataStats GetStats(Store s)
        {
            DataStats st = new DataStats();
            string dir = DataDir(s);
            if (dir.Length == 0) return st;
            st.MainBytes = FileBytes(s != null && !string.IsNullOrEmpty(s.DataPath) ? s.DataPath : Path.Combine(dir, "QuickSnip.data.json"));
            st.ClipBytes = FileBytes(Path.Combine(dir, "QuickSnip.clipboard.json"));
            st.SitesBytes = FileBytes(Path.Combine(dir, "QuickSnip.sites.json"));
            st.JsonHistBytes = FileBytes(Path.Combine(dir, "QuickSnip.jsonhistory.json"));
            st.Sm4HistBytes = FileBytes(Path.Combine(dir, "QuickSnip.sm4history.json"));
            st.AchBytes = FileBytes(Path.Combine(dir, "QuickSnip.achievements.json"));

            st.ClipsBytes = DirBytes(Path.Combine(dir, "clips"), out st.ClipFiles);
            st.FaviconsBytes = DirBytes(Path.Combine(dir, "QuickSnip.sites.favicons"), out st.FaviconFiles);
            string bdir = AutoBackupService.ResolveDir(s);
            st.BackupBytes = BackupDirBytes(bdir, out st.BackupFiles);

            try
            {
                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    if (IsOldBackupFile(name))
                    {
                        st.CleanableFiles++;
                        st.CleanableBytes += FileBytes(files[i]);
                    }
                }
            }
            catch { }

            // 无主剪贴板图片（不加载/不删除已锁定数据；统计时只读当前内存列表）
            try
            {
                if (ClipStore.Loaded && !ClipStore.SaveLocked)
                {
                    HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < ClipStore.Items.Count; i++)
                    {
                        ClipItem it = ClipStore.Items[i];
                        if (it != null && !string.IsNullOrEmpty(it.Image)) keep.Add(Path.GetFileName(it.Image));
                    }
                    string cdir = Path.Combine(dir, "clips");
                    if (Directory.Exists(cdir))
                    {
                        string[] files = Directory.GetFiles(cdir);
                        for (int i = 0; i < files.Length; i++)
                        {
                            string name = Path.GetFileName(files[i]);
                            if (!keep.Contains(name))
                            {
                                st.OrphanClipFiles++;
                                st.CleanableFiles++;
                                st.CleanableBytes += FileBytes(files[i]);
                            }
                        }
                    }
                }
            }
            catch { }

            // 无主 favicon（当前站点列表里没引用的）
            try
            {
                SitesStore sites = SitesStore.I;
                if (sites != null && !sites.SaveLocked && string.IsNullOrEmpty(sites.LoadError))
                {
                    HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < sites.Sites.Count; i++)
                    {
                        string f = sites.Sites[i].FaviconFile;
                        if (!string.IsNullOrEmpty(f)) keep.Add(Path.GetFileName(f));
                    }
                    string fdir = Path.Combine(dir, "QuickSnip.sites.favicons");
                    if (Directory.Exists(fdir))
                    {
                        string[] files = Directory.GetFiles(fdir);
                        for (int i = 0; i < files.Length; i++)
                        {
                            string name = Path.GetFileName(files[i]);
                            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || !keep.Contains(name))
                            {
                                st.OrphanFaviconFiles++;
                                st.CleanableFiles++;
                                st.CleanableBytes += FileBytes(files[i]);
                            }
                        }
                    }
                }
            }
            catch { }

            return st;
        }

        public static CleanupResult Cleanup(Store s)
        {
            CleanupResult r = new CleanupResult();
            string dir = DataDir(s);
            if (dir.Length == 0 || !Directory.Exists(dir)) return r;
            // 剪贴板历史是延迟写盘的：先补写并等后台写盘结束，避免清理删掉正在写的 .tmp；
            // 也确保待删图片对应的新快照已经落盘，旧 JSON 不会再指向被清理掉的图片
            try { ClipStore.Flush(); } catch { }
            try
            {
                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    if (!IsOldBackupFile(name)) continue;
                    long len = FileBytes(files[i]);
                    try { File.Delete(files[i]); r.DeletedFiles++; r.FreedBytes += len; } catch { }
                }
            }
            catch { }

            // 只删当前列表未引用的 clips 图片；剪贴板数据读失败被锁定时不动任何图片
            try
            {
                if (!ClipStore.Loaded) ClipStore.Load();
                if (ClipStore.Loaded && !ClipStore.SaveLocked)
                {
                    HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < ClipStore.Items.Count; i++)
                    {
                        ClipItem it = ClipStore.Items[i];
                        if (it != null && !string.IsNullOrEmpty(it.Image)) keep.Add(Path.GetFileName(it.Image));
                    }
                    string cdir = Path.Combine(dir, "clips");
                    if (Directory.Exists(cdir))
                    {
                        string[] files = Directory.GetFiles(cdir);
                        for (int i = 0; i < files.Length; i++)
                        {
                            string name = Path.GetFileName(files[i]);
                            if (keep.Contains(name)) continue;
                            long len = FileBytes(files[i]);
                            try { File.Delete(files[i]); r.DeletedFiles++; r.FreedBytes += len; } catch { }
                        }
                    }
                }
            }
            catch { }

            try
            {
                long favBytes = 0;
                int favCount = SitesStore.CleanupUnusedFavicons(out favBytes);
                r.DeletedFiles += favCount;
                r.FreedBytes += favBytes;
            }
            catch { }
            return r;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024L * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024)).ToString("0.00") + " MB";
        }
    }

    /// <summary>导出诊断信息：只含版本/系统/热键状态/数据统计，不含片段正文、网址、密钥、路径。</summary>
    public static class DiagnosticsService
    {
        public static string BuildReport(Store s)
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("快贴 (QuickSnip) 诊断信息");
            b.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            b.AppendLine("版本：v" + App.Version);
            b.AppendLine("系统：" + Environment.OSVersion.VersionString + " / " + (Environment.Is64BitProcess ? "64 位进程" : "32 位进程"));
            b.AppendLine(".NET：" + Environment.Version);
            b.AppendLine();
            b.AppendLine("【数据概况】");
            if (s != null)
            {
                b.AppendLine("片段：" + s.Snippets.Count + " 条，分组：" + s.GroupList.Count + " 个");
                b.AppendLine("主题：" + s.ThemeMode + "，剪贴板保留天数：" + s.ClipKeepDays + "，剪贴板排除规则：" + (string.IsNullOrEmpty(s.ClipExcludeRules) ? "未额外设置" : ClipPrivacy.NormalizeRules(s.ClipExcludeRules).Length + " 条"));
                b.AppendLine("自动完整备份：" + (s.AutoBackupMode == 0 ? "关闭" : (s.AutoBackupMode == 1 ? "每次退出" : "每周一次")) + "，保留 " + AutoBackupService.NormalizeKeep(s.AutoBackupKeep) + " 份");
                b.AppendLine("数据文件可写：" + (s.DataWritable ? "是" : "否") + (s.SaveLocked ? "（读取失败已锁定保存）" : ""));
            }
            try
            {
                if (ClipStore.Loaded) b.AppendLine("剪贴板历史：" + ClipStore.Items.Count + " 条，数据锁定：" + (ClipStore.SaveLocked ? "是" : "否"));
                SitesStore sites = SitesStore.I;
                if (sites != null) b.AppendLine("网址快贴：" + sites.Sites.Count + " 条，数据锁定：" + (sites.SaveLocked ? "是" : "否"));
            }
            catch { }
            try
            {
                DataStats st = DataMaintenanceService.GetStats(s);
                b.AppendLine("数据占用：" + DataMaintenanceService.FormatBytes(st.TotalBytes) + "（可清理旧备份/无主文件 " + st.CleanableFiles + " 个，约 " + DataMaintenanceService.FormatBytes(st.CleanableBytes) + "）");
                b.AppendLine("目录明细：主数据 " + DataMaintenanceService.FormatBytes(st.MainBytes)
                    + "，剪贴板 " + DataMaintenanceService.FormatBytes(st.ClipBytes + st.ClipsBytes)
                    + "，网址 " + DataMaintenanceService.FormatBytes(st.SitesBytes + st.FaviconsBytes)
                    + "，自动备份 " + DataMaintenanceService.FormatBytes(st.BackupBytes));
            }
            catch { }
            b.AppendLine();
            b.AppendLine("【页面热键状态】");
            string[] keys = new string[] { "lib", "clip", "sites", "json", "sm4" };
            string[] names = new string[] { "文本快贴", "剪贴板", "网址快贴", "JSON 格式化", "SM4 加解密" };
            for (int i = 0; i < keys.Length; i++)
            {
                PageHotkeyStatus hs = App.GetPageHotkeyStatus(keys[i]);
                if (hs == null) { b.AppendLine(names[i] + "：未检测"); continue; }
                string line = names[i] + "：" + hs.State + "，请求 " + (string.IsNullOrEmpty(hs.RequestedKey) ? "(未设置)" : hs.RequestedKey);
                if (!string.IsNullOrEmpty(hs.EffectiveKey) && hs.EffectiveKey != hs.RequestedKey) line += "，实际 " + hs.EffectiveKey;
                if (!string.IsNullOrEmpty(hs.Message)) line += "，" + hs.Message;
                b.AppendLine(line);
            }
            b.AppendLine();
            b.AppendLine("【说明】");
            b.AppendLine("本文件不包含片段正文、网址内容、剪贴板内容、密钥和用户名路径。");
            b.AppendLine("运行日志位于程序目录 quicksnip.log，可在「设置 → 数据」点「打开日志」查看。");
            return b.ToString();
        }
    }
}