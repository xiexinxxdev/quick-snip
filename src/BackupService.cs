using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace QuickSnip
{
    /// <summary>完整备份的内容摘要，用于导入前告知用户包含哪些数据。</summary>
    public sealed class BackupSummary
    {
        public int SnippetCount;
        public int GroupCount;
        public int PinnedTextCount;
        public int SiteCount;
        public int IconCount;
        public int CategoryCount;
        public int AchievementTotal;
    }

    /// <summary>完整备份导入/恢复的结果统计。</summary>
    public sealed class BackupApplyResult
    {
        public bool Replaced;
        public int SnippetsApplied;
        public int PinnedTextApplied;
        public int PinnedTextSkipped;
        public int SitesApplied;
        public int IconsApplied;
        public int CategoriesAdded;
        public bool AchievementsChanged;
    }

    /// <summary>
    /// 解析后的完整备份文件。包含文本快贴、剪贴板收藏文本、网址快贴（含图标）、成就四类数据。
    /// </summary>
    public sealed class BackupFile
    {
        internal List<string> Groups = new List<string>();
        internal List<Snippet> Snippets = new List<Snippet>();
        internal List<ClipItem> PinnedTexts = new List<ClipItem>();
        internal SitesStore Sites = new SitesStore();
        internal DateTime AchFirstRun = DateTime.Today;
        internal int AchDaysUsed = 1;
        internal Dictionary<string, int> AchCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public BackupSummary Summary
        {
            get
            {
                BackupSummary s = new BackupSummary();
                s.SnippetCount = Snippets.Count;
                s.GroupCount = Groups.Count;
                s.PinnedTextCount = PinnedTexts.Count;
                s.SiteCount = Sites != null ? Sites.Sites.Count : 0;
                if (Sites != null && Sites.Sites != null)
                {
                    for (int i = 0; i < Sites.Sites.Count; i++)
                        if (Sites.Sites[i] != null && !string.IsNullOrEmpty(Sites.Sites[i].FaviconData)) s.IconCount++;
                }
                s.CategoryCount = Sites != null ? CountCategories(Sites.Categories) : 0;
                if (AchCounts != null)
                {
                    foreach (KeyValuePair<string, int> kv in AchCounts)
                        if (kv.Value > 0) s.AchievementTotal += kv.Value;
                }
                return s;
            }
        }

        static int CountCategories(List<SiteCategory> cats)
        {
            if (cats == null) return 0;
            int n = 0;
            for (int i = 0; i < cats.Count; i++)
            {
                n++;
                if (cats[i].Children != null) n += CountCategories(cats[i].Children);
            }
            return n;
        }

        /// <summary>
        /// 把备份写入当前数据。任何一步写盘失败都会回滚内存和已经写过的数据文件。
        /// replace=true 表示替换恢复；false 表示合并导入。
        /// </summary>
        public BackupApplyResult Apply(Store store, bool replace)
        {
            if (store == null) throw new ArgumentNullException("store");
            SitesStore sites = SitesStore.I;
            if (sites == null) { sites = new SitesStore(); SitesStore.I = sites; }
            Achievements ach = Achievements.I;
            if (ach == null) ach = Achievements.LoadOnce();

            // 成就校验可能依赖当前首次启动日期（合并取较早日期），必须在改动任何数据前先校验
            ach.ValidateBackupData(AchFirstRun, AchDaysUsed, AchCounts, replace);

            List<Snippet> oldSnippets = new List<Snippet>(store.Snippets);
            List<string> oldGroups = new List<string>(store.GroupList);
            List<ClipItem> oldClips = new List<ClipItem>(ClipStore.Items);
            List<SiteCategory> oldCats = new List<SiteCategory>(sites.Categories);
            List<List<SiteCategory>> oldKids = new List<List<SiteCategory>>();
            for (int i = 0; i < oldCats.Count; i++) oldKids.Add(new List<SiteCategory>(oldCats[i].Children));
            List<SiteItem> oldSites = new List<SiteItem>(sites.Sites);
            Dictionary<string, byte[]> oldFavicons = SnapshotFaviconFiles();
            bool oldOnline = sites.OnlineFetch;
            DateTime oldAchFirst = ach.FirstRun;
            int oldAchDays = ach.DaysUsed;
            Dictionary<string, int> oldAchCounts = new Dictionary<string, int>(ach.Counts, StringComparer.OrdinalIgnoreCase);

            bool snippetsSaved = false, clipsSaved = false, sitesSaved = false, achSaved = false;
            try
            {
                BackupApplyResult result = new BackupApplyResult();
                result.Replaced = replace;

                // 1) 文本快贴
                result.SnippetsApplied = store.ApplyBackupSnippets(Groups, Snippets, replace);
                if (!store.Save())
                    throw new IOException("文本快贴数据未能写入磁盘，已取消本次导入。请检查数据目录是否可写或被占用。");
                snippetsSaved = true;

                // 2) 剪贴板收藏文本
                int skipped;
                int clipApplied = ClipStore.ApplyBackupPinnedText(PinnedTexts, replace, out skipped);
                result.PinnedTextApplied = clipApplied;
                result.PinnedTextSkipped = skipped;
                if (clipApplied > 0 || replace)
                {
                    if (!ClipStore.SaveNow())
                        throw new IOException("剪贴板收藏未能写入磁盘，已取消本次导入。请检查数据目录是否可写或被占用。");
                    clipsSaved = true;
                }

                // 3) 网址快贴（含图标；OnlineFetch 设置保持本机不变）
                if (replace)
                {
                    sites.Categories = Sites.Categories;
                    sites.Sites = Sites.Sites;
                    sites.EnsureDefaults(false);
                    NormalizeSiteIds(sites);
                    for (int i = 0; i < sites.Sites.Count; i++)
                    {
                        SiteItem it = sites.Sites[i];
                        if (it != null && !string.IsNullOrEmpty(it.FaviconData) && SitesStore.MaterializeFavicon(it).Length > 0)
                            result.IconsApplied++;
                    }
                    result.SitesApplied = sites.Sites.Count;
                }
                else
                {
                    int addedCats, addedIcons;
                    result.SitesApplied = MergeSites(sites, Sites, out addedCats, out addedIcons);
                    result.CategoriesAdded = addedCats;
                    result.IconsApplied = addedIcons;
                }
                if (!sites.SaveExplicit())
                    throw new IOException("网址快贴数据未能写入磁盘，已取消本次导入。请检查数据目录是否可写或被占用。");
                sitesSaved = true;

                // 4) 成就
                int achChanged = ach.ApplyBackupData(AchFirstRun, AchDaysUsed, AchCounts, replace);
                achSaved = true;
                result.AchievementsChanged = achChanged > 0;

                // 四类数据都写盘成功后再清理旧图标孤儿文件，避免回滚时旧图标已经被删掉
                try { SitesStore.CleanupUnusedFavicons(); } catch { }
                return result;
            }
            catch
            {
                // 先恢复内存
                store.Snippets.Clear();
                store.Snippets.AddRange(oldSnippets);
                store.GroupList.Clear();
                store.GroupList.AddRange(oldGroups);

                ClipStore.Items.Clear();
                ClipStore.Items.AddRange(oldClips);
                ClipStore.Version++;

                sites.Categories = oldCats;
                for (int i = 0; i < oldCats.Count; i++) oldCats[i].Children = oldKids[i];
                sites.Sites = oldSites;
                sites.OnlineFetch = oldOnline;

                ach.FirstRun = oldAchFirst;
                ach.DaysUsed = oldAchDays;
                ach.Counts.Clear();
                foreach (KeyValuePair<string, int> kv in oldAchCounts) ach.Counts[kv.Key] = kv.Value;

                // 再把已经写盘的数据文件写回旧状态（尽力而为，失败由日志记录）
                if (snippetsSaved) { try { store.Save(); } catch { } }
                if (clipsSaved) { try { ClipStore.SaveNow(); } catch { } }
                if (sitesSaved) { try { sites.SaveExplicit(); } catch { } }
                if (achSaved) { try { ach.SaveCore(true); } catch { } }
                // 清掉本次导入新写出的图标，再把被同名覆盖的旧图标按原字节还原
                try { SitesStore.CleanupUnusedFavicons(); } catch { }
                RestoreFaviconFiles(oldFavicons);
                throw;
            }
        }

        static int MergeSites(SitesStore dst, SitesStore src, out int addedCats, out int iconsApplied)
        {
            addedCats = 0;
            iconsApplied = 0;
            Dictionary<string, string> catMap = new Dictionary<string, string>();
            Dictionary<string, string> subMap = new Dictionary<string, string>();
            for (int i = 0; i < src.Categories.Count; i++)
            {
                SiteCategory sc = src.Categories[i];
                SiteCategory d = null;
                if (sc.Id == "fav" || sc.IsFavorite) d = dst.FindCategory("fav");
                if (d == null) d = dst.FindCategory(sc.Id);
                if (d == null)
                {
                    for (int k = 0; k < dst.Categories.Count; k++)
                        if (string.Equals(dst.Categories[k].Name, sc.Name, StringComparison.OrdinalIgnoreCase)) { d = dst.Categories[k]; break; }
                }
                if (d == null)
                {
                    string id = sc.Id;
                    if (string.IsNullOrEmpty(id) || dst.FindCategory(id) != null) id = Guid.NewGuid().ToString("N");
                    d = new SiteCategory { Id = id, Name = sc.Name };
                    dst.Categories.Add(d);
                    addedCats++;
                }
                catMap[sc.Id] = d.Id;
                for (int j = 0; j < sc.Children.Count; j++)
                {
                    SiteCategory sch = sc.Children[j];
                    SiteCategory dch = SitesStore.FindChild(d, sch.Id);
                    if (dch == null)
                    {
                        for (int k = 0; k < d.Children.Count; k++)
                            if (string.Equals(d.Children[k].Name, sch.Name, StringComparison.OrdinalIgnoreCase)) { dch = d.Children[k]; break; }
                    }
                    if (dch == null)
                    {
                        string id = sch.Id;
                        if (string.IsNullOrEmpty(id) || SitesStore.FindChild(d, id) != null) id = Guid.NewGuid().ToString("N");
                        dch = new SiteCategory { Id = id, Name = sch.Name };
                        d.Children.Add(dch);
                        addedCats++;
                    }
                    subMap[sc.Id + "|" + sch.Id] = dch.Id;
                }
            }

            int nextOrder = 0;
            for (int k = 0; k < dst.Sites.Count; k++)
                if (dst.Sites[k].SortOrder >= nextOrder) nextOrder = dst.Sites[k].SortOrder + 1;

            int added = 0;
            for (int i = 0; i < src.Sites.Count; i++)
            {
                SiteItem si = src.Sites[i];
                if (si == null || string.IsNullOrEmpty(si.Url)) continue;
                bool dup = false;
                for (int k = 0; k < dst.Sites.Count; k++)
                    if (string.Equals(dst.Sites[k].Url, si.Url, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (dup) continue;
                SiteItem copy = SitesStore.CloneSite(si);
                copy.FaviconFile = "";
                // 和替换恢复一样规整 Id：只差大小写、带路径分隔符或非法字符的 Id 在 Windows 上会指向同一个图标文件
                string safeId = Path.GetFileName((copy.Id ?? "").Trim());
                if (!IsSafeIconId(safeId) || SiteIdExists(dst, safeId)) safeId = Guid.NewGuid().ToString("N");
                while (SiteIdExists(dst, safeId)) safeId = Guid.NewGuid().ToString("N");
                copy.Id = safeId;
                string cid;
                if (!catMap.TryGetValue(si.CategoryId, out cid) || dst.FindCategory(cid) == null) cid = "fav";
                string sid = "";
                if (!string.IsNullOrEmpty(si.SubCategoryId))
                {
                    string sk = si.CategoryId + "|" + si.SubCategoryId;
                    if (!subMap.TryGetValue(sk, out sid)) sid = "";
                    SiteCategory root = dst.FindCategory(cid);
                    if (string.IsNullOrEmpty(sid) || SitesStore.FindChild(root, sid) == null) sid = "";
                }
                copy.CategoryId = cid;
                copy.SubCategoryId = sid;
                copy.SortOrder = nextOrder;
                if (!string.IsNullOrEmpty(copy.FaviconData) && SitesStore.MaterializeFavicon(copy).Length > 0)
                    iconsApplied++;
                dst.Sites.Add(copy);
                added++;
                nextOrder++;
            }
            dst.EnsureDefaults(false);
            return added;
        }

        static bool SiteIdExists(SitesStore st, string id)
        {
            for (int i = 0; i < st.Sites.Count; i++)
                if (string.Equals(st.Sites[i].Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>替换恢复前把插件/备份里的站点 Id 规整为安全的文件名主干，重复或非法 Id 换新值，避免图标文件互相覆盖。</summary>
        static void NormalizeSiteIds(SitesStore st)
        {
            if (st == null || st.Sites == null) return;
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < st.Sites.Count; i++)
            {
                SiteItem it = st.Sites[i];
                if (it == null) continue;
                string id = Path.GetFileName((it.Id ?? "").Trim());
                if (!IsSafeIconId(id) || !used.Add(id))
                {
                    do { id = Guid.NewGuid().ToString("N"); } while (!used.Add(id));
                }
                it.Id = id;
            }
        }

        static bool IsSafeIconId(string id)
        {
            return !string.IsNullOrEmpty(id) && id != "." && id != ".."
                && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        static Dictionary<string, byte[]> SnapshotFaviconFiles()
        {
            Dictionary<string, byte[]> backup = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string dir = SitesStore.FaviconDir();
                if (!Directory.Exists(dir)) return backup;
                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    try { backup[name] = File.ReadAllBytes(files[i]); } catch { }
                }
            }
            catch { }
            return backup;
        }

        static void RestoreFaviconFiles(Dictionary<string, byte[]> backup)
        {
            if (backup == null || backup.Count == 0) return;
            try
            {
                string dir = SitesStore.FaviconDir();
                foreach (KeyValuePair<string, byte[]> kv in backup)
                {
                    string p = Path.Combine(dir, Path.GetFileName(kv.Key));
                    string tmp = p + ".restore.tmp";
                    try
                    {
                        File.WriteAllBytes(tmp, kv.Value);
                        try { if (File.Exists(p)) File.Delete(p); } catch { }
                        File.Move(tmp, p);
                    }
                    catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// 统一完整备份：单文件、单行紧凑 JSON。
    /// 只备份 文本快贴 / 剪贴板收藏文本 / 网址快贴（含图标）/ 成就；全局设置、历史、剪贴板图片文件不备份。
    /// </summary>
    public static class BackupService
    {
        public const string BackupType = "quicksnip-backup";
        public const int BackupVersion = 1;
        const long MaxBackupBytes = 64L * 1024 * 1024;

        public static string BuildBackupJson(Store store, string appVersion)
        {
            if (store == null) throw new ArgumentNullException("store");
            // 主数据读取失败且没有可用备份时，内存里是空库并锁定保存；此时生成备份会把片段清空，
            // 自动备份还会按保留份数裁掉旧的好备份，所以必须直接拒绝生成。
            if (store.SaveLocked && string.IsNullOrEmpty(store.RecoveryNotice))
                throw new IOException("文本快贴数据当前读取失败，无法生成完整备份，请先处理文本数据后再试。");
            if (ClipStore.Loaded && ClipStore.SaveLocked)
                throw new IOException("剪贴板收藏数据当前读取失败，无法生成完整备份，请先处理剪贴板数据后再试。");
            Achievements ach = Achievements.I;
            if (ach == null) ach = Achievements.LoadOnce();
            SitesStore sites = SitesStore.I;
            if (sites == null) sites = new SitesStore();
            else if (sites.SaveLocked || !string.IsNullOrEmpty(sites.LoadError))
                throw new IOException("网址快贴数据当前读取失败，无法生成完整备份，请先处理网址数据后再试。");

            JsonWriter w = new JsonWriter(true);
            w.BeginObject(null);
            w.Str("type", BackupType);
            w.Int("version", BackupVersion);
            w.Str("appVersion", appVersion ?? "");
            w.Date("exportedAt", DateTime.Now);

            w.BeginObject("snippets");
            w.BeginArray("groups");
            for (int i = 0; i < store.GroupList.Count; i++) w.Val(store.GroupList[i]);
            w.EndArray();
            w.BeginArray("items");
            for (int i = 0; i < store.Snippets.Count; i++)
            {
                Snippet s = store.Snippets[i];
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

            w.BeginArray("pinnedClipboard");
            for (int i = 0; i < ClipStore.Items.Count; i++)
            {
                ClipItem it = ClipStore.Items[i];
                if (it == null || !it.Pinned || it.Kind != ClipItem.KindText) continue;
                string text = it.Text ?? "";
                if (text.Length == 0 || text.Length > ClipStore.MaxPinChars) continue;
                w.BeginObject(null);
                w.Str("text", text);
                w.Date("time", it.Time);
                w.EndObject();
            }
            w.EndArray();

            w.BeginObject("sites");
            sites.WriteBackupBody(w);
            w.EndObject();

            w.BeginObject("achievements");
            w.Str("firstRun", ach.FirstRun.ToString("yyyy-MM-dd"));
            w.Int("daysUsed", ach.DaysUsed);
            w.BeginObject("counts");
            foreach (KeyValuePair<string, int> kv in ach.Counts)
                if (kv.Value > 0 && IsKnownAchKey(kv.Key)) w.Int(kv.Key, kv.Value);
            w.EndObject();
            w.EndObject();

            w.EndObject();
            return w.ToString();
        }

        public static void WriteBackupFile(string path, Store store, string appVersion)
        {
            string json = BuildBackupJson(store, appVersion);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); }
                catch
                {
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch { }
                }
            }
            else File.Move(tmp, path);
        }

        public static BackupFile ReadFile(string path)
        {
            FileInfo fi = new FileInfo(path);
            if (!fi.Exists) throw new FileNotFoundException("找不到备份文件。", path);
            if (fi.Length > MaxBackupBytes)
                throw new InvalidDataException("备份文件超过 64 MB，已拒绝导入。");
            return Parse(File.ReadAllText(path, Encoding.UTF8));
        }

        public static BackupFile Parse(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
                throw new FormatException("备份文件内容为空");
            string t = text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            object root;
            try { root = Json.Parse(t); }
            catch (Exception ex) { throw new FormatException("不是合法的 JSON：" + ex.Message); }
            Dictionary<string, object> o = root as Dictionary<string, object>;
            if (o == null) throw new FormatException("备份文件根节点不是 JSON 对象");

            string type = Json.Str(o, "type", "");
            if (!string.Equals(type, BackupType, StringComparison.Ordinal))
                throw new FormatException("不是 QuickSnip 完整备份文件。");
            int version = Json.Int(o, "version", 0);
            if (version <= 0) throw new FormatException("备份文件缺少版本号。");
            if (version > BackupVersion)
                throw new FormatException("备份文件版本较新（version=" + version + "），当前版本无法导入。");
            if (version != BackupVersion)
                throw new FormatException("不支持的备份版本（version=" + version + "）。");

            object rawSnippets, rawPinned, rawSites, rawAch;
            if (!o.TryGetValue("snippets", out rawSnippets) || !(rawSnippets is Dictionary<string, object>))
                throw new FormatException("备份缺少文本快贴数据（snippets）。");
            if (!o.TryGetValue("pinnedClipboard", out rawPinned) || !(rawPinned is List<object>))
                throw new FormatException("备份缺少剪贴板收藏数据（pinnedClipboard）。");
            if (!o.TryGetValue("sites", out rawSites) || !(rawSites is Dictionary<string, object>))
                throw new FormatException("备份缺少网址快贴数据（sites）。");
            if (!o.TryGetValue("achievements", out rawAch) || !(rawAch is Dictionary<string, object>))
                throw new FormatException("备份缺少成就数据（achievements）。");

            BackupFile file = new BackupFile();

            // 文本快贴
            Dictionary<string, object> sn = (Dictionary<string, object>)rawSnippets;
            object rawGroups, rawItems;
            if (!sn.TryGetValue("groups", out rawGroups) || !(rawGroups is List<object>))
                throw new FormatException("文本快贴缺少 groups 数组。");
            if (!sn.TryGetValue("items", out rawItems) || !(rawItems is List<object>))
                throw new FormatException("文本快贴缺少 items 数组。");
            List<object> groups = (List<object>)rawGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                if (!(groups[i] is string)) throw new FormatException("文本快贴分组数据格式不正确。");
                string g = (string)groups[i];
                if (g.Length == 0) continue;
                if (!file.Groups.Contains(g)) file.Groups.Add(g);
            }
            List<object> items = (List<object>)rawItems;
            for (int i = 0; i < items.Count; i++)
            {
                Dictionary<string, object> d = items[i] as Dictionary<string, object>;
                if (d == null) throw new FormatException("文本快贴片段数据格式不正确。");
                if (d.Count == 0) continue;
                Snippet s = new Snippet();
                s.Id = Json.Str(d, "id", "");
                s.Title = Json.Str(d, "title", "");
                s.Keywords = Json.Str(d, "keywords", "");
                s.Content = Json.Str(d, "content", "");
                s.Group = Json.Str(d, "group", "");
                s.Enabled = Json.Bool(d, "enabled", true);
                s.PasteMode = Json.Int(d, "pasteMode", 0);
                s.EnterAfter = Json.Bool(d, "enterAfter", false);
                s.ClipAction = Json.Int(d, "clipAction", 0);
                s.Hotkey = Json.Str(d, "hotkey", "");
                s.UseCount = Json.Int(d, "useCount", 0);
                s.Created = Json.Date(d, "created", DateTime.Now);
                file.Snippets.Add(s);
            }

            // 剪贴板收藏文本
            List<object> pinned = (List<object>)rawPinned;
            HashSet<string> seenTexts = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pinned.Count; i++)
            {
                Dictionary<string, object> d = pinned[i] as Dictionary<string, object>;
                if (d == null) throw new FormatException("剪贴板收藏数据格式不正确。");
                string tx = Json.Str(d, "text", "");
                if (tx.Length == 0) throw new FormatException("剪贴板收藏记录缺少文本。");
                if (tx.Length > ClipStore.MaxPinChars)
                    throw new FormatException("剪贴板收藏文本超过单条上限，备份可能已损坏。");
                if (seenTexts.Contains(tx)) continue;
                seenTexts.Add(tx);
                ClipItem it = new ClipItem();
                it.Kind = ClipItem.KindText;
                it.Text = tx;
                it.Pinned = true;
                it.Time = Json.Date(d, "time", DateTime.Now);
                if (it.Time == DateTime.MinValue) it.Time = DateTime.Now;
                file.PinnedTexts.Add(it);
            }

            // 网址快贴（读取 faviconData 图标；忽略 onlineFetch 和备份里可能夹带的图标文件名）
            try { file.Sites = SitesStore.FromBackupObject(rawSites); }
            catch (FormatException ex) { throw new FormatException("网址快贴数据格式不正确：" + ex.Message); }

            // 成就
            Dictionary<string, object> ad = (Dictionary<string, object>)rawAch;
            string firstRaw = Json.Str(ad, "firstRun", "");
            if (firstRaw.Length == 0) throw new FormatException("成就数据缺少 firstRun。");
            DateTime fr = Json.Date(ad, "firstRun", DateTime.MinValue);
            if (fr == DateTime.MinValue) throw new FormatException("成就首次启动日期格式不正确。");
            if (!ad.ContainsKey("daysUsed")) throw new FormatException("成就数据缺少 daysUsed。");
            int du = Json.Int(ad, "daysUsed", 0);
            if (du <= 0) throw new FormatException("成就累计使用天数格式不正确。");
            object rawCounts;
            if (!ad.TryGetValue("counts", out rawCounts) || !(rawCounts is Dictionary<string, object>))
                throw new FormatException("成就数据缺少 counts 对象。");
            Dictionary<string, object> counts = (Dictionary<string, object>)rawCounts;
            foreach (KeyValuePair<string, object> kv in counts)
            {
                if (!IsKnownAchKey(kv.Key)) continue;
                int n = 0;
                if (kv.Value is double) n = (int)Math.Round((double)kv.Value);
                else if (kv.Value is string) int.TryParse((string)kv.Value, out n);
                if (n > 0) file.AchCounts[kv.Key] = n;
            }
            file.AchFirstRun = fr.Date;
            file.AchDaysUsed = du;
            return file;
        }

        static bool IsKnownAchKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return string.Equals(key, "json", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "clip", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "lib", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "sm4", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "sites", StringComparison.OrdinalIgnoreCase);
        }
    }
}