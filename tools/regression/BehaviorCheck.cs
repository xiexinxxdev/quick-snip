using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using QuickSnip;

/// <summary>
/// 纯业务逻辑回归（不打开界面、不碰真实剪贴板/注册表/全局热键）。
/// 数据目录由 run-regression.ps1 通过 QS_DATA 指向临时目录。
/// </summary>
static class BehaviorCheck
{
    static int fail;
    static readonly MethodInfo phExpand = typeof(Store).Assembly.GetType("QuickSnip.Placeholders")
        .GetMethod("Expand", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    static string ExpandTpl(string tpl, out int caret, out bool canceled)
    {
        object[] a = new object[] { tpl, null, 0, false };
        string r = (string)phExpand.Invoke(null, a);
        caret = (int)a[2];
        canceled = (bool)a[3];
        return r;
    }

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) fail++;
    }

    class ProbeFlatList : FlatList
    {
        public int RowTotal;
        protected override int RowCount { get { return RowTotal; } }
        protected override void PaintRow(Graphics g, int index, Rectangle bounds, bool selected, bool hover) { }
        public void SimDown(int x, int y) { OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)); }
        public void SimUp(int x, int y) { OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)); }
    }

    static void Main()
    {
        string dataPath = Store.ResolveDataPath();
        string dir = Path.GetDirectoryName(dataPath);
        Directory.CreateDirectory(dir);

        // ---- TextUtil
        Check(TextUtil.Cut("abcdef", 4) == "abcd", "TextUtil.Cut keeps prefix");
        Check(TextUtil.Cut("😀abc", 1) == "", "TextUtil.Cut does not split surrogate pair");
        Check(TextUtil.FirstChar("😀abc") == "😀", "TextUtil.FirstChar keeps surrogate pair");

        // ---- JsonTree 折行：二分慢路径与超长快路径都不能把 emoji 代理对切成两半
        JsonTree jsonTree = new JsonTree();
        MethodInfo splitByWidthMi = typeof(JsonTree).GetMethod("SplitByWidth", BindingFlags.Instance | BindingFlags.NonPublic);
        string emojiSample = "aaaaaaaaaa😀bbbbbbbbbb";
        bool slowSplitOk = true;
        for (int w = 40; w <= 260 && slowSplitOk; w++)
        {
            List<string> parts = (List<string>)splitByWidthMi.Invoke(jsonTree, new object[] { emojiSample, w, w });
            StringBuilder joined = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                string p = parts[i];
                joined.Append(p);
                if (p.Length == 0 || char.IsHighSurrogate(p[p.Length - 1]) || char.IsLowSurrogate(p[0])) slowSplitOk = false;
            }
            if (joined.ToString() != emojiSample) slowSplitOk = false;
        }
        Check(slowSplitOk, "JsonTree.SplitByWidth slow path keeps surrogate pairs intact");
        string hugeEmoji = "😀" + new string('b', 4001);
        List<string> fastParts = (List<string>)splitByWidthMi.Invoke(jsonTree, new object[] { hugeEmoji, 1, 1 });
        StringBuilder fastJoined = new StringBuilder();
        bool fastSplitOk = fastParts.Count > 0;
        for (int i = 0; i < fastParts.Count; i++)
        {
            string p = fastParts[i];
            fastJoined.Append(p);
            if (p.Length == 0 || char.IsHighSurrogate(p[p.Length - 1]) || char.IsLowSurrogate(p[0])) fastSplitOk = false;
        }
        if (fastJoined.ToString() != hugeEmoji) fastSplitOk = false;
        Check(fastSplitOk, "JsonTree.SplitByWidth fast path keeps surrogate pairs intact");
        jsonTree.Dispose();

        // ---- 主数据自动恢复优先级：.bak-premigrate 是最老的迁移前原件，不能排在新时间戳备份前面
        string recDir = Path.Combine(dir, "_recover_order_test");
        try
        {
            Directory.CreateDirectory(recDir);
            string recMain = Path.Combine(recDir, "QuickSnip.data.json");
            File.WriteAllText(recMain, "{ broken json");
            File.WriteAllText(recMain + ".bak-premigrate", "{\"snippets\":[{\"title\":\"OLD\",\"content\":\"OLD\"}]}");
            File.WriteAllText(recMain + ".bak-20260101000000", "{\"snippets\":[{\"title\":\"NEW\",\"content\":\"NEW\"}]}");
            MethodInfo tryRecoverMi = typeof(Store).GetMethod("TryRecover", BindingFlags.Static | BindingFlags.NonPublic);
            object[] recArgs = new object[] { recMain, null };
            string recFrom = (string)tryRecoverMi.Invoke(null, recArgs);
            Store recStore = recArgs[1] as Store;
            Check(recStore != null && recStore.Snippets.Count == 1 && recStore.Snippets[0].Title == "NEW"
                && recFrom.EndsWith(".bak-20260101000000", StringComparison.OrdinalIgnoreCase),
                "Store recovery prefers timestamped backup over bak-premigrate");
        }
        finally { try { Directory.Delete(recDir, true); } catch { } }

        // ---- data 子目录：首次使用直接落 data；旧数据拷到临时目录校验后整体切换，失败保留老路径
        MethodInfo useDataLayoutMi = typeof(Store).GetMethod("UseDataLayout", BindingFlags.Static | BindingFlags.NonPublic);
        string migBase = Path.Combine(dir, "_migration_test");
        try
        {
            Directory.CreateDirectory(migBase);
            Check(Store.DataPathUnder(migBase) == Path.Combine(migBase, "data", "QuickSnip.data.json"), "data path is under data subdir");

            string freshRoot = Path.Combine(migBase, "fresh");
            Directory.CreateDirectory(freshRoot);
            string freshPath = (string)useDataLayoutMi.Invoke(null, new object[] { freshRoot });
            Check(freshPath == Store.DataPathUnder(freshRoot) && Directory.Exists(Store.DataDirForRoot(freshRoot)),
                "fresh install creates and uses data directory");

            string oldRoot = Path.Combine(migBase, "legacy");
            Directory.CreateDirectory(oldRoot);
            string[] bases = new string[] { "QuickSnip.data.json", "QuickSnip.sites.json", "QuickSnip.clipboard.json",
                "QuickSnip.achievements.json", "QuickSnip.jsonhistory.json", "QuickSnip.sm4history.json" };
            for (int i = 0; i < bases.Length; i++) File.WriteAllText(Path.Combine(oldRoot, bases[i]), "{\"n\":" + i + "}");
            File.WriteAllText(Path.Combine(oldRoot, "QuickSnip.data.json.bak1"), "{\"bak\":1}");
            File.WriteAllText(Path.Combine(oldRoot, "QuickSnip.version"), "1.2.2");
            File.WriteAllText(Path.Combine(oldRoot, "QuickSnip.data.json.tmp"), "skip-tmp");
            File.WriteAllText(Path.Combine(oldRoot, "quicksnip.log"), "log");
            File.WriteAllText(Path.Combine(oldRoot, "keep.txt"), "keep");
            Directory.CreateDirectory(Path.Combine(oldRoot, "clips"));
            File.WriteAllBytes(Path.Combine(oldRoot, "clips", "a.png"), new byte[] { 1, 2, 3 });
            Directory.CreateDirectory(Path.Combine(oldRoot, "QuickSnip.sites.favicons"));
            File.WriteAllBytes(Path.Combine(oldRoot, "QuickSnip.sites.favicons", "f.png"), new byte[] { 4, 5 });
            Directory.CreateDirectory(Path.Combine(oldRoot, "backups"));
            File.WriteAllText(Path.Combine(oldRoot, "backups", "b.json"), "{}");
            string oldResult = (string)useDataLayoutMi.Invoke(null, new object[] { oldRoot });
            Check(oldResult == Store.DataPathUnder(oldRoot) && Directory.Exists(Store.DataDirForRoot(oldRoot)),
                "legacy data migrated into data directory");
            bool copied = true;
            for (int i = 0; i < bases.Length; i++)
            {
                string p = Path.Combine(oldRoot, "data", bases[i]);
                if (!File.Exists(p) || File.ReadAllText(p) != "{\"n\":" + i + "}") copied = false;
            }
            copied = copied && File.Exists(Path.Combine(oldRoot, "data", "QuickSnip.data.json.bak1"))
                && File.Exists(Path.Combine(oldRoot, "data", "clips", "a.png"))
                && File.Exists(Path.Combine(oldRoot, "data", "QuickSnip.sites.favicons", "f.png"))
                && File.Exists(Path.Combine(oldRoot, "data", "backups", "b.json"))
                && !File.Exists(Path.Combine(oldRoot, "data", "QuickSnip.data.json.tmp"));
            Check(copied, "legacy data copied and verified into data directory");
            bool cleaned = true;
            for (int i = 0; i < bases.Length; i++) if (File.Exists(Path.Combine(oldRoot, bases[i]))) cleaned = false;
            cleaned = cleaned && !File.Exists(Path.Combine(oldRoot, "QuickSnip.data.json.bak1"))
                && !Directory.Exists(Path.Combine(oldRoot, "clips"))
                && !Directory.Exists(Path.Combine(oldRoot, "QuickSnip.sites.favicons"))
                && !Directory.Exists(Path.Combine(oldRoot, "backups"));
            Check(cleaned, "legacy data deleted after successful migration");
            Check(File.Exists(Path.Combine(oldRoot, "quicksnip.log")) && File.Exists(Path.Combine(oldRoot, "keep.txt")),
                "migration leaves unrelated root files untouched");
            Check(Directory.GetDirectories(oldRoot, ".quicksnip-migrate-*").Length == 0,
                "migration leaves no temp directory");

            string failRoot = Path.Combine(migBase, "fail");
            Directory.CreateDirectory(failRoot);
            File.WriteAllText(Path.Combine(failRoot, "QuickSnip.data.json"), "{\"legacy\":1}");
            File.WriteAllText(Path.Combine(failRoot, "data"), "block-dir-creation");
            string failResult = (string)useDataLayoutMi.Invoke(null, new object[] { failRoot });
            Check(failResult == Path.Combine(failRoot, "QuickSnip.data.json")
                && File.Exists(Path.Combine(failRoot, "QuickSnip.data.json"))
                && Directory.GetDirectories(failRoot, ".quicksnip-migrate-*").Length == 0,
                "failed migration keeps legacy data path and temp cleanup");

            string existRoot = Path.Combine(migBase, "existing");
            Directory.CreateDirectory(Path.Combine(existRoot, "data"));
            File.WriteAllText(Path.Combine(existRoot, "data", "QuickSnip.data.json"), "{\"b\":2}");
            File.WriteAllText(Path.Combine(existRoot, "QuickSnip.data.json"), "{\"a\":1}");
            string existResult = (string)useDataLayoutMi.Invoke(null, new object[] { existRoot });
            Check(existResult == Store.DataPathUnder(existRoot)
                && File.ReadAllText(Path.Combine(existRoot, "data", "QuickSnip.data.json")) == "{\"b\":2}"
                && !File.Exists(Path.Combine(existRoot, "QuickSnip.data.json")),
                "existing data directory wins and cleans duplicate legacy leftovers");
        }
        finally { try { Directory.Delete(migBase, true); } catch { } }

        // ---- SitesStore: favicon 候选识别不能把 mask-icon 当 favicon，也不能被它挡住真正的 icon
        MethodInfo extractIconUrlsMi = typeof(SitesStore).GetMethod("ExtractIconUrls", BindingFlags.Static | BindingFlags.NonPublic);
        MethodInfo extractIconUrlMi = typeof(SitesStore).GetMethod("ExtractIconUrl", BindingFlags.Static | BindingFlags.NonPublic);
        string iconHtml = "<link rel=\"mask-icon\" href=\"/safari-pinned-tab.svg\">"
            + "<link rel=\"icon\" href=\"/assets/favicon.png\">"
            + "<link rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"/apple.png\">";
        List<string> iconUrls = (List<string>)extractIconUrlsMi.Invoke(null, new object[] { iconHtml, "https://example.test/page" });
        Check(iconUrls != null && iconUrls.Count == 2
            && iconUrls[0] == "https://example.test/apple.png"
            && iconUrls[1] == "https://example.test/assets/favicon.png",
            "favicon candidates skip mask-icon and keep priority order");
        string maskOnlyHtml = "<link rel=\"mask-icon\" href=\"/mask.svg\">";
        string maskOnlyIcon = (string)extractIconUrlMi.Invoke(null, new object[] { maskOnlyHtml, "https://example.test/page" });
        Check(maskOnlyIcon == "https://example.test/favicon.ico", "mask-icon alone falls back to root favicon");

        // ---- Placeholders
        int phCaret; bool phCanceled;
        string jsonTpl = ExpandTpl("{\"d\":\"{date}\"}", out phCaret, out phCanceled);
        Check(jsonTpl == "{\"d\":\"" + DateTime.Now.ToString("yyyy-MM-dd") + "\"}", "placeholder expands inside literal JSON braces");
        Check(ExpandTpl("{unknown}", out phCaret, out phCanceled) == "{unknown}", "placeholder unknown token kept");
        Check(ExpandTpl("{{date}", out phCaret, out phCanceled) == "{date}", "placeholder escaped left brace");
        string neg = ExpandTpl("{random:-5--1}", out phCaret, out phCanceled);
        int negN;
        Check(int.TryParse(neg, out negN) && negN >= -5 && negN <= -1, "placeholder random both-negative range");

        // ---- JsonText: 被转义过的 JSON（引号 \"）还原
        string fixedText; string normNote;
        bool norm = JsonText.TryNormalize("{\\\"msg\\\":\\\"a\\nb\\\"}", out fixedText, out normNote);
        Check(norm && fixedText == "{\"msg\":\"a\\nb\"}" && fixedText.IndexOf('\n') < 0,
            "JsonText normalize keeps inner JSON \\n escape");
        norm = JsonText.TryNormalize("{\\n  \\\"a\\\": 1\\n}", out fixedText, out normNote);
        Check(norm && fixedText.IndexOf('\n') >= 0 && fixedText.Contains("\"a\": 1"),
            "JsonText normalize restores escaped formatting newlines outside strings");

        // ---- Store round-trip: snippets + empty group + settings
        Store s = new Store();
        s.DataPath = dataPath;
        s.Hotkey = "Ctrl+Alt+Z";
        s.GroupList.Add("空分组");
        s.GroupList.Add("工作");
        s.Snippets.Add(new Snippet
        {
            Id = "s1",
            Title = "签名",
            Keywords = "qm,签名",
            Content = "line1\r\nline2",
            Group = "工作",
            Enabled = true,
            PasteMode = 2,
            EnterAfter = true,
            ClipAction = 1,
            Hotkey = "Ctrl+Alt+1",
            UseCount = 7,
            Created = new DateTime(2026, 1, 2, 3, 4, 5)
        });
        Check(s.Save(), "store save");
        Store loaded = Store.Load();
        Check(loaded.Snippets.Count == 1 && loaded.Snippets[0].Title == "签名", "store reload snippet");
        Check(loaded.Snippets[0].Content == "line1\r\nline2" && loaded.Snippets[0].PasteMode == 2, "store reload fields");
        Check(loaded.GroupList.Contains("空分组") && loaded.GroupList.Contains("工作"), "store keeps empty group and order");
        Check(loaded.Hotkey == "Ctrl+Alt+Z", "store keeps settings");

        // ---- Store snippet merge rules
        List<Snippet> imported = new List<Snippet>();
        imported.Add(new Snippet { Id = "s1", Title = "导入1", Keywords = "qm,new", Content = "x", Group = "新组" });
        imported.Add(new Snippet { Id = "s2", Title = "导入2", Keywords = "new2", Content = "y", Group = "新组", Hotkey = "Ctrl+Alt+1" });
        List<string> groups = new List<string>();
        groups.Add("空组2");
        int added = loaded.ApplyBackupSnippets(groups, imported, false);
        Check(added == 2, "snippet merge adds 2");
        Check(loaded.GroupList.Contains("空组2") && loaded.GroupList.Contains("新组"), "snippet merge keeps backup groups");
        Check(loaded.Snippets.Count == 3, "snippet merge count");
        bool conflictKeywordFiltered = false;
        bool conflictHotkeyDropped = false;
        for (int i = 0; i < loaded.Snippets.Count; i++)
        {
            Snippet sn = loaded.Snippets[i];
            if (sn.Title == "导入1")
            {
                conflictKeywordFiltered = sn.Keywords == "new";
                if (sn.Id == "s1") conflictKeywordFiltered = false;
            }
            if (sn.Title == "导入2")
            {
                conflictHotkeyDropped = string.IsNullOrEmpty(sn.Hotkey);
            }
        }
        Check(conflictKeywordFiltered, "snippet merge filters conflicting keyword and duplicate id");
        Check(conflictHotkeyDropped, "snippet merge drops conflicting hotkey");

        // ---- Store replace keeps backup groups and does not filter keywords
        List<Snippet> replaceItems = new List<Snippet>();
        replaceItems.Add(new Snippet { Id = "r1", Title = "替换", Keywords = "qm", Content = "z", Group = "G" });
        List<string> replaceGroups = new List<string>();
        replaceGroups.Add("空组R");
        replaceGroups.Add("G");
        loaded.ApplyBackupSnippets(replaceGroups, replaceItems, true);
        Check(loaded.Snippets.Count == 1 && loaded.Snippets[0].Title == "替换", "snippet replace data");
        Check(loaded.Snippets[0].Keywords == "qm", "snippet replace keeps keywords");
        Check(loaded.GroupList.Count == 2 && loaded.GroupList[0] == "空组R" && loaded.GroupList[1] == "G", "snippet replace keeps group order and empty group");

        // ---- 内置搜索快捷键 Ctrl+K / Ctrl+F 不能随备份恢复成片段全局热键
        List<Snippet> reservedHkItems = new List<Snippet>();
        reservedHkItems.Add(new Snippet { Id = "rk1", Title = "内置键合并", Keywords = "rk", Content = "x", Group = "G", Hotkey = "ctrl+k" });
        loaded.ApplyBackupSnippets(null, reservedHkItems, false);
        bool reservedHkDroppedOnMerge = false;
        for (int i = 0; i < loaded.Snippets.Count; i++)
            if (loaded.Snippets[i].Title == "内置键合并" && string.IsNullOrEmpty(loaded.Snippets[i].Hotkey)) reservedHkDroppedOnMerge = true;
        Check(reservedHkDroppedOnMerge, "snippet backup merge drops builtin search hotkey");

        List<Snippet> reservedReplaceItems = new List<Snippet>();
        reservedReplaceItems.Add(new Snippet { Id = "rk2", Title = "内置键替换", Keywords = "rk", Content = "x", Group = "G", Hotkey = "Ctrl+F" });
        loaded.ApplyBackupSnippets(null, reservedReplaceItems, true);
        Check(loaded.Snippets.Count == 1 && loaded.Snippets[0].Title == "内置键替换" && string.IsNullOrEmpty(loaded.Snippets[0].Hotkey),
            "snippet backup replace strips builtin search hotkey");

        // ---- SitesStore backup JSON includes icons and excludes onlineFetch/file name
        SitesStore ss = new SitesStore();
        ss.EnsureDefaults(true);
        SitesStore.I = ss;
        ss.OnlineFetch = true;
        ss.Categories[1].Children.Add(new SiteCategory { Id = "sub1", Name = "子分类" });
        byte[] iconBytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 };
        Directory.CreateDirectory(SitesStore.FaviconDir());
        File.WriteAllBytes(Path.Combine(SitesStore.FaviconDir(), "site1.png"), iconBytes);
        SiteItem site = new SiteItem
        {
            Id = "site1",
            Title = "示例",
            Url = "https://example.com/",
            Description = "desc",
            CategoryId = ss.Categories[1].Id,
            SubCategoryId = "sub1",
            FaviconFile = "site1.png"
        };
        ss.Sites.Add(site);
        string sitesBackup = ss.ToBackupJson();
        Check(sitesBackup.Contains("\"faviconData\""), "sites backup has faviconData");
        Check(!sitesBackup.Contains("\"favicon\""), "sites backup has no favicon file name");
        Check(!sitesBackup.Contains("onlineFetch"), "sites backup has no onlineFetch setting");
        SitesStore parsedSites = SitesStore.FromBackupText(sitesBackup);
        Check(parsedSites.Sites.Count == 1 && parsedSites.Sites[0].Title == "示例", "sites backup parses site");
        Check(parsedSites.Sites[0].FaviconData != "" && parsedSites.Sites[0].FaviconFile == "", "sites backup parse keeps icon data and drops file name");
        Check(Convert.FromBase64String(parsedSites.Sites[0].FaviconData).Length == iconBytes.Length, "sites backup icon round-trips bytes");
        Check(parsedSites.OnlineFetch == false, "sites backup parse ignores onlineFetch");
        Check(parsedSites.Categories.Count == 3 && parsedSites.Categories[1].Children.Count == 1, "sites backup keeps categories and children");

        // ---- SitesStore: keep a single fav id when a non-fav favorite appears before id="fav"
        SitesStore dupFavStore = new SitesStore();
        dupFavStore.Categories.Add(new SiteCategory { Id = "oldfav", Name = "旧收藏", IsFavorite = true });
        dupFavStore.Categories.Add(new SiteCategory { Id = "fav", Name = "工作" });
        dupFavStore.Sites.Add(new SiteItem { Id = "dupSite", Title = "站点", Url = "https://example.com/dup", CategoryId = "fav" });
        dupFavStore.EnsureDefaults(false);
        int favIdCount = 0;
        for (int i = 0; i < dupFavStore.Categories.Count; i++) if (dupFavStore.Categories[i].Id == "fav") favIdCount++;
        SiteCategory dupFav = dupFavStore.FindCategory("fav");
        Check(favIdCount == 1 && dupFav != null && dupFav.Name == "工作" && dupFav.IsFavorite,
            "EnsureDefaults prefers existing fav id instead of creating a duplicate");
        Check(!dupFavStore.Categories[0].IsFavorite, "EnsureDefaults clears other favorite flags after choosing fav");

        // ---- SitesStore: backup export falls back to in-memory favicon when the icon file is empty
        SitesStore iconFallbackStore = new SitesStore();
        iconFallbackStore.Categories.Add(new SiteCategory { Id = "fav", Name = "收藏箱", IsFavorite = true });
        string emptyFavFile = "empty_export_icon.png";
        Directory.CreateDirectory(SitesStore.FaviconDir());
        File.WriteAllBytes(Path.Combine(SitesStore.FaviconDir(), emptyFavFile), new byte[0]);
        iconFallbackStore.Sites.Add(new SiteItem
        {
            Id = "fbSite", Title = "空图标回退", Url = "https://example.com/fb", CategoryId = "fav",
            FaviconFile = emptyFavFile, FaviconData = Convert.ToBase64String(iconBytes)
        });
        SitesStore fbParsed = SitesStore.FromBackupText(iconFallbackStore.ToBackupJson());
        byte[] fbBytes = null;
        try { fbBytes = Convert.FromBase64String(fbParsed.Sites[0].FaviconData); } catch { }
        Check(fbBytes != null && fbBytes.Length == iconBytes.Length, "sites backup falls back to in-memory icon when file is empty");
        SitesStore fbJsonParsed = SitesStore.FromBackupText(iconFallbackStore.ToJsonForBackup());
        byte[] fbJsonBytes = null;
        try { fbJsonBytes = Convert.FromBase64String(fbJsonParsed.Sites[0].FaviconData); } catch { }
        Check(fbJsonBytes != null && fbJsonBytes.Length == iconBytes.Length, "sites JSON export falls back to in-memory icon when file is empty");

        // ---- ClipStore backup pinned text
        ClipStore.Items.Clear();
        ClipStore.Version = 0;
        Check(ClipStore.AddText("普通历史"), "clip seed history 1");
        Check(ClipStore.AddText("已有未收藏"), "clip seed history 2");
        ClipItem oldImage = new ClipItem { Kind = ClipItem.KindImage, Text = "", Image = "x.png", Hash = "h2", Pinned = true, Time = DateTime.Now };
        ClipStore.Items.Add(oldImage);
        List<ClipItem> importedPins = new List<ClipItem>();
        importedPins.Add(new ClipItem { Kind = ClipItem.KindText, Text = "已有未收藏", Pinned = true, Time = new DateTime(2026, 2, 1, 10, 0, 0) });
        importedPins.Add(new ClipItem { Kind = ClipItem.KindText, Text = "新收藏", Pinned = true, Time = new DateTime(2026, 2, 2, 10, 0, 0) });
        int skipped;
        int changedClips = ClipStore.ApplyBackupPinnedText(importedPins, false, out skipped);
        Check(changedClips == 2 && skipped == 0, "clip merge promotes existing and adds new");
        int pinnedTexts = 0;
        for (int i = 0; i < ClipStore.Items.Count; i++)
            if (ClipStore.Items[i].Kind == ClipItem.KindText && ClipStore.Items[i].Pinned) pinnedTexts++;
        Check(pinnedTexts == 2 && ClipStore.Items.Count == 4, "clip merge preserves image and history");
        List<ClipItem> replacePins = new List<ClipItem>();
        replacePins.Add(new ClipItem { Kind = ClipItem.KindText, Text = "仅替换收藏", Pinned = true, Time = new DateTime(2026, 3, 1, 10, 0, 0) });
        int replacedClips = ClipStore.ApplyBackupPinnedText(replacePins, true, out skipped);
        int pinnedTextsAfter = 0;
        bool imageKept = false;
        bool unpinnedKept = false;
        for (int i = 0; i < ClipStore.Items.Count; i++)
        {
            if (ClipStore.Items[i].Kind == ClipItem.KindText && ClipStore.Items[i].Pinned) pinnedTextsAfter++;
            if (ClipStore.Items[i].Kind == ClipItem.KindImage && ClipStore.Items[i].Pinned) imageKept = true;
            if (ClipStore.Items[i].Kind == ClipItem.KindText && !ClipStore.Items[i].Pinned && ClipStore.Items[i].Text == "普通历史") unpinnedKept = true;
        }
        Check(replacedClips == 1 && pinnedTextsAfter == 1, "clip replace replaces only pinned texts");
        Check(imageKept && unpinnedKept, "clip replace keeps pinned images and unpinned history");

        // ---- Unified backup export/parse/apply
        string achPath = Path.Combine(dir, "QuickSnip.achievements.json");
        File.WriteAllText(achPath,
            "{\"version\":1,\"firstRun\":\"2024-01-01\",\"daysUsed\":100,\"counts\":{\"lib\":30,\"clip\":5}}",
            new UTF8Encoding(false));

        Store src = new Store();
        src.DataPath = Path.Combine(dir, "src.data.json");
        src.Hotkey = "Ctrl+Alt+F5";
        src.ThemeMode = "dark";
        src.GroupList.Add("空G");
        src.GroupList.Add("G1");
        src.Snippets.Add(new Snippet { Id = "b1", Title = "备份片段", Keywords = "bk", Content = "hello", Group = "G1", Hotkey = "Ctrl+Alt+2" });

        string backupJson = BackupService.BuildBackupJson(src, "1.2.1");
        Check(backupJson.IndexOf('\n') < 0 && backupJson.IndexOf('\r') < 0, "backup JSON is single line");
        Check(backupJson.Contains("\"type\": \"quicksnip-backup\"") && backupJson.Contains("\"version\": 1"), "backup JSON has type and version");
        Check(!backupJson.Contains("\"theme\"") && !backupJson.Contains("clipKeepDays"), "backup JSON excludes global settings");
        Check(backupJson.Contains("\"faviconData\"") && !backupJson.Contains("onlineFetch"), "backup JSON includes site icons and excludes onlineFetch");
        BackupFile bf = BackupService.Parse(backupJson);
        BackupSummary bsum = bf.Summary;
        Check(bsum.SnippetCount == 1 && bsum.GroupCount == 2, "backup summary snippets/groups");
        Check(bsum.PinnedTextCount == 1 && bsum.SiteCount == 1 && bsum.IconCount == 1, "backup summary pinned/sites/icons");
        Check(bsum.CategoryCount == 4 && bsum.AchievementTotal == 35, "backup summary categories/achievements");

        bool badRejected = false;
        try { BackupService.Parse("{\"type\":\"other\",\"version\":1}"); }
        catch (FormatException) { badRejected = true; }
        Check(badRejected, "backup parse rejects wrong type");

        // Target with local data that must be preserved/removed according to replace semantics
        Store dst = new Store();
        dst.DataPath = Path.Combine(dir, "dst.data.json");
        dst.Hotkey = "Ctrl+Alt+Q";
        dst.ThemeMode = "light";
        // 备份里片段热键 Ctrl+Alt+2 与本机当前“剪贴板页”热键冲突：替换恢复也不能让片段抢走页面热键
        dst.ClipHotkey = "Ctrl+Alt+2";
        dst.GroupList.Add("本机组");
        dst.Snippets.Add(new Snippet { Id = "d1", Title = "本机片段", Keywords = "local", Content = "local", Group = "本机组" });
        Check(dst.Save(), "target store initial save");

        ClipStore.Items.Clear();
        ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = "本机普通", Hash = "local-unused", Pinned = false, Time = DateTime.Now });
        ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = "本机旧收藏", Hash = "local-pin", Pinned = true, Time = DateTime.Now });
        ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindImage, Text = "", Image = "local.png", Hash = "local-img", Pinned = true, Time = DateTime.Now });

        SitesStore tgtSites = new SitesStore();
        tgtSites.EnsureDefaults(true);
        tgtSites.OnlineFetch = true;
        tgtSites.Sites.Add(new SiteItem { Id = "old", Title = "本机站点", Url = "https://local.test/", CategoryId = "fav", FaviconFile = "old.png" });
        SitesStore.I = tgtSites;
        string oldFav = Path.Combine(SitesStore.FaviconDir(), "old.png");
        File.WriteAllBytes(oldFav, new byte[] { 1, 2, 3 });

        BackupApplyResult rr = bf.Apply(dst, true);
        Check(rr.Replaced && dst.Snippets.Count == 1 && dst.Snippets[0].Title == "备份片段", "backup replace snippets");
        Check(dst.Hotkey == "Ctrl+Alt+Q" && dst.ThemeMode == "light", "backup replace preserves global settings");
        Check(dst.ClipHotkey == "Ctrl+Alt+2" && dst.Snippets[0].Hotkey == "" && dst.Snippets[0].Keywords == "bk",
            "backup replace drops snippet hotkey conflicting with current page hotkey");
        Check(dst.GroupList.Count == 2 && dst.GroupList[0] == "空G" && dst.GroupList[1] == "G1", "backup replace groups keeps empty group");
        Check(dst.Hotkey == "Ctrl+Alt+Q" && dst.ThemeMode == "light", "backup replace preserves global settings");
        int pinnedTextCount = 0;
        bool hasLocalNormal = false;
        bool hasPinnedImage = false;
        for (int i = 0; i < ClipStore.Items.Count; i++)
        {
            ClipItem ci = ClipStore.Items[i];
            if (ci.Kind == ClipItem.KindText && ci.Pinned) pinnedTextCount++;
            if (ci.Kind == ClipItem.KindText && !ci.Pinned && ci.Text == "本机普通") hasLocalNormal = true;
            if (ci.Kind == ClipItem.KindImage && ci.Pinned) hasPinnedImage = true;
        }
        Check(pinnedTextCount == 1 && hasLocalNormal && hasPinnedImage, "backup replace clipboard only replaces pinned text");
        Check(SitesStore.I.Sites.Count == 1 && SitesStore.I.Sites[0].Url == "https://example.com/", "backup replace sites");
        string restoredFav = Path.Combine(SitesStore.FaviconDir(), "site1.png");
        Check(rr.IconsApplied == 1 && File.Exists(restoredFav) && File.ReadAllBytes(restoredFav).Length == iconBytes.Length, "backup replace restores site icon");
        Check(SitesStore.I.OnlineFetch == true, "backup replace preserves onlineFetch setting");
        Check(!File.Exists(oldFav), "backup replace cleans old favicon orphans");
        string achAfter = File.ReadAllText(achPath);
        Check(achAfter.Contains("2024-01-01") && achAfter.Contains("\"lib\": 30"), "backup replace achievements saved");

        // Merge a second backup: pinned text adds without duplicating sites; achievements take max
        string mergeJson = backupJson
            .Replace("仅替换收藏", "合并新增收藏")
            .Replace("\"daysUsed\": 100", "\"daysUsed\": 120")
            .Replace("\"lib\": 30", "\"lib\": 88");
        BackupFile mf = BackupService.Parse(mergeJson);
        BackupApplyResult mr = mf.Apply(dst, false);
        Check(!mr.Replaced && mr.SnippetsApplied == 1, "backup merge adds snippet");
        Check(mr.SitesApplied == 0 && mr.CategoriesAdded == 0, "backup merge dedupes sites");
        int pinnedAfterMerge = 0;
        for (int i = 0; i < ClipStore.Items.Count; i++)
            if (ClipStore.Items[i].Kind == ClipItem.KindText && ClipStore.Items[i].Pinned) pinnedAfterMerge++;
        Check(pinnedAfterMerge == 2 && mr.PinnedTextSkipped == 0, "backup merge adds pinned text");
        string achMerged = File.ReadAllText(achPath);
        Check(achMerged.Contains("\"lib\": 88") && achMerged.Contains("\"daysUsed\": 120"), "backup merge achievements take max");

        // 备份自身 firstRun 与 daysUsed 矛盾（今天首次启动却有 800 天）：即使本机 FirstRun 更早，
        // 合并校验也不能用本机的早日期把矛盾掩盖过去
        string todayBackupFirst = DateTime.Today.ToString("yyyy-MM-dd");
        string badAchJson = backupJson
            .Replace("\"firstRun\": \"2024-01-01\"", "\"firstRun\": \"" + todayBackupFirst + "\"")
            .Replace("\"daysUsed\": 100", "\"daysUsed\": 800");
        BackupFile baf = BackupService.Parse(badAchJson);
        bool badAchRejected = false;
        try { baf.Apply(dst, false); }
        catch (FormatException) { badAchRejected = true; }
        Check(badAchRejected, "backup merge rejects daysUsed beyond the backup's own firstRun");
        Check(File.ReadAllText(achPath) == achMerged, "rejected achievements backup leaves achievements file unchanged");

        // Merge a backup containing a new site: icon is materialized under a fresh file name, existing icon stays intact
        string newSiteJson = backupJson.Replace("https://example.com/", "https://new.example.com/");
        BackupFile nf = BackupService.Parse(newSiteJson);
        BackupApplyResult nr = nf.Apply(dst, false);
        string newFav = "";
        if (SitesStore.I.Sites.Count > 1 && !string.IsNullOrEmpty(SitesStore.I.Sites[SitesStore.I.Sites.Count - 1].FaviconFile))
            newFav = Path.Combine(SitesStore.FaviconDir(), SitesStore.I.Sites[SitesStore.I.Sites.Count - 1].FaviconFile);
        Check(nr.SitesApplied == 1 && nr.IconsApplied == 1 && newFav.Length > 0 && File.Exists(newFav) && File.ReadAllBytes(newFav).Length == iconBytes.Length,
            "backup merge adds site icon");
        Check(File.Exists(restoredFav) && File.ReadAllBytes(restoredFav).Length == iconBytes.Length, "backup merge keeps existing site icon");
        Check(SitesStore.I.Sites[SitesStore.I.Sites.Count - 1].FaviconData == "", "backup merge clears materialized icon base64 from memory");

        // Rollback icons: when sites save fails after MaterializeFavicon overwrites an existing icon, old icon bytes must be restored
        byte[] changedIcon = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 99, 98, 97, 96, 95, 94, 93, 92 };
        string changedIconJson = backupJson.Replace(Convert.ToBase64String(iconBytes), Convert.ToBase64String(changedIcon));
        BackupFile cf = BackupService.Parse(changedIconJson);
        bool iconSaveFailed = false;
        using (FileStream lockSites = new FileStream(SitesStore.DataPath(), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { cf.Apply(dst, true); }
            catch (IOException) { iconSaveFailed = true; }
        }
        Check(iconSaveFailed, "backup replace throws when sites save fails");
        Check(File.Exists(restoredFav) && File.ReadAllBytes(restoredFav).Length == iconBytes.Length, "backup replace failure restores overwritten icon bytes");
        Check(SitesStore.I.Sites.Count == 2, "backup replace failure restores site list");

        // Rollback: first save failure must restore in-memory data of all modules
        int clipsBeforeFail = ClipStore.Items.Count;
        int sitesBeforeFail = SitesStore.I.Sites.Count;
        Store bad = new Store();
        bad.DataPath = Path.Combine(dir, "missing_dir_for_rollback", "bad.json");
        bad.Snippets.Add(new Snippet { Id = "rb1", Title = "回滚片段", Keywords = "rb", Content = "x", Group = "" });
        bool threw = false;
        try { bf.Apply(bad, true); }
        catch (IOException) { threw = true; }
        Check(threw, "backup apply throws on store save failure");
        Check(bad.Snippets.Count == 1 && bad.Snippets[0].Title == "回滚片段", "backup failure restores store memory");
        Check(ClipStore.Items.Count == clipsBeforeFail && SitesStore.I.Sites.Count == sitesBeforeFail, "backup failure leaves clip/sites memory");

        // 网址数据锁定/读取失败时不能生成不完整备份，避免自动备份用空网址覆盖并轮转掉旧备份
        bool lockedBackupBlocked = false;
        bool wasLockedForBackup = SitesStore.I.SaveLocked;
        try
        {
            SitesStore.I.SaveLocked = true;
            try { BackupService.BuildBackupJson(dst, "1.2.1"); }
            catch (IOException) { lockedBackupBlocked = true; }
        }
        finally { SitesStore.I.SaveLocked = wasLockedForBackup; }
        Check(lockedBackupBlocked, "full backup export is blocked while sites store is locked");

        // 主数据读取失败且未恢复时同样不能生成完整备份（会自动备份并裁掉旧备份）
        Store lockedStore = new Store();
        lockedStore.DataPath = Path.Combine(dir, "locked.data.json");
        lockedStore.Snippets.Add(new Snippet { Id = "lb1", Title = "锁定片段", Keywords = "lb", Content = "x", Group = "" });
        bool lockedStoreBlocked = false;
        bool storePrevLock = lockedStore.SaveLocked;
        try
        {
            lockedStore.SaveLocked = true;
            try { BackupService.BuildBackupJson(lockedStore, "1.2.1"); }
            catch (IOException) { lockedStoreBlocked = true; }
        }
        finally { lockedStore.SaveLocked = storePrevLock; }
        Check(lockedStoreBlocked, "full backup export is blocked while main store failed to load");

        // 剪贴板数据读取失败被锁定时也不能生成缺少收藏文本的备份
        FieldInfo clipSaveLockField = typeof(ClipStore).GetField("saveLocked", BindingFlags.NonPublic | BindingFlags.Static);
        bool clipLockPrev = (bool)clipSaveLockField.GetValue(null);
        bool clipLoadedPrev = ClipStore.Loaded;
        try
        {
            clipSaveLockField.SetValue(null, true);
            ClipStore.Loaded = true;
            bool lockedClipBlocked = false;
            try { BackupService.BuildBackupJson(lockedStore, "1.2.1"); }
            catch (IOException) { lockedClipBlocked = true; }
            Check(lockedClipBlocked, "full backup export is blocked while clipboard store is locked");
        }
        finally
        {
            clipSaveLockField.SetValue(null, clipLockPrev);
            ClipStore.Loaded = clipLoadedPrev;
        }

        // 网址数据读取失败被锁定时，清理无主 favicon 不能删任何图标
        string lockedFav = Path.Combine(SitesStore.FaviconDir(), "locked-test.png");
        File.WriteAllBytes(lockedFav, new byte[] { 1, 2, 3 });
        bool wasSaveLocked = SitesStore.I.SaveLocked;
        try
        {
            SitesStore.I.SaveLocked = true;
            int lockedCleaned = SitesStore.CleanupUnusedFavicons();
            Check(lockedCleaned == 0 && File.Exists(lockedFav), "favicon cleanup skips when sites store is locked");
        }
        finally
        {
            SitesStore.I.SaveLocked = wasSaveLocked;
            try { File.Delete(lockedFav); } catch { }
        }

        // 清理无主 favicon 时要返回真实删除数与释放字节，供「清理旧文件」汇总统计
        string orphanFav = Path.Combine(SitesStore.FaviconDir(), "behavior-orphan.ico");
        File.WriteAllBytes(orphanFav, new byte[37]);
        long favFreed = 0;
        int favRemoved = SitesStore.CleanupUnusedFavicons(out favFreed);
        Check(favRemoved >= 1 && favFreed >= 37 && !File.Exists(orphanFav),
            "favicon cleanup reports removed count and freed bytes");

        Store cleanStore = new Store();
        cleanStore.DataPath = dataPath;
        cleanStore.AutoBackupDir = Path.Combine(dir, "cleanup_no_backup");
        if (!SitesStore.I.SaveLocked && string.IsNullOrEmpty(SitesStore.I.LoadError))
        {
            DataMaintenanceService.Cleanup(cleanStore);
            File.WriteAllBytes(orphanFav, new byte[37]);
            CleanupResult favClean = DataMaintenanceService.Cleanup(cleanStore);
            Check(favClean.DeletedFiles == 1 && favClean.FreedBytes == 37 && !File.Exists(orphanFav),
                "data maintenance cleanup counts removed orphan favicons and freed bytes");
        }

        // HotkeyAdvisor: recommends unused keys, preserves modifiers when possible, respects free probe and max count
        List<string> takenHk = new List<string>();
        takenHk.Add("Ctrl+Alt+X"); takenHk.Add("Ctrl+Alt+K");
        List<string> rec = HotkeyAdvisor.Recommend("Ctrl+Alt+M", takenHk, null, 3);
        bool recValid = rec.Count == 3;
        for (int i = 0; i < rec.Count; i++)
        {
            if (rec[i] == "Ctrl+Alt+M" || rec[i] == "Ctrl+Alt+X" || rec[i] == "Ctrl+Alt+K") recValid = false;
            for (int j = 0; j < i; j++) if (rec[i] == rec[j]) recValid = false;
        }
        Check(recValid, "hotkey advisor avoids current and taken keys");
        Check(rec.Count > 0 && rec[0].StartsWith("Ctrl+Alt+"), "hotkey advisor keeps modifiers when possible");
        List<string> rec2 = HotkeyAdvisor.Recommend("Alt+V", null, delegate(string k) { return k != "Alt+X"; }, 2);
        Check(rec2.Count == 2 && rec2[0] != "Alt+X" && rec2[0] != "Alt+V", "hotkey advisor skips keys reported busy");
        Check(Hotkeys.IsBuiltinSearchKey("Ctrl+K") && Hotkeys.IsBuiltinSearchKey("ctrl+f") && Hotkeys.IsBuiltinSearchKey("Control+F")
            && !Hotkeys.IsBuiltinSearchKey("Ctrl+Alt+K") && !Hotkeys.IsBuiltinSearchKey("Ctrl+Shift+F"),
            "builtin search hotkeys Ctrl+K and Ctrl+F are reserved");
        List<string> recBuiltin = HotkeyAdvisor.Recommend("Ctrl+K", null, null, 3);
        bool builtinRecSafe = recBuiltin.Count == 3;
        for (int i = 0; i < recBuiltin.Count; i++)
            if (Hotkeys.IsBuiltinSearchKey(recBuiltin[i]) || recBuiltin[i].StartsWith("Ctrl+") && recBuiltin[i].IndexOf("Alt+") < 0 && recBuiltin[i].IndexOf("Shift+") < 0)
                builtinRecSafe = false;
        Check(builtinRecSafe && recBuiltin[0] == "Ctrl+Alt+X", "hotkey advisor avoids reserved search keys and single-modifier suggestions");
        List<string> recSingle = HotkeyAdvisor.Recommend("Ctrl+A", null, null, 2);
        Check(recSingle.Count == 2 && recSingle[0] == "Ctrl+Alt+X" && recSingle[1] == "Ctrl+Alt+K",
            "hotkey advisor does not suggest single-modifier global hotkeys");

        // ---- Clipboard privacy rules
        Check(ClipPrivacy.IsExcluded("KeePassXC", "", ""), "clip privacy excludes built-in password manager process");
        Check(ClipPrivacy.IsExcluded("chrome", "登录 - Bitwarden", ""), "clip privacy excludes built-in password manager title");
        Check(ClipPrivacy.IsExcluded("CustomBank.exe", "", "custombank"), "clip privacy matches custom rule and strips .exe");
        Check(ClipPrivacy.IsExcluded("notepad", "工商银行 网银", "工商银行"), "clip privacy matches custom window title keyword");
        Check(!ClipPrivacy.IsExcluded("notepad", "普通文档", "工商银行"), "clip privacy does not exclude unrelated window");
        Check(!ClipPrivacy.IsExcluded("chrome", "GitHub", ""), "clip privacy does not over-block normal browser");

        // ---- Auto full backup: default dir, weekly due check, retention pruning
        string abRoot = Path.Combine(dir, "auto_backup_test");
        Directory.CreateDirectory(abRoot);
        Store abStore = new Store();
        abStore.DataPath = Path.Combine(abRoot, "QuickSnip.data.json");
        abStore.AutoBackupMode = 2;
        abStore.AutoBackupKeep = 3;
        DateTime t0 = new DateTime(DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day, DateTime.Now.Hour, DateTime.Now.Minute, 0);
        Check(AutoBackupService.ShouldRun(abStore, false, t0), "auto backup weekly is due when no backup exists");
        AutoBackupResult ab1 = AutoBackupService.RunIfDue(abStore, "1.2.1", false, t0);
        Check(ab1.Ran && ab1.Ok && File.Exists(ab1.Path), "auto backup writes first weekly file to default dir");
        if (File.Exists(ab1.Path)) File.SetLastWriteTime(ab1.Path, t0);
        string abDir = AutoBackupService.ResolveDir(abStore);
        Check(abDir == Path.Combine(abRoot, "backups"), "auto backup default dir under data dir backups");
        string abJson = File.Exists(ab1.Path) ? File.ReadAllText(ab1.Path, Encoding.UTF8) : "";
        Check(abJson.Contains("\"type\": \"quicksnip-backup\""), "auto backup file is a valid full backup");
        Check(!AutoBackupService.ShouldRun(abStore, false, t0.AddDays(6)), "auto backup weekly skips within 7 days");
        Check(AutoBackupService.ShouldRun(abStore, false, t0.AddDays(7)), "auto backup weekly runs again after 7 days");
        abStore.AutoBackupMode = 1;
        for (int i = 0; i < 5; i++)
            AutoBackupService.Run(abStore, "1.2.1", t0.AddDays(10).AddSeconds(i));
        string[] abFiles = Directory.GetFiles(abDir, AutoBackupService.Prefix + "*.json");
        Check(abFiles.Length == 3, "auto backup keeps only configured number of files");
        abStore.AutoBackupMode = 0;
        Check(!AutoBackupService.ShouldRun(abStore, true, t0), "auto backup disabled never runs");

        // ---- Auto backup: same-second duplicates sort by numeric suffix, newest is never pruned
        string abSameDir = Path.Combine(dir, "auto_backup_same_second_test");
        Directory.CreateDirectory(abSameDir);
        Store abSameStore = new Store();
        abSameStore.DataPath = dataPath;
        abSameStore.AutoBackupMode = 1;
        abSameStore.AutoBackupKeep = 3;
        abSameStore.AutoBackupDir = abSameDir;
        DateTime tSame = t0.AddDays(20);
        AutoBackupResult abSameLast = null;
        for (int i = 0; i < 11; i++)
            abSameLast = AutoBackupService.Run(abSameStore, "1.2.1", tSame);
        string[] abSameFiles = Directory.GetFiles(abSameDir, AutoBackupService.Prefix + "*.json");
        string abSameNewest = Path.Combine(abSameDir, AutoBackupService.SafeFileName(tSame) + "-11.json");
        Check(abSameLast != null && abSameLast.Ok && File.Exists(abSameNewest) && abSameFiles.Length == 3,
            "auto backup same-second copies keep newest by numeric suffix");
        abSameStore.AutoBackupMode = 0;

        // ---- Data maintenance: old backups/broken copies + orphan clip images
        string mtRoot = Path.Combine(dir, "maintenance_test");
        Directory.CreateDirectory(Path.Combine(mtRoot, "clips"));
        Store mtStore = new Store();
        mtStore.DataPath = Path.Combine(mtRoot, "QuickSnip.data.json");
        mtStore.AutoBackupMode = 0;
        File.WriteAllText(mtStore.DataPath, "{}");
        string oldBak = Path.Combine(mtRoot, "QuickSnip.data.json.bak-20200101-000000");
        string oldBroken = Path.Combine(mtRoot, "QuickSnip.data.json.broken-20200101-000000");
        string oldRestore = Path.Combine(mtRoot, "QuickSnip.before-restore-20200101-000000.json");
        string oldSitesRestore = Path.Combine(mtRoot, "QuickSnip.sites.json.restore-20200101-000000");
        string oldCorrupt = Path.Combine(mtRoot, "QuickSnip.jsonhistory.json.corrupt-20200101-000000");
        string rootTmp = Path.Combine(mtRoot, "QuickSnip.data.json.recover.tmp");
        string liveBak1 = Path.Combine(mtRoot, "QuickSnip.data.json.bak1");
        File.WriteAllText(oldBak, new string('x', 100));
        File.WriteAllText(oldBroken, new string('y', 50));
        File.WriteAllText(oldRestore, "restore-copy");
        File.WriteAllText(oldSitesRestore, "sites-restore-copy");
        File.WriteAllText(oldCorrupt, "corrupt-copy");
        File.WriteAllText(rootTmp, "partial-write");
        File.WriteAllText(liveBak1, "live");
        ClipStore.Items.Clear();
        ClipStore.Loaded = true;
        ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindImage, Image = "keep.png", Hash = "keep" });
        File.WriteAllBytes(Path.Combine(mtRoot, "clips", "keep.png"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(mtRoot, "clips", "orphan.png"), new byte[] { 4, 5, 6, 7 });
        DataStats mtStats = DataMaintenanceService.GetStats(mtStore);
        Check(mtStats.CleanableFiles >= 7 && mtStats.OrphanClipFiles == 1,
            "data maintenance stats count old backups, corrupt/restore copies, temp files and orphan clip");
        string sameDirBackup = Path.Combine(mtRoot, AutoBackupService.Prefix + "20261224-120000.json");
        File.WriteAllText(sameDirBackup, "1234567890");
        File.WriteAllText(Path.Combine(mtRoot, "unrelated.bin"), new string('z', 500));
        Store statSame = new Store();
        statSame.DataPath = mtStore.DataPath;
        statSame.AutoBackupDir = mtRoot;
        DataStats sameStats = DataMaintenanceService.GetStats(statSame);
        Check(sameStats.BackupFiles == 1 && sameStats.BackupBytes == 10, "data stats count backup bytes when backup dir equals data dir");
        string customDir = Path.Combine(mtRoot, "custom_backups");
        Directory.CreateDirectory(customDir);
        File.WriteAllText(Path.Combine(customDir, AutoBackupService.Prefix + "20261224-120001.json"), "12345");
        File.WriteAllText(Path.Combine(customDir, "other.txt"), new string('z', 500));
        statSame.AutoBackupDir = customDir;
        DataStats customStats = DataMaintenanceService.GetStats(statSame);
        Check(customStats.BackupFiles == 1 && customStats.BackupBytes == 5, "data stats ignore unrelated files in custom backup dir");
        CleanupResult mtClean = DataMaintenanceService.Cleanup(mtStore);
        Check(mtClean.DeletedFiles >= 6 && !File.Exists(oldBak) && !File.Exists(oldBroken) && !File.Exists(oldRestore)
            && !File.Exists(oldSitesRestore) && !File.Exists(oldCorrupt) && !File.Exists(rootTmp),
            "data maintenance cleans old backups, broken/corrupt/restore copies and root temp files");
        Check(File.Exists(liveBak1), "data maintenance keeps current .bak1 recovery copy");
        Check(File.Exists(Path.Combine(mtRoot, "clips", "keep.png")) && !File.Exists(Path.Combine(mtRoot, "clips", "orphan.png")),
            "data maintenance removes orphan clip image and keeps referenced image");

        // ---- Diagnostics report: includes useful status, excludes snippet content and paths
        Store diagStore = new Store();
        diagStore.DataPath = mtStore.DataPath;
        diagStore.Snippets.Add(new Snippet { Id = "dg1", Title = "敏感标题", Keywords = "k", Content = "TOP_SECRET_CONTENT_987654321", Group = "" });
        string diag = DiagnosticsService.BuildReport(diagStore);
        Check(diag.Contains("快贴 (QuickSnip) 诊断信息") && diag.Contains("页面热键状态") && diag.Contains("数据占用"),
            "diagnostics report includes version, hotkey status and data usage");
        Check(diag.IndexOf("TOP_SECRET_CONTENT_987654321") < 0 && diag.IndexOf(mtRoot) < 0,
            "diagnostics report excludes snippet text and data path");

        // ---- Global search: snippets, sites, pinned text clips only
        Store gsStore = new Store();
        gsStore.Snippets.Add(new Snippet { Id = "gs1", Title = "报销模板", Keywords = "财务", Content = "差旅报销明细", Group = "", Enabled = true });
        gsStore.Snippets.Add(new Snippet { Id = "gs2", Title = "周报", Keywords = "汇报", Content = "本周完成", Group = "", Enabled = true });
        gsStore.Snippets.Add(new Snippet { Id = "gsDisabled", Title = "报销停用模板", Keywords = "财务", Content = "停用片段不应出现在全局搜索", Group = "", Enabled = false });
        List<SiteItem> gsOldSites = new List<SiteItem>(SitesStore.I.Sites);
        List<ClipItem> gsOldClips = new List<ClipItem>(ClipStore.Items);
        try
        {
            SitesStore.I.Sites.Clear();
            SitesStore.I.Sites.Add(new SiteItem { Id = "gsSite1", Title = "报销系统", Url = "https://example.test/expense", Description = "财务报销入口", CategoryId = "" });
            ClipStore.Items.Clear();
            ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = "收藏的报销备注", Hash = "gsClip1", Pinned = true });
            ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = "未收藏的报销备注", Hash = "gsClip2", Pinned = false });
            ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindImage, Text = "报销图片文字", Image = "gs.png", Hash = "gsClip3", Pinned = true });

            List<GlobalSearchHit> gsHits = GlobalSearchService.Search(gsStore, "报销", 10);
            bool hasSnippet = false, hasSite = false, hasClip = false, hasNonPinned = false, hasImage = false, hasDisabled = false;
            for (int i = 0; i < gsHits.Count; i++)
            {
                if (gsHits[i].Kind == 0 && gsHits[i].Id == "gs1") hasSnippet = true;
                if (gsHits[i].Kind == 1 && gsHits[i].Id == "gsSite1") hasSite = true;
                if (gsHits[i].Kind == 2 && gsHits[i].Id == "gsClip1") hasClip = true;
                if (gsHits[i].Id == "gsClip2") hasNonPinned = true;
                if (gsHits[i].Id == "gsClip3") hasImage = true;
                if (gsHits[i].Id == "gsDisabled") hasDisabled = true;
            }
            Check(hasSnippet && hasSite && hasClip, "global search finds snippet, site and pinned text");
            Check(!hasNonPinned && !hasImage, "global search skips unpinned and non-text clips");
            Check(!hasDisabled && GlobalSearchService.Search(gsStore, "停用片段", 10).Count == 0,
                "global search skips disabled snippets like the snippet page search");
            Check(GlobalSearchService.Search(gsStore, "   ", 10).Count == 0, "global search empty query returns nothing");
            Check(!JsonPage.HasSearchText("  \t\r\n") && JsonPage.HasSearchText(" 报销 "),
                "json search treats whitespace-only input as no search");
            Check(GlobalSearchService.Search(gsStore, "报销", 2).Count == 2, "global search respects max results");
            int gsTotal;
            List<GlobalSearchHit> gsCapped = GlobalSearchService.Search(gsStore, "报销", 2, out gsTotal);
            Check(gsCapped.Count == 2 && gsTotal >= 3, "global search reports total hits before cap");
            List<GlobalSearchHit> gsTerms = GlobalSearchService.Search(gsStore, "财务 差旅", 10);
            Check(gsTerms.Count == 1 && gsTerms[0].Id == "gs1", "global search requires all space-separated terms");
            List<GlobalSearchHit> gsFullWidth = GlobalSearchService.Search(gsStore, "财务　差旅", 10);
            Check(gsFullWidth.Count == 1 && gsFullWidth[0].Id == "gs1", "global search splits full-width space separated terms");
            gsStore.Snippets.Add(new Snippet { Id = "gsKwExact", Title = "邮箱地址", Keywords = "mail, youxiang", Content = "工作邮箱", Group = "", Enabled = true });
            gsStore.Snippets.Add(new Snippet { Id = "gsTitleOnly", Title = "mail 清单", Keywords = "清单", Content = "邮箱整理", Group = "", Enabled = true });
            List<GlobalSearchHit> gsRank = GlobalSearchService.Search(gsStore, "mail", 10);
            Check(gsRank.Count >= 2 && gsRank[0].Id == "gsKwExact", "global search ranks exact multi-keyword match above title contains");

            gsStore.Snippets.Add(new Snippet { Id = "gsOneLine", Title = "长空白样本", Keywords = "", Content = new string('a', 119) + "😀bbb", Group = "", Enabled = true });
            gsStore.Snippets.Add(new Snippet { Id = "gsSpaces", Title = "空白折叠样本", Keywords = "", Content = "a" + new string(' ', 20000) + "b", Group = "", Enabled = true });
            List<GlobalSearchHit> gsOne = GlobalSearchService.Search(gsStore, "长空白样本", 10);
            string gsSub = gsOne.Count > 0 ? (gsOne[0].Subtitle ?? "") : "";
            bool surrogatePairOk = true;
            for (int i = 0; i < gsSub.Length; i++)
            {
                if (char.IsHighSurrogate(gsSub[i]))
                {
                    if (i + 1 >= gsSub.Length || !char.IsLowSurrogate(gsSub[i + 1])) surrogatePairOk = false;
                    else i++;
                }
                else if (char.IsLowSurrogate(gsSub[i])) surrogatePairOk = false;
            }
            Check(gsOne.Count == 1 && gsOne[0].Id == "gsOneLine" && surrogatePairOk && gsSub.EndsWith("…"),
                "global search summary truncation keeps surrogate pairs intact");
            List<GlobalSearchHit> gsSpaces = GlobalSearchService.Search(gsStore, "空白折叠样本", 10);
            Check(gsSpaces.Count == 1 && gsSpaces[0].Subtitle == "a b", "global search summary collapses long whitespace in one line");
            gsStore.Snippets.Add(new Snippet { Id = "gsOneLineSpace", Title = "截断空格样本", Keywords = "", Content = new string('a', 119) + " bcdef", Group = "", Enabled = true });
            List<GlobalSearchHit> gsSpaceCut = GlobalSearchService.Search(gsStore, "截断空格样本", 10);
            Check(gsSpaceCut.Count == 1 && gsSpaceCut[0].Subtitle == new string('a', 119) + "…",
                "global search summary does not leave a dangling space before ellipsis");
        }
        finally
        {
            SitesStore.I.Sites.Clear();
            SitesStore.I.Sites.AddRange(gsOldSites);
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(gsOldClips);
        }

        // ---- Snippet copy title follows the 20-char editor limit
        string dupTitle8 = "每周工作汇报模板";
        Check(ManagerForm.MakeCopyTitle(dupTitle8) == dupTitle8 + " 副本",
            "snippet duplicate keeps a title that fits the 20-char editor limit");
        string dupTitle20 = ManagerForm.MakeCopyTitle(new string('长', 20));
        Check(dupTitle20.Length == 20 && dupTitle20 == new string('长', 17) + " 副本",
            "snippet duplicate truncates only when the 20-char limit is exceeded");

        // ---- ClipStore: replace must promote local unpinned same text instead of leaving duplicates
        List<ClipItem> clipSnap = new List<ClipItem>(ClipStore.Items);
        try
        {
            ClipStore.Items.Clear();
            ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = "同一段收藏", Hash = "legacy-empty", Pinned = false, Time = new DateTime(2026, 5, 1, 8, 0, 0) });
            ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = "原有收藏", Hash = "legacy-pin", Pinned = true, Time = new DateTime(2026, 5, 2, 8, 0, 0) });
            List<ClipItem> samePins = new List<ClipItem>();
            samePins.Add(new ClipItem { Kind = ClipItem.KindText, Text = "同一段收藏", Pinned = true, Time = new DateTime(2026, 6, 1, 8, 0, 0) });
            int sameSkipped;
            int sameApplied = ClipStore.ApplyBackupPinnedText(samePins, true, out sameSkipped);
            int sameCount = 0;
            bool samePinned = false;
            for (int i = 0; i < ClipStore.Items.Count; i++)
            {
                if (ClipStore.Items[i].Kind == ClipItem.KindText && ClipStore.Items[i].Text == "同一段收藏")
                {
                    sameCount++;
                    if (ClipStore.Items[i].Pinned) samePinned = true;
                }
            }
            Check(sameApplied == 1 && sameCount == 1 && samePinned && ClipStore.Items.Count == 1,
                "clip replace promotes local unpinned same text without duplicate");

            ClipStore.Items.Clear();
            ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = "旧数据无哈希", Hash = "", Pinned = false, Time = new DateTime(2026, 5, 1, 9, 0, 0) });
            List<ClipItem> legacyPins = new List<ClipItem>();
            legacyPins.Add(new ClipItem { Kind = ClipItem.KindText, Text = "旧数据无哈希", Pinned = true, Time = new DateTime(2026, 6, 2, 9, 0, 0) });
            int legacyApplied = ClipStore.ApplyBackupPinnedText(legacyPins, false, out sameSkipped);
            Check(legacyApplied == 1 && ClipStore.Items.Count == 1 && ClipStore.Items[0].Pinned && ClipStore.Items[0].Hash.Length == 16,
                "clip merge promotes local unpinned text with missing hash");
        }
        finally
        {
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(clipSnap);
        }

        // ---- ClipStore.Touch: reusing an existing clip from app refreshes its time and moves it to top
        List<ClipItem> clipTouchSnap = new List<ClipItem>(ClipStore.Items);
        int clipKeepOld = ClipStore.KeepDays;
        try
        {
            ClipStore.KeepDays = 7;
            ClipStore.Items.Clear();
            ClipItem touchOld = new ClipItem { Kind = ClipItem.KindText, Text = "过期边缘旧记录", Hash = "touchOldHash0001", Time = DateTime.Now.AddDays(-10) };
            ClipItem touchNew = new ClipItem { Kind = ClipItem.KindText, Text = "较新记录", Hash = "touchNewHash0001", Time = DateTime.Now.AddMinutes(-5) };
            ClipStore.Items.Add(touchOld);
            ClipStore.Items.Add(touchNew);
            int touchVersionBefore = ClipStore.Version;
            bool touchOk = ClipStore.Touch(touchOld);
            Check(touchOk && ClipStore.Items.Count == 2 && object.ReferenceEquals(ClipStore.Items[0], touchOld)
                && object.ReferenceEquals(ClipStore.Items[1], touchNew) && touchOld.Time > DateTime.Now.AddMinutes(-1)
                && ClipStore.Version != touchVersionBefore,
                "clip touch refreshes time, promotes to top and survives keep-days trim");
        }
        finally
        {
            ClipStore.KeepDays = clipKeepOld;
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(clipTouchSnap);
        }

        // ---- 全局搜索复制收藏文本：按 hash + 文本定位收藏项并 Touch，非收藏/不匹配不动
        List<ClipItem> clipSearchTouchSnap = new List<ClipItem>(ClipStore.Items);
        try
        {
            ClipStore.Items.Clear();
            ClipItem searchPinned = new ClipItem { Kind = ClipItem.KindText, Text = "收藏的全局搜索文本", Hash = "searchHitHash0001", Pinned = true, Time = DateTime.Now.AddDays(-9) };
            ClipItem searchUnpinned = new ClipItem { Kind = ClipItem.KindText, Text = "未收藏的全局搜索文本", Hash = "searchHitHash0002", Pinned = false, Time = DateTime.Now.AddMinutes(-2) };
            ClipStore.Items.Add(searchUnpinned);
            ClipStore.Items.Add(searchPinned);
            int searchVersionBefore = ClipStore.Version;
            bool searchTouched = ClipStore.TouchPinnedText("searchHitHash0001", "收藏的全局搜索文本");
            Check(searchTouched && ClipStore.Items.Count == 2 && object.ReferenceEquals(ClipStore.Items[0], searchPinned)
                && searchPinned.Time > DateTime.Now.AddMinutes(-1) && ClipStore.Version != searchVersionBefore,
                "touch pinned text by search hit refreshes time and promotes to top");
            Check(!ClipStore.TouchPinnedText("searchHitHash0002", "未收藏的全局搜索文本")
                && !ClipStore.TouchPinnedText("missingHash", "收藏的全局搜索文本")
                && !ClipStore.TouchPinnedText("searchHitHash0001", "文本不一致"),
                "touch pinned text ignores unpinned entries and mismatched hash/text");
        }
        finally
        {
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(clipSearchTouchSnap);
        }

        // ---- ClipStore.Load: rebuild missing/invalid hashes so dedup invariant survives dirty/legacy files
        string clipJsonPath = ClipStore.JsonPath();
        byte[] clipJsonOld = File.Exists(clipJsonPath) ? File.ReadAllBytes(clipJsonPath) : null;
        List<ClipItem> clipLoadSnap = new List<ClipItem>(ClipStore.Items);
        bool clipLoadedOld = ClipStore.Loaded;
        try
        {
            File.WriteAllText(clipJsonPath,
                "{\"version\":1,\"items\":[{\"kind\":0,\"text\":\"无哈希文本\",\"pinned\":false,\"time\":\"2026-12-24T10:00:00\"}]}",
                new UTF8Encoding(false));
            ClipStore.Items.Clear();
            ClipStore.Loaded = false;
            ClipStore.Load();
            Check(ClipStore.Items.Count == 1 && ClipStore.Items[0].Hash.Length == 16,
                "clip load rebuilds missing hash");

            File.WriteAllText(clipJsonPath,
                "{\"version\":1,\"items\":[{\"kind\":0,\"text\":\"零时间文本\",\"pinned\":false,\"time\":\"0001-01-01T00:00:00\"}]}",
                new UTF8Encoding(false));
            ClipStore.Items.Clear();
            ClipStore.Loaded = false;
            ClipStore.Load();
            Check(ClipStore.Items.Count == 1 && ClipStore.Items[0].Time.Year > 2000,
                "clip load replaces DateTime.MinValue time with now");
        }
        finally
        {
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(clipLoadSnap);
            ClipStore.Loaded = clipLoadedOld;
            if (clipJsonOld != null) File.WriteAllBytes(clipJsonPath, clipJsonOld);
            else { try { File.Delete(clipJsonPath); } catch { } }
        }

        // ---- ClipStore: 写盘失败时收藏/删除/清空必须回滚内存并保留图片文件
        string clipFailJson = ClipStore.JsonPath();
        byte[] clipFailOldJson = File.Exists(clipFailJson) ? File.ReadAllBytes(clipFailJson) : null;
        List<ClipItem> clipFailSnap = new List<ClipItem>(ClipStore.Items);
        int clipFailVerOld = ClipStore.Version;
        bool clipFailLockOld = (bool)clipSaveLockField.GetValue(null);
        string clipFailBlocker = clipFailJson + ".tmp";
        string clipFailImageName = "behavior_rollback_fail.png";
        string clipFailImagePath = Path.Combine(ClipStore.ImageDir(), clipFailImageName);
        try
        {
            if (File.Exists(clipFailBlocker)) File.Delete(clipFailBlocker);
            if (Directory.Exists(clipFailBlocker)) Directory.Delete(clipFailBlocker, true);
            Directory.CreateDirectory(clipFailBlocker);
            clipSaveLockField.SetValue(null, false);
            ClipStore.Items.Clear();
            ClipStore.Version = 500;
            ClipItem failPin = new ClipItem { Kind = ClipItem.KindText, Text = "写盘失败收藏测试", Hash = "failpin000000001", Pinned = false, Time = DateTime.Now };
            ClipItem failText = new ClipItem { Kind = ClipItem.KindText, Text = "写盘失败删除测试", Hash = "failpin000000002", Pinned = false, Time = DateTime.Now };
            ClipItem failImg = new ClipItem { Kind = ClipItem.KindImage, Text = "", Image = clipFailImageName, Hash = "failpin000000003", Pinned = false, Time = DateTime.Now };
            ClipStore.Items.Add(failPin);
            ClipStore.Items.Add(failText);
            ClipStore.Items.Add(failImg);
            File.WriteAllBytes(clipFailImagePath, new byte[] { 1, 2, 3, 4 });

            int failVer = ClipStore.Version;
            bool pinSaved = ClipStore.TogglePin(0);
            Check(!pinSaved && !failPin.Pinned && ClipStore.Version == failVer && !string.IsNullOrEmpty(ClipStore.LastError),
                "clip toggle pin save failure rolls back state and reports error");

            bool delSaved = ClipStore.Delete(1);
            Check(!delSaved && ClipStore.Items.Count == 3 && object.ReferenceEquals(ClipStore.Items[1], failText)
                && ClipStore.Version == failVer && !string.IsNullOrEmpty(ClipStore.LastError),
                "clip delete save failure rolls back items and reports error");

            bool clearSaved = ClipStore.Clear(true);
            Check(!clearSaved && ClipStore.Items.Count == 3 && object.ReferenceEquals(ClipStore.Items[2], failImg)
                && ClipStore.Version == failVer && File.Exists(clipFailImagePath) && !string.IsNullOrEmpty(ClipStore.LastError),
                "clip clear save failure rolls back items and keeps image file");

            bool imgDelSaved = ClipStore.Delete(2);
            Check(!imgDelSaved && ClipStore.Items.Count == 3 && File.Exists(clipFailImagePath),
                "clip image delete save failure keeps image file");

            FieldInfo clipPendingField = typeof(ClipStore).GetField("pendingJson", BindingFlags.NonPublic | BindingFlags.Static);
            Check(clipPendingField.GetValue(null) == null, "clip failed explicit save does not leave pending retry JSON");

            // 去掉写入阻塞后正常删除应成功，并在写盘成功后清理图片
            Directory.Delete(clipFailBlocker, true);
            bool imgDelOk = ClipStore.Delete(2);
            Check(imgDelOk && ClipStore.Items.Count == 2 && !File.Exists(clipFailImagePath),
                "clip image delete succeeds and removes image file after save succeeds");
        }
        catch (Exception ex) { Check(false, "clip mutation failure test threw: " + ex.Message); }
        finally
        {
            try { if (File.Exists(clipFailBlocker)) File.Delete(clipFailBlocker); } catch { }
            try { if (Directory.Exists(clipFailBlocker)) Directory.Delete(clipFailBlocker, true); } catch { }
            try { if (File.Exists(clipFailImagePath)) File.Delete(clipFailImagePath); } catch { }
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(clipFailSnap);
            ClipStore.Version = clipFailVerOld;
            ClipStore.LastError = null;
            clipSaveLockField.SetValue(null, clipFailLockOld);
            if (clipFailOldJson != null) File.WriteAllBytes(clipFailJson, clipFailOldJson);
            else { try { File.Delete(clipFailJson); } catch { } }
        }

        // ---- ClipStore: 配额/天数 Trim 移除图片时必须等新 JSON 写盘成功后再删图片文件
        List<ClipItem> clipTrimSnap = new List<ClipItem>(ClipStore.Items);
        int clipTrimVerOld = ClipStore.Version;
        int clipTrimKeepOld = ClipStore.KeepDays;
        bool clipTrimLockOld = (bool)clipSaveLockField.GetValue(null);
        string clipTrimBlocker = clipFailJson + ".tmp";
        string clipTrimImgName = "behavior_trim_defer.png";
        string clipTrimImgPath = Path.Combine(ClipStore.ImageDir(), clipTrimImgName);
        FieldInfo clipPendingDeleteField = typeof(ClipStore).GetField("pendingImageDeletes", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo clipSaveNowMethod = typeof(ClipStore).GetMethod("SaveNow", BindingFlags.NonPublic | BindingFlags.Static);
        try
        {
            if (File.Exists(clipTrimBlocker)) File.Delete(clipTrimBlocker);
            if (Directory.Exists(clipTrimBlocker)) Directory.Delete(clipTrimBlocker, true);
            clipSaveLockField.SetValue(null, false);
            if (clipPendingDeleteField != null) ((List<string>)clipPendingDeleteField.GetValue(null)).Clear();
            ClipStore.Items.Clear();
            ClipStore.Version = 510;
            ClipItem trimImg = new ClipItem { Kind = ClipItem.KindImage, Text = "", Image = clipTrimImgName, Hash = "trimdefer0000001", Pinned = false, Time = DateTime.Now.AddDays(-10) };
            ClipStore.Items.Add(trimImg);
            File.WriteAllBytes(clipTrimImgPath, new byte[] { 5, 6, 7, 8 });
            ClipStore.KeepDays = 1;
            ClipStore.Trim();
            Check(ClipStore.Items.Count == 0 && File.Exists(clipTrimImgPath),
                "clip trim defers image deletion until trimmed JSON is saved");
            Directory.CreateDirectory(clipTrimBlocker);
            bool trimSaveFail = (bool)clipSaveNowMethod.Invoke(null, null);
            Check(!trimSaveFail && File.Exists(clipTrimImgPath),
                "clip trim keeps image when saving trimmed JSON fails");
            Directory.Delete(clipTrimBlocker, true);
            bool trimSaveOk = (bool)clipSaveNowMethod.Invoke(null, null);
            Check(trimSaveOk && !File.Exists(clipTrimImgPath),
                "clip trim deletes image after trimmed JSON saves");
        }
        catch (Exception ex) { Check(false, "clip trim deferred image test threw: " + ex.Message); }
        finally
        {
            try { if (File.Exists(clipTrimBlocker)) File.Delete(clipTrimBlocker); } catch { }
            try { if (Directory.Exists(clipTrimBlocker)) Directory.Delete(clipTrimBlocker, true); } catch { }
            try { if (File.Exists(clipTrimImgPath)) File.Delete(clipTrimImgPath); } catch { }
            ClipStore.KeepDays = clipTrimKeepOld;
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(clipTrimSnap);
            ClipStore.Version = clipTrimVerOld;
            ClipStore.LastError = null;
            clipSaveLockField.SetValue(null, clipTrimLockOld);
            if (clipPendingDeleteField != null) ((List<string>)clipPendingDeleteField.GetValue(null)).Clear();
            if (clipFailOldJson != null) File.WriteAllBytes(clipFailJson, clipFailOldJson);
            else { try { File.Delete(clipFailJson); } catch { } }
        }

        // ---- ClipStore: 同哈希图片替换时，如果新图片文件不存在，不能把旧图片排进待删队列删掉
        List<ClipItem> clipReplaceSnap = new List<ClipItem>(ClipStore.Items);
        int clipReplaceVerOld = ClipStore.Version;
        int clipReplaceKeepOld = ClipStore.KeepDays;
        bool clipReplaceLockOld = (bool)clipSaveLockField.GetValue(null);
        string clipReplaceJson = ClipStore.JsonPath();
        byte[] clipReplaceOldJson = File.Exists(clipReplaceJson) ? File.ReadAllBytes(clipReplaceJson) : null;
        string clipReplaceOldName = "behavior_replace_old.png";
        string clipReplaceNewName = "behavior_replace_missing.png";
        string clipReplaceOldPath = Path.Combine(ClipStore.ImageDir(), clipReplaceOldName);
        string clipReplaceNewPath = Path.Combine(ClipStore.ImageDir(), clipReplaceNewName);
        MethodInfo clipInsertMethod = typeof(ClipStore).GetMethod("InsertOrPromote", BindingFlags.NonPublic | BindingFlags.Static);
        try
        {
            clipSaveLockField.SetValue(null, false);
            if (clipPendingDeleteField != null) ((List<string>)clipPendingDeleteField.GetValue(null)).Clear();
            try { if (File.Exists(clipReplaceOldPath)) File.Delete(clipReplaceOldPath); } catch { }
            try { if (File.Exists(clipReplaceNewPath)) File.Delete(clipReplaceNewPath); } catch { }
            ClipStore.KeepDays = 0;
            ClipStore.Items.Clear();
            ClipStore.Version = 520;
            ClipItem replaceOld = new ClipItem { Kind = ClipItem.KindImage, Text = "", Image = clipReplaceOldName, Hash = "replreplace00001", Pinned = false, Time = DateTime.Now };
            ClipStore.Items.Add(replaceOld);
            File.WriteAllBytes(clipReplaceOldPath, new byte[] { 9, 8, 7, 6 });
            ClipItem replaceNew = new ClipItem { Kind = ClipItem.KindImage, Text = "", Image = clipReplaceNewName, Hash = "replreplace00001", Pinned = false, Time = DateTime.Now };
            clipInsertMethod.Invoke(null, new object[] { replaceNew });
            bool replaceSaved = (bool)clipSaveNowMethod.Invoke(null, null);
            Check(replaceSaved && ClipStore.Items.Count == 1 && ClipStore.Items[0].Image == clipReplaceNewName
                && File.Exists(clipReplaceOldPath),
                "clip image replacement keeps old image when replacement file is missing");
        }
        catch (Exception ex) { Check(false, "clip image replacement missing file test threw: " + ex.Message); }
        finally
        {
            try { if (File.Exists(clipReplaceOldPath)) File.Delete(clipReplaceOldPath); } catch { }
            try { if (File.Exists(clipReplaceNewPath)) File.Delete(clipReplaceNewPath); } catch { }
            ClipStore.KeepDays = clipReplaceKeepOld;
            ClipStore.Items.Clear();
            ClipStore.Items.AddRange(clipReplaceSnap);
            ClipStore.Version = clipReplaceVerOld;
            ClipStore.LastError = null;
            clipSaveLockField.SetValue(null, clipReplaceLockOld);
            if (clipPendingDeleteField != null) ((List<string>)clipPendingDeleteField.GetValue(null)).Clear();
            if (clipReplaceOldJson != null) File.WriteAllBytes(clipReplaceJson, clipReplaceOldJson);
            else { try { File.Delete(clipReplaceJson); } catch { } }
        }

        // ---- SitesStore: HTML 书签导入必须拒绝只有协议前缀、没有主机名的坏链接
        MethodInfo siteUrlCheck = typeof(SitesStore).GetMethod("IsImportableUrl", BindingFlags.NonPublic | BindingFlags.Static);
        Check(siteUrlCheck != null
            && !(bool)siteUrlCheck.Invoke(null, new object[] { "http://" })
            && !(bool)siteUrlCheck.Invoke(null, new object[] { "https://" })
            && !(bool)siteUrlCheck.Invoke(null, new object[] { "https://?x=1" })
            && !(bool)siteUrlCheck.Invoke(null, new object[] { "ftp://example.com" })
            && (bool)siteUrlCheck.Invoke(null, new object[] { "https://example.com/a?b=1" }),
            "html bookmark import rejects malformed http urls without host");

        // ---- JsonHistory / Sm4History: missing time falls back to now instead of year 1
        string jhFile = JsonHistory.FilePath();
        string sm4File = Sm4History.FilePath();
        byte[] jhOld = File.Exists(jhFile) ? File.ReadAllBytes(jhFile) : null;
        byte[] sm4Old = File.Exists(sm4File) ? File.ReadAllBytes(sm4File) : null;
        try
        {
            File.WriteAllText(jhFile, "{\"items\":[{\"text\":\"无时间记录\"}]}", new UTF8Encoding(false));
            JsonHistory.Load();
            bool jhTimeOk = JsonHistory.Items.Count == 1
                && JsonHistory.Items[0].Time.Year > 2000
                && Math.Abs((DateTime.Now - JsonHistory.Items[0].Time).TotalMinutes) < 5;
            Check(jhTimeOk, "json history missing time falls back to now");

            File.WriteAllText(sm4File,
                "{\"keys\":[{\"text\":\"00112233445566778899aabbccddeeff\"}],\"ivs\":[{\"text\":\"0102030405060708090a0b0c0d0e0f10\"}]}",
                new UTF8Encoding(false));
            Sm4History.Load();
            bool sm4TimeOk = Sm4History.Keys.Count == 1 && Sm4History.Keys[0].Time.Year > 2000
                && Sm4History.Ivs.Count == 1 && Sm4History.Ivs[0].Time.Year > 2000;
            Check(sm4TimeOk, "sm4 history missing time falls back to now");

            // UTF-8 密钥/IV 的首尾空格是实际参与计算的字节，历史必须原样保存，不能 Trim 掉
            string spacedKey = " 12345678901234 ";
            Sm4History.Add(false, spacedKey);
            Check(Sm4History.Keys.Count > 0 && Sm4History.Keys[0].Text == spacedKey
                && Sm4Fmt.Hex(Sm4Fmt.Key(Sm4History.Keys[0].Text, Sm4Fmt.Utf8, "密钥"))
                   == Sm4Fmt.Hex(Sm4Fmt.Key(spacedKey, Sm4Fmt.Utf8, "密钥")),
                "sm4 history keeps leading/trailing spaces of utf8 keys");

            // 历史写盘失败时 Add 不能返回成功，也不能把未保存的条目留在内存里
            FieldInfo jhLockField = typeof(JsonHistory).GetField("saveLocked", BindingFlags.NonPublic | BindingFlags.Static);
            bool jhLockPrev = (bool)jhLockField.GetValue(null);
            List<HistoryItem> jhItemsPrev = new List<HistoryItem>(JsonHistory.Items);
            string jhTmpBlocker = jhFile + ".tmp";
            try
            {
                if (File.Exists(jhTmpBlocker)) File.Delete(jhTmpBlocker);
                if (Directory.Exists(jhTmpBlocker)) Directory.Delete(jhTmpBlocker, true);
                Directory.CreateDirectory(jhTmpBlocker);
                JsonHistory.Items.Clear();
                jhLockField.SetValue(null, false);
                bool jhAdded = JsonHistory.Add("历史保存失败测试");
                Check(!jhAdded && JsonHistory.Items.Count == 0 && !string.IsNullOrEmpty(JsonHistory.LastError),
                    "json history add reports write failure and rolls back memory");

                // 删除 / 清空写盘失败同样不能把内存改成“已删除”，否则重启后记录又出现
                JsonHistory.Items.Add(new HistoryItem(DateTime.Now, "删除失败保留1"));
                JsonHistory.Items.Add(new HistoryItem(DateTime.Now, "删除失败保留2"));
                bool jhDeleted = JsonHistory.Delete(0);
                Check(!jhDeleted && JsonHistory.Items.Count == 2 && JsonHistory.Items[0].Text == "删除失败保留1"
                    && !string.IsNullOrEmpty(JsonHistory.LastError),
                    "json history delete reports write failure and rolls back memory");
                bool jhCleared = JsonHistory.Clear();
                Check(!jhCleared && JsonHistory.Items.Count == 2 && !string.IsNullOrEmpty(JsonHistory.LastError),
                    "json history clear reports write failure and rolls back memory");
            }
            finally
            {
                try { if (Directory.Exists(jhTmpBlocker)) Directory.Delete(jhTmpBlocker, true); } catch { }
                JsonHistory.Items.Clear();
                JsonHistory.Items.AddRange(jhItemsPrev);
                jhLockField.SetValue(null, jhLockPrev);
            }

            // SM4 历史密钥/IV 删除、清空写盘失败也要回滚并报错
            FieldInfo sm4LockField = typeof(Sm4History).GetField("saveLocked", BindingFlags.NonPublic | BindingFlags.Static);
            bool sm4LockPrev = (bool)sm4LockField.GetValue(null);
            List<HistoryItem> sm4KeysPrev = new List<HistoryItem>(Sm4History.Keys);
            List<HistoryItem> sm4IvsPrev = new List<HistoryItem>(Sm4History.Ivs);
            string sm4TmpBlocker = sm4File + ".tmp";
            try
            {
                if (File.Exists(sm4TmpBlocker)) File.Delete(sm4TmpBlocker);
                if (Directory.Exists(sm4TmpBlocker)) Directory.Delete(sm4TmpBlocker, true);
                Directory.CreateDirectory(sm4TmpBlocker);
                sm4LockField.SetValue(null, false);
                Sm4History.Keys.Clear();
                Sm4History.Keys.Add(new HistoryItem(DateTime.Now, "删除失败密钥1"));
                Sm4History.Keys.Add(new HistoryItem(DateTime.Now, "删除失败密钥2"));
                bool sm4Deleted = Sm4History.Delete(false, 0);
                Check(!sm4Deleted && Sm4History.Keys.Count == 2 && Sm4History.Keys[0].Text == "删除失败密钥1"
                    && !string.IsNullOrEmpty(Sm4History.LastError),
                    "sm4 history delete reports write failure and rolls back memory");
                bool sm4Cleared = Sm4History.Clear(false);
                Check(!sm4Cleared && Sm4History.Keys.Count == 2 && !string.IsNullOrEmpty(Sm4History.LastError),
                    "sm4 history clear reports write failure and rolls back memory");

                // 备注保存和自动记入的新增/置顶同样不能在写盘失败后留下假状态
                Sm4History.Keys.Clear();
                DateTime oldBTime = new DateTime(2020, 1, 2, 3, 4, 5);
                HistoryItem keepA = new HistoryItem(DateTime.Now, "旧密钥A");
                HistoryItem keepB = new HistoryItem(oldBTime, "旧密钥B");
                keepB.Note = "旧备注";
                Sm4History.Keys.Add(keepA);
                Sm4History.Keys.Add(keepB);
                bool sm4Note = Sm4History.SetNote(false, 1, "新备注");
                Check(!sm4Note && Sm4History.Keys.Count == 2 && Sm4History.Keys[1].Note == "旧备注"
                    && !string.IsNullOrEmpty(Sm4History.LastError),
                    "sm4 history note reports write failure and rolls back memory");
                bool sm4DupAdded = Sm4History.Add(false, "旧密钥B");
                Check(!sm4DupAdded && Sm4History.Keys.Count == 2
                    && Sm4History.Keys[0].Text == "旧密钥A" && Sm4History.Keys[1].Text == "旧密钥B"
                    && Sm4History.Keys[1].Note == "旧备注" && Sm4History.Keys[1].Time == oldBTime
                    && !string.IsNullOrEmpty(Sm4History.LastError),
                    "sm4 history duplicate add reports write failure and rolls back order, note and time");
                bool sm4NewAdded = Sm4History.Add(false, "新增失败密钥");
                Check(!sm4NewAdded && Sm4History.Keys.Count == 2 && Sm4History.Keys[0].Text == "旧密钥A"
                    && !string.IsNullOrEmpty(Sm4History.LastError),
                    "sm4 history add reports write failure and rolls back memory");
            }
            finally
            {
                try { if (Directory.Exists(sm4TmpBlocker)) Directory.Delete(sm4TmpBlocker, true); } catch { }
                Sm4History.Keys.Clear();
                Sm4History.Keys.AddRange(sm4KeysPrev);
                Sm4History.Ivs.Clear();
                Sm4History.Ivs.AddRange(sm4IvsPrev);
                sm4LockField.SetValue(null, sm4LockPrev);
            }
        }
        finally
        {
            if (jhOld != null) File.WriteAllBytes(jhFile, jhOld);
            else { try { File.Delete(jhFile); } catch { } }
            if (sm4Old != null) File.WriteAllBytes(sm4File, sm4Old);
            else { try { File.Delete(sm4File); } catch { } }
        }

        // ---- Achievements.Load: corrupt firstRun/daysUsed clamped to the same sane range as import
        string achFile = Path.Combine(dir, "QuickSnip.achievements.json");
        byte[] achOld = File.Exists(achFile) ? File.ReadAllBytes(achFile) : null;
        try
        {
            File.WriteAllText(achFile,
                "{\"version\":1,\"firstRun\":\"0001-01-01\",\"daysUsed\":999999,\"counts\":{\"lib\":3}}",
                new UTF8Encoding(false));
            Type achType = typeof(Store).Assembly.GetType("QuickSnip.Achievements");
            object achObj = Activator.CreateInstance(achType, true);
            achType.GetMethod("Load", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(achObj, null);
            DateTime achFirst = (DateTime)achType.GetField("FirstRun").GetValue(achObj);
            int achDays = (int)achType.GetField("DaysUsed").GetValue(achObj);
            int achPropDays = (int)achType.GetProperty("Days").GetValue(achObj, null);
            Check(achFirst >= new DateTime(2020, 1, 1) && achFirst <= DateTime.Today && achDays == 3650 && achPropDays <= 3650,
                "achievements load clamps corrupt firstRun and daysUsed");
        }
        finally
        {
            if (achOld != null) File.WriteAllBytes(achFile, achOld);
            else { try { File.Delete(achFile); } catch { } }
        }

        // ---- Achievements.Bump: 陪伴天数里程碑在当天第一次操作时提示一次，同一天后续操作不再重复
        byte[] achOld2 = File.Exists(achFile) ? File.ReadAllBytes(achFile) : null;
        try
        {
            Type achType2 = typeof(Store).Assembly.GetType("QuickSnip.Achievements");
            object achObj2 = Activator.CreateInstance(achType2, true);
            achType2.GetField("FirstRun").SetValue(achObj2, DateTime.Today.AddDays(-6));
            Dictionary<string, int> achCounts = (Dictionary<string, int>)achType2.GetField("Counts").GetValue(achObj2);
            achCounts["lib"] = 1;
            MethodInfo bump = achType2.GetMethod("Bump", BindingFlags.Instance | BindingFlags.Public, null,
                new Type[] { typeof(string), typeof(string) }, null);
            string msgDay = (string)bump.Invoke(achObj2, new object[] { "lib", "special-day-test" });
            Check(msgDay != null && msgDay.IndexOf("陪伴 7 天", StringComparison.Ordinal) >= 0,
                "achievements first bump on day 7 reports companionship milestone");
            string msgDay2 = (string)bump.Invoke(achObj2, new object[] { "clip", "special-day-test-2" });
            Check(msgDay2 == null || msgDay2.IndexOf("陪伴 7 天", StringComparison.Ordinal) < 0,
                "achievements same-day bump does not repeat day milestone");
        }
        finally
        {
            if (achOld2 != null) File.WriteAllBytes(achFile, achOld2);
            else { try { File.Delete(achFile); } catch { } }
        }

        // ---- SitesStore.DecodeHtml: Content-Type 带引号的 charset 也要认
        try
        {
            MethodInfo dec = typeof(SitesStore).GetMethod("DecodeHtml", BindingFlags.Static | BindingFlags.NonPublic);
            byte[] gbkBytes = Encoding.GetEncoding(936).GetBytes("<title>中文测试</title>");
            string decHtml = (string)dec.Invoke(null, new object[] { gbkBytes, "text/html; charset=\"gbk\"" });
            Check(decHtml != null && decHtml.IndexOf("中文测试", StringComparison.Ordinal) >= 0,
                "sites decode html supports quoted charset in content-type");
        }
        catch (Exception ex) { Check(false, "sites decode html test threw: " + ex.Message); }

        // ---- 添加网址按域名自动生成标题：超长域名截断到 20 字时不能切坏 emoji 代理对
        string emojiHost = "a" + "\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600" + ".com";
        string autoTitle = SitesStore.AutoTitleFromHost(emojiHost);
        bool autoTitleOk = autoTitle.Length <= SitesStore.TitleMax && autoTitle.Length > 0;
        if (autoTitleOk)
        {
            char tail = autoTitle[autoTitle.Length - 1];
            if (char.IsHighSurrogate(tail)) autoTitleOk = false;
            else if (char.IsLowSurrogate(tail) && (autoTitle.Length < 2 || !char.IsHighSurrogate(autoTitle[autoTitle.Length - 2]))) autoTitleOk = false;
        }
        Check(autoTitleOk && SitesStore.AutoTitleFromHost("example.com") == "example.com",
            "sites auto title from emoji host cuts without splitting surrogate pair");

        // ---- SitesStore.ImportHtml: <AREA> 等以 <A 开头的标签不能被当成书签链接；<DD> 简介要随链接导入
        string areaHtml = Path.Combine(dir, "import-area-test.html");
        string exportHtml = Path.Combine(dir, "import-export-desc-test.html");
        string inlineHtml = Path.Combine(dir, "import-inline-desc-test.html");
        string closedDtHtml = Path.Combine(dir, "import-closed-dt-desc-test.html");
        string folderDescHtml = Path.Combine(dir, "import-folder-desc-test.html");
        SitesStore oldSitesI = SitesStore.I;
        string sitesDataPath = SitesStore.DataPath();
        byte[] oldSitesData = File.Exists(sitesDataPath) ? File.ReadAllBytes(sitesDataPath) : null;
        try
        {
            File.WriteAllText(areaHtml,
                "<DL><p><DT><AREA HREF=\"https://bad.test/area\"><DT><A HREF=\"https://good.test/page\">Good</A><DD>简介 &amp; 说明</DL>",
                new UTF8Encoding(false));
            SitesStore imp = new SitesStore();
            imp.EnsureDefaults(false);
            SitesStore.I = imp;
            int areaImported = SitesStore.ImportHtml(areaHtml);
            Check(areaImported == 1 && imp.Sites.Count == 1 && imp.Sites[0].Url == "https://good.test/page"
                && imp.Sites[0].Description == "简介 & 说明",
                "sites import html ignores area tags before anchors and keeps description");

            // 自己导出的 HTML（含简介）重新导入后标题、简介不能丢
            SitesStore exp = new SitesStore();
            exp.EnsureDefaults(false);
            exp.Sites.Add(new SiteItem
            {
                Url = "https://desc.test/path?x=1&y=2",
                Title = "简介站点",
                Description = "描述 <&> 原样回来",
                CategoryId = "fav",
                SortOrder = 0
            });
            SitesStore.I = exp;
            SitesStore.ExportHtml(exportHtml);
            SitesStore re = new SitesStore();
            re.EnsureDefaults(false);
            SitesStore.I = re;
            int descImported = SitesStore.ImportHtml(exportHtml);
            Check(descImported == 1 && re.Sites.Count == 1
                && re.Sites[0].Url == "https://desc.test/path?x=1&y=2"
                && re.Sites[0].Title == "简介站点"
                && re.Sites[0].Description == "描述 <&> 原样回来",
                "sites export html and import back keep title and description");

            // <DD> 简介里有内联标签时不能截断，也不能把简介里的 <a> 误当成新书签导入
            File.WriteAllText(inlineHtml,
                "<DL><p><DT><A HREF=\"https://inline.test/one\">One</A>" +
                "<DD>第一行 <b>加粗</b> 和 <a href=\"https://bad.test/fake\">假链接</a>" +
                "<DT><A HREF=\"https://inline.test/two\">Two</A><DD>第二个简介</DL>",
                new UTF8Encoding(false));
            SitesStore inl = new SitesStore();
            inl.EnsureDefaults(false);
            SitesStore.I = inl;
            int inlineImported = SitesStore.ImportHtml(inlineHtml);
            Check(inlineImported == 2 && inl.Sites.Count == 2
                && inl.Sites[0].Url == "https://inline.test/one"
                && inl.Sites[0].Description == "第一行 加粗 和 假链接"
                && inl.Sites[1].Url == "https://inline.test/two"
                && inl.Sites[1].Description == "第二个简介",
                "sites import html keeps inline markup in description without importing fake anchors");

            // 有些导出格式在链接后带 </DT>：紧随其后的 <DD> 简介不能因此丢失
            File.WriteAllText(closedDtHtml,
                "<DL><p><DT><A HREF=\"https://closed.test/one\">One</A></DT><DD>闭合DT后的简介" +
                "<DT><A HREF=\"https://closed.test/two\">Two</A></DT><DD>第二段简介</DL>",
                new UTF8Encoding(false));
            SitesStore closedDt = new SitesStore();
            closedDt.EnsureDefaults(false);
            SitesStore.I = closedDt;
            int closedDtImported = SitesStore.ImportHtml(closedDtHtml);
            Check(closedDtImported == 2 && closedDt.Sites.Count == 2
                && closedDt.Sites[0].Description == "闭合DT后的简介"
                && closedDt.Sites[1].Description == "第二段简介",
                "sites import html keeps description after closing DT tag");

            // 新文件夹的 <DD> 说明不能误挂到上一条书签上
            File.WriteAllText(folderDescHtml,
                "<DL><p><DT><A HREF=\"https://folder.test/one\">One</A>" +
                "<DT><H3>资料</H3><DD>这是文件夹说明<DL><p>" +
                "<DT><A HREF=\"https://folder.test/two\">Two</A></DL></DL>",
                new UTF8Encoding(false));
            SitesStore folderDesc = new SitesStore();
            folderDesc.EnsureDefaults(false);
            SitesStore.I = folderDesc;
            int folderDescImported = SitesStore.ImportHtml(folderDescHtml);
            Check(folderDescImported == 2 && folderDesc.Sites.Count == 2
                && folderDesc.Sites[0].Description == ""
                && folderDesc.Sites[1].Url == "https://folder.test/two"
                && folderDesc.Sites[1].CategoryId != "fav"
                && string.IsNullOrEmpty(folderDesc.Sites[1].Description),
                "sites import html does not attach folder description to previous bookmark");
        }
        catch (Exception ex) { Check(false, "sites import html area test threw: " + ex.Message); }
        finally
        {
            SitesStore.I = oldSitesI;
            if (oldSitesData != null) File.WriteAllBytes(sitesDataPath, oldSitesData);
            else { try { File.Delete(sitesDataPath); } catch { } }
            try { File.Delete(areaHtml); } catch { }
            try { File.Delete(exportHtml); } catch { }
            try { File.Delete(inlineHtml); } catch { }
            try { File.Delete(closedDtHtml); } catch { }
            try { File.Delete(folderDescHtml); } catch { }
        }

        // ---- FlatList: 下拉选择按下和松开落在不同行时，按松开所在行选择；空白处按下再滑到行上不算点击
        try
        {
            ProbeFlatList fl = new ProbeFlatList();
            fl.Size = new Size(200, 90);
            fl.RowHeight = 30;
            fl.RowTotal = 3;
            fl.CreateControl();
            int clickCount = 0;
            int clickIndex = -1;
            fl.ItemClick += delegate { clickCount++; clickIndex = fl.SelectedIndex; };
            fl.SimDown(20, 15);
            fl.SimUp(20, 45);
            Check(clickCount == 1 && clickIndex == 1 && fl.SelectedIndex == 1,
                "flat list click uses row under mouse up");

            int beforeClick = clickCount;
            fl.SimDown(20, 300);
            fl.SimUp(20, 45);
            Check(clickCount == beforeClick, "flat list click ignores press outside rows");

            ProbeFlatList dragList = new ProbeFlatList();
            dragList.Size = new Size(200, 90);
            dragList.RowHeight = 30;
            dragList.RowTotal = 3;
            dragList.CreateControl();
            dragList.SimDown(20, 15);
            dragList.SimUp(20, 45);
            Check(dragList.SelectedIndex == 0, "flat list drag release keeps pressed row when no ItemClick subscriber");

            // 键盘/程序选中把底行滚进视口时会整体平移，必须整块重画，不能只重绘新旧两行留下残影
            ProbeFlatList scrollList = new ProbeFlatList();
            scrollList.Size = new Size(200, 90);
            scrollList.RowHeight = 30;
            scrollList.RowTotal = 6;
            scrollList.CreateControl();
            scrollList.SelectedIndex = 2;
            Rectangle invRect = Rectangle.Empty;
            int invCount = 0;
            scrollList.Invalidated += delegate(object sender, InvalidateEventArgs e) { invRect = e.InvalidRect; invCount++; };
            scrollList.SelectedIndex = 3;
            Check(invCount > 0 && invRect.Width >= scrollList.ClientSize.Width && invRect.Height >= scrollList.ClientSize.Height,
                "flat list selection that scrolls invalidates the whole list");
        }
        catch (Exception ex) { Check(false, "flat list mouse test threw: " + ex.Message); }

        ChipList keyChips = new ChipList();
        keyChips.Size = new Size(668, 56);
        string legacyKey20 = new string('k', 20);
        string tooLongKey21 = new string('x', 21);
        keyChips.SetAll(legacyKey20 + ", " + tooLongKey21);
        Check(keyChips.Values.Count == 1 && keyChips.Values[0] == legacyKey20,
            "chip list keeps 20-char legacy keyword and rejects 21-char keyword");
        string addedKey20 = new string('z', 20);
        keyChips.Add(addedKey20);
        Check(keyChips.Values.Count == 2 && keyChips.Values[1] == addedKey20,
            "chip list accepts new 20-char keyword");

        // ---- WindowFrameLayer：圆角内沿必须补与宿主一致的底色，不能留透明缝透出桌面背景
        try
        {
            Color hostBg = Color.FromArgb(242, 243, 247);
            Form host = new Form();
            host.FormBorderStyle = FormBorderStyle.None;
            host.Size = new Size(220, 160);
            host.BackColor = hostBg;
            Type layerType = typeof(Store).Assembly.GetType("QuickSnip.WindowFrameLayer");
            ConstructorInfo layerCtor = layerType.GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null, new Type[] { typeof(Form) }, null);
            object layer = layerCtor.Invoke(new object[] { host });
            MethodInfo renderMi = layerType.GetMethod("Render", BindingFlags.Instance | BindingFlags.NonPublic);
            renderMi.Invoke(layer, new object[] { host.Width, host.Height });
            Bitmap layerCanvas = (Bitmap)layerType.GetField("canvas", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(layer);
            bool seamFilled = true;
            int[,] seamPts = new int[,] { { 6, 2 }, { 2, 6 }, { 4, 3 }, { 3, 4 }, { 8, 1 } };
            for (int i = 0; i < seamPts.GetLength(0); i++)
            {
                Color c = layerCanvas.GetPixel(seamPts[i, 0], seamPts[i, 1]);
                if (c.A != 255) seamFilled = false;
            }
            Color center = layerCanvas.GetPixel(20, 20);
            Check(seamFilled && center.A == 0, "window frame layer fills corner seam with host background");
            IDisposable layerDisp = layer as IDisposable;
            if (layerDisp != null) layerDisp.Dispose();
            host.Dispose();
        }
        catch (Exception ex) { Check(false, "window frame layer corner seam test threw: " + ex.Message); }

        Check(Hotkeys.Format(Keys.Control | Keys.Alt, Keys.A) == "Ctrl+Alt+A", "hotkeys format Ctrl+Alt+A");
        Check(Hotkeys.Same("alt+ctrl+a", "Ctrl+Alt+A"), "hotkeys Same ignores order and case");
        Check(!Hotkeys.Same("Ctrl+Alt+B", "Ctrl+Alt+A"), "hotkeys Same distinguishes keys");
        uint hkMods, hkVk;
        Check(!Hotkeys.Parse("A", out hkMods, out hkVk) && Hotkeys.Parse("Ctrl+Shift+F5", out hkMods, out hkVk) && hkVk == 0x74,
            "hotkeys Parse requires modifier and parses F5");
        Check(!Hotkeys.Parse("Ctrl+A+B", out hkMods, out hkVk) && !Hotkeys.Same("Ctrl+A+B", "Ctrl+B"),
            "hotkeys Parse rejects multiple base keys instead of silently using the last");

        MethodInfo trayDelay = typeof(App).GetMethod("TrayRetryDelayMs", BindingFlags.NonPublic | BindingFlags.Static);
        int[] trayExpected = new int[] { 1000, 2000, 4000, 8000, 15000, 15000 };
        bool trayDelaysOk = trayDelay != null;
        for (int i = 0; trayDelay != null && i < trayExpected.Length; i++)
        {
            int got = (int)trayDelay.Invoke(null, new object[] { i + 1 });
            if (got != trayExpected[i]) { trayDelaysOk = false; break; }
        }
        Check(trayDelaysOk, "tray retry delays follow 1/2/4/8/15 second schedule");

        if (fail > 0)
        {
            Console.WriteLine("BEHAVIOR FAILED (" + fail + ")");
            Environment.Exit(1);
        }
        Console.WriteLine("BEHAVIOR OK");
    }
}