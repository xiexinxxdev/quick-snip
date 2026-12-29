using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuickSnip
{
    public class SiteCategory
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "";
        public List<SiteCategory> Children = new List<SiteCategory>();
        public bool IsFavorite;
    }

    public class SiteItem
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Title = "";
        public string Url = "";
        public string Description = "";
        public string CategoryId = "fav";
        public string SubCategoryId = "";
        public int OpenMode = 0; // 0 默认设置, 1 系统浏览器, 2 Chrome, 3 Chrome 无痕, 4 Edge, 5 Edge 无痕, 6 360极速, 7 360极速无痕, 8 360安全
        public DateTime Created = DateTime.Now;
        public DateTime LastOpened = DateTime.MinValue;
        public int UseCount;
        public int SortOrder;
        public string FaviconFile = "";
        public string FaviconData = ""; // 备份携带的 base64 图标数据，导入时由 MaterializeFavicon 写回文件
    }

    public class OpenModeOption
    {
        public int Mode;
        public string Name;
        public OpenModeOption(int mode, string name) { Mode = mode; Name = name; }
    }

    /// <summary>网址快贴数据：独立保存在 QuickSnip.sites.json，图标放在 QuickSnip.sites.favicons。</summary>
    public class SitesStore
    {
        public static SitesStore I = new SitesStore();
        static readonly object SyncRoot = new object();
        public static string LastOpenWarning = "";
        public const int TitleMax = 20;
        public const int DescMax = 60;
        public const int GroupNameMax = 5;
        public const int MaxFaviconBytes = 1024 * 1024;
        public List<SiteCategory> Categories = new List<SiteCategory>();
        public List<SiteItem> Sites = new List<SiteItem>();
        public bool OnlineFetch = false;
        public string LoadError = "";
        /// <summary>读档失败且没有可用备份时为 true：本次会话绝不覆盖磁盘上的原文件。</summary>
        public bool SaveLocked;
        public string RecoveryNotice = "";

        public static string DataDir()
        {
            try { return Path.GetDirectoryName(Store.ResolveDataPath()); }
            catch { return Store.ExeDir(); }
        }
        public static string DataPath() { return Path.Combine(DataDir(), "QuickSnip.sites.json"); }
        public static string FaviconDir()
        {
            string d = Path.Combine(DataDir(), "QuickSnip.sites.favicons");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }

        public static SitesStore LoadStore()
        {
            string p = DataPath();
            if (!File.Exists(p))
            {
                SitesStore def = new SitesStore();
                def.EnsureDefaults(true);
                return def;
            }
            try { return LoadStoreFromFile(p); }
            catch (Exception ex)
            {
                try { File.Copy(p, p + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
                string from = "";
                SitesStore recovered = TryRecoverFile(p, out from);
                if (recovered != null)
                {
                    recovered.RecoveryNotice = "网址数据读取失败，已自动从备份恢复：" + Path.GetFileName(from);
                    if (!WriteRecoveredFile(p, recovered.ToJson()))
                    {
                        recovered.SaveLocked = true;
                        recovered.RecoveryNotice = "网址数据已从备份读取，但主文件暂时无法写入；本次运行不会自动保存。";
                    }
                    return recovered;
                }
                SitesStore s = new SitesStore();
                s.LoadError = ex.Message;
                s.SaveLocked = true;
                s.EnsureDefaults(true);
                return s;
            }
        }

        static SitesStore TryRecoverFile(string path, out string from)
        {
            from = "";
            List<string> files = new List<string>();
            string[] fixedNames = { path + ".bak1", path + ".bak2", path + ".bak" };
            for (int i = 0; i < fixedNames.Length; i++) if (File.Exists(fixedNames[i])) files.Add(fixedNames[i]);
            try
            {
                string dir = Path.GetDirectoryName(path);
                string[] stamped = Directory.GetFiles(dir, Path.GetFileName(path) + ".bak-*");
                Array.Sort(stamped, StringComparer.OrdinalIgnoreCase);
                for (int i = stamped.Length - 1; i >= 0; i--)
                {
                    if (Path.GetFileName(stamped[i]).IndexOf(".broken-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    files.Add(stamped[i]);
                }
            }
            catch { }
            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    SitesStore st = LoadStoreFromFile(files[i]);
                    if (st != null) { from = files[i]; return st; }
                }
                catch { }
            }
            return null;
        }

        static bool WriteRecoveredFile(string path, string json)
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

        public static SitesStore LoadStoreFromFile(string file)
        {
            string txt = File.ReadAllText(file, Encoding.UTF8);
            return ParseStoreText(txt, true, true);
        }

        public static SitesStore LoadStoreFromText(string text)
        {
            return ParseStoreText(text, true, true);
        }

        static SitesStore ParseStoreText(string text, bool allowIcons, bool readOnline)
        {
            object root = Json.Parse(text);
            return ParseStoreObject(root, allowIcons, readOnline);
        }

        /// <summary>解析统一备份里的 sites 段：读取 faviconData 图标，忽略 onlineFetch 和备份里的图标文件名。</summary>
        public static SitesStore FromBackupText(string text)
        {
            return SanitizeBackupIcons(ParseStoreText(text, true, false));
        }

        internal static SitesStore FromBackupObject(object root)
        {
            return SanitizeBackupIcons(ParseStoreObject(root, true, false));
        }

        /// <summary>备份只信任内嵌的 faviconData：清掉可能夹带的 favicon 文件名，并校验图标 base64 是否合法。</summary>
        static SitesStore SanitizeBackupIcons(SitesStore s)
        {
            for (int i = 0; i < s.Sites.Count; i++)
            {
                SiteItem it = s.Sites[i];
                it.FaviconFile = "";
                it.FaviconData = ValidFaviconData(it.FaviconData);
            }
            return s;
        }

        static string ValidFaviconData(string data)
        {
            if (string.IsNullOrEmpty(data)) return "";
            try
            {
                byte[] bytes = Convert.FromBase64String(data);
                if (bytes.Length == 0 || bytes.Length > MaxFaviconBytes) return "";
            }
            catch { return ""; }
            return data;
        }

        static SitesStore ParseStoreObject(object root, bool allowIcons, bool readOnline)
        {
            SitesStore s = new SitesStore();
            Dictionary<string, object> o = root as Dictionary<string, object>;
            if (o == null) throw new FormatException("网址数据根节点不是 JSON 对象");
            object rawCats, rawSites;
            if (!o.TryGetValue("categories", out rawCats) || !(rawCats is List<object>) ||
                !o.TryGetValue("sites", out rawSites) || !(rawSites is List<object>))
                throw new FormatException("网址数据缺少 categories / sites 数组");
            s.OnlineFetch = readOnline ? Json.Bool(o, "onlineFetch", false) : false;
            List<object> cats = (List<object>)rawCats;
            for (int i = 0; i < cats.Count; i++)
            {
                SiteCategory c = ReadCategory(cats[i]);
                if (c != null) s.Categories.Add(c);
            }
            List<object> list = (List<object>)rawSites;
            for (int i = 0; i < list.Count; i++)
            {
                Dictionary<string, object> d = Json.Obj(list[i]);
                if (d.Count == 0) continue;
                SiteItem it = new SiteItem();
                it.Id = Json.Str(d, "id", Guid.NewGuid().ToString("N"));
                it.Title = FitTitle(Json.Str(d, "title", ""));
                it.Url = Json.Str(d, "url", "");
                it.Description = FitDesc(Json.Str(d, "description", ""));
                it.CategoryId = Json.Str(d, "categoryId", "fav");
                it.SubCategoryId = Json.Str(d, "subCategoryId", "");
                it.OpenMode = Json.Int(d, "openMode", 0);
                it.Created = Json.Date(d, "created", DateTime.Now);
                it.LastOpened = Json.Date(d, "lastOpened", DateTime.MinValue);
                it.UseCount = Json.Int(d, "useCount", 0);
                it.SortOrder = Json.Int(d, "sortOrder", i);
                if (allowIcons)
                {
                    it.FaviconFile = Json.Str(d, "favicon", "");
                    it.FaviconData = Json.Str(d, "faviconData", "");
                }
                if (it.Url.Length > 0) s.Sites.Add(it);
            }
            // 备份里可能只有收藏箱或根本没有默认分类：不要凭空补回用户已删除的“个人/工作”
            s.EnsureDefaults(false);
            return s;
        }

        static SiteCategory ReadCategory(object raw)
        {
            // Json.Obj 对非对象元素会返回空字典；不校验类型的话坏文件里的数字/字符串会变成
            // 一个没有名字的空分类显示在分类栏和分类管理里，这里直接跳过无效分类节点
            Dictionary<string, object> o = raw as Dictionary<string, object>;
            if (o == null || o.Count == 0) return null;
            SiteCategory c = new SiteCategory();
            c.Id = Json.Str(o, "id", Guid.NewGuid().ToString("N"));
            c.Name = FitGroupName(Json.Str(o, "name", ""));
            c.IsFavorite = Json.Bool(o, "favorite", false);
            if (c.Name.Length == 0 && !c.IsFavorite) return null;
            List<object> ch = Json.Arr(o, "children");
            for (int i = 0; i < ch.Count; i++)
            {
                SiteCategory cc = ReadCategory(ch[i]);
                if (cc != null) c.Children.Add(cc);
            }
            return c;
        }

        static void WriteCategory(JsonWriter w, SiteCategory c)
        {
            w.BeginObject(null);
            w.Str("id", c.Id); w.Str("name", FitGroupName(c.Name)); w.Bool("favorite", c.IsFavorite);
            w.BeginArray("children");
            for (int i = 0; i < c.Children.Count; i++) WriteCategory(w, c.Children[i]);
            w.EndArray();
            w.EndObject();
        }

        /// <summary>seedDefaults 只在首次创建空库时传 true；已有数据不能自动补回被用户删掉的默认分类。</summary>
        public void EnsureDefaults(bool seedDefaults)
        {
            if (Categories == null) Categories = new List<SiteCategory>();
            if (Sites == null) Sites = new List<SiteItem>();
            SiteCategory fav = null;
            // 先认已有 Id=="fav" 的分类，避免先遇到另一个 IsFavorite 分类时把它的 Id 改成 fav，
            // 和原本的 fav 分类撞成两个同 Id 分类；只有完全找不到 fav 时才把收藏分类扶正。
            for (int i = 0; i < Categories.Count; i++)
                if (Categories[i].Id == "fav") { fav = Categories[i]; break; }
            if (fav == null)
            {
                for (int i = 0; i < Categories.Count; i++)
                    if (Categories[i].IsFavorite) { fav = Categories[i]; break; }
            }
            if (fav == null)
            {
                fav = new SiteCategory { Id = "fav", Name = "收藏箱", IsFavorite = true };
                Categories.Insert(0, fav);
            }
            fav.Id = "fav";
            fav.IsFavorite = true;
            if (string.IsNullOrEmpty(fav.Name)) fav.Name = "收藏箱";
            // 只保留一个收藏箱标记
            for (int i = 0; i < Categories.Count; i++)
                if (Categories[i] != fav && Categories[i].IsFavorite) Categories[i].IsFavorite = false;
            if (seedDefaults && Categories.Count == 1)
            {
                Categories.Add(new SiteCategory { Id = Guid.NewGuid().ToString("N"), Name = "个人" });
                Categories.Add(new SiteCategory { Id = Guid.NewGuid().ToString("N"), Name = "工作" });
            }
            for (int i = 0; i < Sites.Count; i++)
            {
                SiteItem it = Sites[i];
                if (FindCategory(it.CategoryId) == null) { it.CategoryId = "fav"; it.SubCategoryId = ""; }
                else if (!string.IsNullOrEmpty(it.SubCategoryId))
                {
                    SiteCategory root = FindCategory(it.CategoryId);
                    if (FindChild(root, it.SubCategoryId) == null) it.SubCategoryId = "";
                }
            }
        }

        public void EnsureDefaults() { EnsureDefaults(false); }

        public SiteCategory FindCategory(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < Categories.Count; i++) if (Categories[i].Id == id) return Categories[i];
            return null;
        }
        public static SiteCategory FindChild(SiteCategory c, string id)
        {
            if (c == null || c.Children == null || string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < c.Children.Count; i++) if (c.Children[i].Id == id) return c.Children[i];
            return null;
        }
        public static string CategoryName(string id)
        {
            if (id == "fav") return "收藏箱";
            SiteCategory c = I.FindCategory(id);
            return c == null ? "收藏箱" : c.Name;
        }
        public static string SubName(string catId, string subId)
        {
            SiteCategory c = I.FindCategory(catId);
            SiteCategory s = FindChild(c, subId);
            return s == null ? "" : s.Name;
        }
        public int CountSites(string catId, string subId)
        {
            int n = 0;
            for (int i = 0; i < Sites.Count; i++)
            {
                SiteItem s = Sites[i];
                if (s.CategoryId != catId) continue;
                if (!string.IsNullOrEmpty(subId) && s.SubCategoryId != subId) continue;
                n++;
            }
            return n;
        }
        public int CountCategory(SiteCategory c)
        {
            if (c == null) return 0;
            int n = 0;
            for (int i = 0; i < Sites.Count; i++) if (Sites[i].CategoryId == c.Id) n++;
            return n;
        }

        public string ToJson()
        {
            return ToJson(false);
        }

        public string ToJsonForBackup()
        {
            return ToJson(true);
        }

        /// <summary>统一备份用的站点数据：含 faviconData 图标（base64），不含 onlineFetch 和图标文件名。单行紧凑 JSON。</summary>
        public string ToBackupJson()
        {
            JsonWriter w = new JsonWriter(true);
            w.BeginObject(null);
            WriteBackupBody(w);
            w.EndObject();
            return w.ToString();
        }

        /// <summary>导出图标 base64：优先读当前 favicon 文件，文件缺失/为空/超限/读失败时退回内存里的 FaviconData。</summary>
        static string ExportFaviconData(SiteItem s)
        {
            if (s == null) return "";
            try
            {
                string fp = SiteFaviconPath(s);
                if (fp.Length > 0)
                {
                    FileInfo fi = new FileInfo(fp);
                    if (fi.Length > 0 && fi.Length <= MaxFaviconBytes)
                        return Convert.ToBase64String(File.ReadAllBytes(fp));
                }
            }
            catch { }
            return ValidFaviconData(s.FaviconData);
        }

        internal void WriteBackupBody(JsonWriter w)
        {
            lock (SyncRoot)
            {
                w.BeginArray("categories");
                for (int i = 0; i < Categories.Count; i++) WriteCategory(w, Categories[i]);
                w.EndArray();
                w.BeginArray("sites");
                for (int i = 0; i < Sites.Count; i++)
                {
                    SiteItem s = Sites[i];
                    w.BeginObject(null);
                    w.Str("id", s.Id); w.Str("title", s.Title); w.Str("url", s.Url);
                    w.Str("description", s.Description); w.Str("categoryId", s.CategoryId);
                    w.Str("subCategoryId", s.SubCategoryId); w.Int("openMode", s.OpenMode);
                    w.Date("created", s.Created); w.Date("lastOpened", s.LastOpened);
                    w.Int("useCount", s.UseCount); w.Int("sortOrder", s.SortOrder);
                    // 图标按当前站点的图标文件内嵌为 base64；文件不可用时退回内存里的备份图标数据
                    string iconData = ExportFaviconData(s);
                    if (iconData.Length > 0) w.Str("faviconData", iconData);
                    w.EndObject();
                }
                w.EndArray();
            }
        }

        string ToJson(bool includeIcons)
        {
            lock (SyncRoot)
            {
                JsonWriter w = new JsonWriter();
                w.BeginObject(null);
                w.Int("version", 1);
                w.Bool("onlineFetch", OnlineFetch);
                w.BeginArray("categories");
                for (int i = 0; i < Categories.Count; i++) WriteCategory(w, Categories[i]);
                w.EndArray();
                w.BeginArray("sites");
                for (int i = 0; i < Sites.Count; i++)
                {
                    SiteItem s = Sites[i];
                    w.BeginObject(null);
                    w.Str("id", s.Id); w.Str("title", s.Title); w.Str("url", s.Url);
                    w.Str("description", s.Description); w.Str("categoryId", s.CategoryId);
                    w.Str("subCategoryId", s.SubCategoryId); w.Int("openMode", s.OpenMode);
                    w.Date("created", s.Created); w.Date("lastOpened", s.LastOpened);
                    w.Int("useCount", s.UseCount); w.Int("sortOrder", s.SortOrder);
                    w.Str("favicon", s.FaviconFile);
                    if (includeIcons)
                    {
                        string data = ExportFaviconData(s);
                        if (!string.IsNullOrEmpty(data)) w.Str("faviconData", data);
                    }
                    w.EndObject();
                }
                w.EndArray();
                w.EndObject();
                return w.ToString();
            }
        }
        public bool Save()
        {
            if (SaveLocked) { Log.W("sites save skipped (load failed)"); return false; }
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                lock (SyncRoot)
                {
                    for (int i = 0; i < Sites.Count; i++) { Sites[i].Title = FitTitle(Sites[i].Title); Sites[i].Description = FitDesc(Sites[i].Description); }
                    for (int i = 0; i < Categories.Count; i++) { Categories[i].Name = FitGroupName(Categories[i].Name); for (int j = 0; j < Categories[i].Children.Count; j++) Categories[i].Children[j].Name = FitGroupName(Categories[i].Children[j].Name); }
                    string p = DataPath();
                    string tmp = p + ".tmp";
                    File.WriteAllText(tmp, ToJson(), new UTF8Encoding(false));
                    if (File.Exists(p))
                    {
                        try
                        {
                            string b1 = p + ".bak1", b2 = p + ".bak2", old = p + ".bak";
                            if (!File.Exists(b1) && File.Exists(old)) File.Move(old, b1);
                            if (File.Exists(b1))
                            {
                                if (File.Exists(b2)) File.Delete(b2);
                                File.Move(b1, b2);
                            }
                            File.Copy(p, b1, true);
                        }
                        catch { }
                        try { File.Replace(tmp, p, null); }
                        catch { File.Copy(tmp, p, true); try { File.Delete(tmp); } catch { } }
                    }
                    else File.Move(tmp, p);
                    if (sw.ElapsedMilliseconds >= 50) Log.W("sites save slow: " + sw.ElapsedMilliseconds + "ms sites=" + Sites.Count);
                    LoadError = "";
                    return true;
                }
            }
            catch (Exception ex) { Log.W("sites save failed (" + sw.ElapsedMilliseconds + "ms): " + ex.Message); return false; }
        }

        /// <summary>
        /// 用户明确执行“恢复备份 / 导入备份”后调用：允许解除加载失败锁定，并把保存结果返回界面。
        /// 自动保存仍走 Save()，不会覆盖损坏且未能自动恢复的原文件。
        /// </summary>
        public bool SaveExplicit()
        {
            bool wasLocked = SaveLocked;
            SaveLocked = false;
            bool ok = Save();
            if (!ok) SaveLocked = wasLocked;
            else { LoadError = ""; RecoveryNotice = ""; }
            return ok;
        }

        public static string NormalizeUrl(string url)
        {
            url = (url ?? "").Trim();
            if (url.Length == 0) return "";
            if (!Regex.IsMatch(url, "^[a-zA-Z][a-zA-Z0-9+.-]*://")) url = "https://" + url;
            if (!Regex.IsMatch(url, "^https?://", RegexOptions.IgnoreCase)) return "";
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return "";
            if (u.Scheme != "http" && u.Scheme != "https") return "";
            if (string.IsNullOrEmpty(u.Host)) return "";
            return url;
        }
        public static string HostOf(string url)
        {
            try { return new Uri(NormalizeUrl(url)).Host; } catch { return ""; }
        }
        public static string TitleOf(string url, string title)
        {
            if (!string.IsNullOrEmpty(title)) return title;
            string h = HostOf(url);
            return h.Length == 0 ? "网址" : h;
        }

        public static string FitTitle(string v)
        {
            v = (v ?? "").Trim();
            return v.Length > TitleMax ? TextUtil.Cut(v, TitleMax) : v;
        }

        /// <summary>添加网址时用域名自动生成标题：按 UTF-16 上限截断，但绝不把 emoji 代理对切成半截。</summary>
        public static string AutoTitleFromHost(string host)
        {
            host = host ?? "";
            return host.Length > TitleMax ? TextUtil.Cut(host, TitleMax) : host;
        }
        public static string FitDesc(string v)
        {
            v = (v ?? "").Trim();
            return v.Length > DescMax ? TextUtil.Cut(v, DescMax) : v;
        }
        public static string FitGroupName(string v)
        {
            v = (v ?? "").Trim();
            return v.Length > GroupNameMax ? TextUtil.Cut(v, GroupNameMax) : v;
        }
        public List<SiteItem> Search(string query)
        {
            string[] terms = Store.SplitSearchTerms(query);
            List<SiteItem> list = new List<SiteItem>(Sites.Count);
            if (terms.Length == 0)
            {
                list.AddRange(Sites);
                list.Sort(delegate(SiteItem a, SiteItem b)
                {
                    int so = a.SortOrder.CompareTo(b.SortOrder);
                    if (so != 0) return so;
                    int cmp = b.LastOpened.CompareTo(a.LastOpened);
                    if (cmp != 0) return cmp;
                    return b.Created.CompareTo(a.Created);
                });
                return list;
            }
            Dictionary<SiteItem, int> scores = new Dictionary<SiteItem, int>();
            for (int i = 0; i < Sites.Count; i++)
            {
                SiteItem s = Sites[i];
                int score = 0;
                bool all = true;
                for (int k = 0; k < terms.Length; k++)
                {
                    int one = Score(s, terms[k]);
                    if (one <= 0) { all = false; break; }
                    score += one;
                }
                if (!all) continue;
                list.Add(s); scores[s] = score;
            }
            list.Sort(delegate(SiteItem a, SiteItem b)
            {
                int sa, sb;
                scores.TryGetValue(a, out sa); scores.TryGetValue(b, out sb);
                if (sa != sb) return sb.CompareTo(sa);
                int cm = b.LastOpened.CompareTo(a.LastOpened);
                if (cm != 0) return cm;
                return b.Created.CompareTo(a.Created);
            });
            return list;
        }
        static bool Contains(string s, string q) { return (s ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }
        static int Score(SiteItem s, string q)
        {
            int score = 0;
            if (Contains(s.Title, q)) score += 4;
            if (Contains(s.Url, q)) score += 2;
            if (Contains(s.Description, q)) score += 1;
            return score;
        }

        public static string OpenModeName(int mode)
        {
            switch (mode)
            {
                case 1: return "系统浏览器";
                case 2: return "Chrome";
                case 3: return "Chrome（无痕）";
                case 4: return "Edge";
                case 5: return "Edge（无痕）";
                case 6: return "360 极速";
                case 7: return "360 极速（无痕）";
                case 8: return "360 安全浏览器";
                default: return "默认设置";
            }
        }
        public static List<OpenModeOption> AvailableOpenModes()
        {
            List<OpenModeOption> list = new List<OpenModeOption>();
            list.Add(new OpenModeOption(0, "默认设置"));
            list.Add(new OpenModeOption(1, "系统浏览器"));
            if (FindBrowser("chrome").Length > 0)
            {
                list.Add(new OpenModeOption(2, OpenModeName(2)));
                list.Add(new OpenModeOption(3, OpenModeName(3)));
            }
            if (FindBrowser("edge").Length > 0)
            {
                list.Add(new OpenModeOption(4, OpenModeName(4)));
                list.Add(new OpenModeOption(5, OpenModeName(5)));
            }
            if (FindBrowser("360chrome").Length > 0)
            {
                list.Add(new OpenModeOption(6, OpenModeName(6)));
                list.Add(new OpenModeOption(7, OpenModeName(7)));
            }
            if (FindBrowser("360se").Length > 0) list.Add(new OpenModeOption(8, OpenModeName(8)));
            return list;
        }

        static string FindBrowser(string name)
        {
            string[] rels;
            if (name == "chrome") rels = new string[] { @"Google\Chrome\Application\chrome.exe", @"Google\Chrome Beta\Application\chrome.exe" };
            else if (name == "edge") rels = new string[] { @"Microsoft\Edge\Application\msedge.exe" };
            else if (name == "360chrome") rels = new string[] { @"360Chrome\Chrome\Application\360chrome.exe", @"360ChromeX\Chrome\Application\360chrome.exe", @"360\360Chrome\Chrome\Application\360chrome.exe", @"360\360ChromeX\Chrome\Application\360chrome.exe" };
            else rels = new string[] { @"360se6\Application\360se.exe", @"360se\Application\360se.exe", @"360\360se6\Application\360se.exe", @"360\360se\Application\360se.exe" };
            string[] apps;
            if (name == "360chrome") apps = new string[] { "360chrome.exe", "360chromeX.exe" };
            else if (name == "360se") apps = new string[] { "360se.exe" };
            else if (name == "edge") apps = new string[] { "msedge.exe" };
            else apps = new string[] { name + ".exe" };
            string[] regRoots = new string[] { @"Software\Microsoft\Windows\CurrentVersion\App Paths\", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\" };
            try
            {
                for (int r = 0; r < regRoots.Length; r++)
                {
                    for (int a = 0; a < apps.Length; a++)
                    {
                        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(regRoots[r] + apps[a]))
                        {
                            if (k != null) { string v = Convert.ToString(k.GetValue("")); if (!string.IsNullOrEmpty(v) && File.Exists(v)) return v; }
                        }
                        using (RegistryKey k = Registry.LocalMachine.OpenSubKey(regRoots[r] + apps[a]))
                        {
                            if (k != null) { string v = Convert.ToString(k.GetValue("")); if (!string.IsNullOrEmpty(v) && File.Exists(v)) return v; }
                        }
                    }
                }
            }
            catch { }
            string[] roots = new string[] {
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };
            for (int r = 0; r < roots.Length; r++)
            {
                if (string.IsNullOrEmpty(roots[r])) continue;
                for (int i = 0; i < rels.Length; i++)
                {
                    string p = Path.Combine(roots[r], rels[i]);
                    if (File.Exists(p)) return p;
                }
            }
            return "";
        }

        public static bool OpenSite(SiteItem s)
        {
            LastOpenWarning = "";
            if (s == null) return false;
            string url = NormalizeUrl(s.Url);
            if (url.Length == 0) return false;
            try
            {
                string exe = "";
                string args = "";
                int mode = s.OpenMode;
                if (mode == 2 || mode == 3) { exe = FindBrowser("chrome"); args = mode == 3 ? "--incognito " : ""; }
                else if (mode == 4 || mode == 5) { exe = FindBrowser("edge"); args = mode == 5 ? "--incognito " : ""; }
                else if (mode == 6 || mode == 7) { exe = FindBrowser("360chrome"); args = mode == 7 ? "--incognito " : ""; }
                else if (mode == 8) { exe = FindBrowser("360se"); args = ""; }
                if (mode >= 2 && exe.Length == 0)
                    LastOpenWarning = "未检测到 " + OpenModeName(mode) + "，已改用系统默认浏览器打开。";
                bool started = false;
                if (exe.Length > 0)
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(exe, args + "\"" + url.Replace("\"", "%22") + "\"");
                        psi.UseShellExecute = false;
                        Process.Start(psi);
                        started = true;
                    }
                    catch (Exception tex)
                    {
                        LastOpenWarning = "打开指定浏览器失败，已改用系统默认浏览器：" + tex.Message;
                        started = false;
                    }
                }
                if (!started)
                {
                    ProcessStartInfo psi = new ProcessStartInfo(url);
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                s.UseCount++;
                s.LastOpened = DateTime.Now;
                I.Save();
                if (Achievements.I != null) Achievements.I.Bump("sites", s.Id + "|" + url);
                return true;
            }
            catch (Exception ex) { Log.W("open site failed: " + ex.Message); return false; }
        }

        public static string SiteFaviconPath(SiteItem s)
        {
            if (s == null || string.IsNullOrEmpty(s.FaviconFile)) return "";
            string p = Path.Combine(FaviconDir(), Path.GetFileName(s.FaviconFile));
            return File.Exists(p) ? p : "";
        }
        public static void DeleteFavicon(SiteItem s)
        {
            if (s == null) return;
            DeleteFaviconFile(s.FaviconFile);
        }
        /// <summary>按文件名删除 favicon 目录下的图标文件（只取文件名，防止路径穿越）。</summary>
        public static void DeleteFaviconFile(string file)
        {
            try
            {
                if (string.IsNullOrEmpty(file)) return;
                string p = Path.Combine(FaviconDir(), Path.GetFileName(file));
                if (File.Exists(p)) File.Delete(p);
            }
            catch { }
        }
        public static string BackupCurrentData()
        {
            try
            {
                string p = DataPath();
                if (!File.Exists(p)) return "";
                string bak = p + ".restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.WriteAllText(bak, I.ToJsonForBackup(), new UTF8Encoding(false));
                return bak;
            }
            catch { return ""; }
        }
        public static SiteItem CloneSite(SiteItem s)
        {
            if (s == null) return null;
            SiteItem c = new SiteItem();
            c.Id = Guid.NewGuid().ToString("N");
            c.Title = s.Title; c.Url = s.Url; c.Description = s.Description;
            c.CategoryId = s.CategoryId; c.SubCategoryId = s.SubCategoryId;
            c.OpenMode = s.OpenMode; c.Created = s.Created; c.LastOpened = s.LastOpened;
            c.UseCount = s.UseCount; c.SortOrder = s.SortOrder;
            c.FaviconFile = "";
            c.FaviconData = s.FaviconData;
            // 不能沿用原站点的 FaviconFile：删除克隆出的站点会按文件名删图标，把原站点文件一起删掉。
            // 有备份图标数据时由调用方 MaterializeFavicon 写到新 Id；没有数据但本地有图标文件时复制一份新文件。
            if (string.IsNullOrEmpty(c.FaviconData))
            {
                string srcPath = SiteFaviconPath(s);
                if (srcPath.Length > 0)
                {
                    try
                    {
                        string file = Path.GetFileName(c.Id) + ".png";
                        string p = Path.Combine(FaviconDir(), file);
                        string tmp = p + ".tmp";
                        File.WriteAllBytes(tmp, File.ReadAllBytes(srcPath));
                        try { if (File.Exists(p)) File.Delete(p); } catch { }
                        File.Move(tmp, p);
                        c.FaviconFile = file;
                    }
                    catch { c.FaviconFile = ""; }
                }
            }
            return c;
        }

        public static string MaterializeFavicon(SiteItem s)
        {
            if (s == null || string.IsNullOrEmpty(s.FaviconData)) return "";
            try
            {
                byte[] bytes = Convert.FromBase64String(s.FaviconData);
                if (bytes.Length == 0 || bytes.Length > MaxFaviconBytes) return "";
                string baseId = Path.GetFileName((s.Id ?? "").Trim());
                if (baseId.Length == 0 || baseId == "." || baseId == ".." || baseId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "";
                string file = baseId + ".png";
                string p = Path.Combine(FaviconDir(), file);
                string tmp = p + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                try { if (File.Exists(p)) File.Delete(p); } catch { }
                File.Move(tmp, p);
                s.FaviconFile = file;
                s.FaviconData = "";
                return file;
            }
            catch { return ""; }
        }

        // ---------- 后台抓取标题与 favicon ----------
        /// <summary>添加/编辑网址对话框里的手动“获取标题和图标”：按当前 URL 联网读取一次，不写入全局设置。</summary>
        static string TagAttr(string tag, string name)
        {
            try
            {
                Match m = Regex.Match(tag ?? "", @"\b" + Regex.Escape(name) + @"\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
                if (!m.Success) return "";
                string v = m.Groups[1].Success ? m.Groups[1].Value : (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value);
                return WebUtility.HtmlDecode(v.Trim());
            }
            catch { return ""; }
        }

        static string CleanMetaText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = Regex.Replace(s, "<[^>]*>", " ");
            t = WebUtility.HtmlDecode(t);
            t = Regex.Replace(t, @"\s+", " ").Trim();
            return t;
        }

        static string MetaContent(string html, string[] names)
        {
            for (int ni = 0; ni < names.Length; ni++)
            {
                foreach (Match m in Regex.Matches(html ?? "", @"<meta\b[^>]*>", RegexOptions.IgnoreCase))
                {
                    string kind = (TagAttr(m.Value, "name") + " " + TagAttr(m.Value, "property")).ToLowerInvariant();
                    string key = names[ni].ToLowerInvariant();
                    if (kind.Length == 0) continue;
                    // name/property 是空格分隔的独立属性值，必须整词相等；子串匹配会把 descriptionX 误当成 description
                    bool hit = false;
                    string[] kinds = kind.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int ki = 0; ki < kinds.Length; ki++) if (kinds[ki] == key) { hit = true; break; }
                    if (!hit) continue;
                    string content = TagAttr(m.Value, "content");
                    if (content.Length > 0) return CleanMetaText(content);
                }
            }
            return "";
        }

        static string ExtractTitle(string html)
        {
            Match mt = Regex.Match(html ?? "", "<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (mt.Success)
            {
                string t = CleanMetaText(mt.Groups[1].Value);
                if (t.Length > 0) return t;
            }
            return MetaContent(html, new string[] { "og:title", "twitter:title" });
        }

        static string ExtractDescription(string html)
        {
            return MetaContent(html, new string[] { "description", "og:description", "twitter:description" });
        }

        sealed class IconCandidate
        {
            public string Url;
            public int Score;
            public int Order;
        }

        /// <summary>提取网页里可用的图标地址，按优先级从高到低排好（同分保持页面出现顺序）。</summary>
        static List<string> ExtractIconUrls(string html, string pageUrl)
        {
            List<IconCandidate> cands = new List<IconCandidate>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Uri baseUri = new Uri(pageUrl);
                int order = 0;
                foreach (Match m in Regex.Matches(html ?? "", @"<link\b[^>]*>", RegexOptions.IgnoreCase))
                {
                    string rel = TagAttr(m.Value, "rel").ToLowerInvariant();
                    // rel 是空格分隔的 token 列表：mask-icon（Safari 固定色蒙版，常是 SVG）
                    // 虽然含 "icon" 子串，但 GDI+ 解不了 SVG，也不能抢在真 favicon 前面。
                    bool hasIcon = false, isApple = false, isShortcut = false;
                    string[] relTokens = rel.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int ti = 0; ti < relTokens.Length; ti++)
                    {
                        string tok = relTokens[ti];
                        if (tok == "icon") hasIcon = true;
                        else if (tok == "apple-touch-icon" || tok == "apple-touch-icon-precomposed") { hasIcon = true; isApple = true; }
                        else if (tok == "shortcut") isShortcut = true;
                    }
                    if (!hasIcon) continue;
                    string href = TagAttr(m.Value, "href");
                    if (href.Length == 0) continue;
                    string abs = "";
                    try { abs = new Uri(baseUri, href).ToString(); } catch { continue; }
                    if (abs.Length == 0 || !seen.Add(abs)) continue;
                    int score = 10;
                    if (isApple) score = 30;
                    else if (isShortcut) score = 20;
                    string sizes = TagAttr(m.Value, "sizes");
                    if (sizes.IndexOf("180", StringComparison.Ordinal) >= 0) score += 8;
                    else if (sizes.IndexOf("64", StringComparison.Ordinal) >= 0) score += 6;
                    else if (sizes.IndexOf("48", StringComparison.Ordinal) >= 0) score += 4;
                    else if (sizes.IndexOf("32", StringComparison.Ordinal) >= 0) score += 2;
                    IconCandidate c = new IconCandidate();
                    c.Url = abs; c.Score = score; c.Order = order++;
                    cands.Add(c);
                }
            }
            catch { }
            cands.Sort(delegate(IconCandidate a, IconCandidate b)
            {
                int k = b.Score.CompareTo(a.Score);
                return k != 0 ? k : a.Order.CompareTo(b.Order);
            });
            List<string> urls = new List<string>();
            for (int i = 0; i < cands.Count; i++) urls.Add(cands[i].Url);
            return urls;
        }

        static string ExtractIconUrl(string html, string pageUrl)
        {
            List<string> urls = ExtractIconUrls(html, pageUrl);
            if (urls.Count > 0) return urls[0];
            try { return new Uri(pageUrl).GetLeftPart(UriPartial.Authority) + "/favicon.ico"; }
            catch { return ""; }
        }

        static bool IsImageBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return false;
            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image im = Image.FromStream(ms)) return im.Width > 0 && im.Height > 0;
            }
            catch { return false; }
        }

        static byte[] FetchBytes(string url, int maxBytes, int timeoutMs, string referer)
        {
            if (string.IsNullOrEmpty(url)) return null;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                if (req == null) return null;
                req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
                req.Accept = "*/*";
                req.AllowAutoRedirect = true;
                if (!string.IsNullOrEmpty(referer)) { try { req.Referer = referer; } catch { } }
                try { req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; } catch { }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                {
                    MemoryStream ms = new MemoryStream();
                    byte[] buf = new byte[8192]; int n, total = 0;
                    while (total < maxBytes && (n = st.Read(buf, 0, Math.Min(buf.Length, maxBytes - total))) > 0)
                    { ms.Write(buf, 0, n); total += n; }
                    return ms.ToArray();
                }
            }
            catch { return null; }
        }

        static string FetchHtml(string url, out string finalUrl)
        {
            finalUrl = url;
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                if (req == null) return "";
                req.Timeout = 8000; req.ReadWriteTimeout = 8000;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
                req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
                req.Headers[HttpRequestHeader.AcceptLanguage] = "zh-CN,zh;q=0.9,en;q=0.8";
                req.AllowAutoRedirect = true;
                try { req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; } catch { }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                {
                    if (resp.ResponseUri != null) finalUrl = resp.ResponseUri.AbsoluteUri;
                    MemoryStream ms = new MemoryStream();
                    byte[] buf = new byte[8192]; int n, total = 0;
                    while (total < 500000 && (n = st.Read(buf, 0, Math.Min(buf.Length, 500000 - total))) > 0)
                    { ms.Write(buf, 0, n); total += n; }
                    return DecodeHtml(ms.ToArray(), resp.ContentType);
                }
            }
            catch { return ""; }
        }

        static void FetchMetadata(string url, out string title, out string desc, out byte[] iconBytes)
        {
            title = ""; desc = ""; iconBytes = null;
            try
            {
                string finalUrl = url;
                string html = FetchHtml(url, out finalUrl);
                if (string.IsNullOrEmpty(html)) return;
                title = ExtractTitle(html);
                desc = ExtractDescription(html);
                // 按优先级逐个尝试候选：排在前面的可能是 SVG（GDI+ 解不了）或 404，
                // 以前只看最高分那一个，它失败后只回退根目录 /favicon.ico，页面里其它可用图标就浪费了。
                List<string> iconUrls = ExtractIconUrls(html, finalUrl);
                List<string> tried = new List<string>();
                int limit = Math.Min(iconUrls.Count, 4);
                for (int i = 0; i < limit; i++)
                {
                    string candidate = iconUrls[i];
                    tried.Add(candidate);
                    byte[] b = FetchBytes(candidate, 300000, 5000, finalUrl);
                    if (IsImageBytes(b)) { iconBytes = b; break; }
                }
                if (iconBytes == null)
                {
                    try
                    {
                        string fallback = new Uri(finalUrl).GetLeftPart(UriPartial.Authority) + "/favicon.ico";
                        bool alreadyTried = false;
                        for (int i = 0; i < tried.Count; i++)
                            if (string.Equals(tried[i], fallback, StringComparison.OrdinalIgnoreCase)) { alreadyTried = true; break; }
                        if (!alreadyTried)
                        {
                            byte[] b = FetchBytes(fallback, 300000, 4000, finalUrl);
                            if (IsImageBytes(b)) iconBytes = b;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>删除不再被任何站点引用的 favicon 文件和抓取中残留的临时文件。</summary>
        public static int CleanupUnusedFavicons()
        {
            long freed;
            return CleanupUnusedFavicons(out freed);
        }

        /// <summary>同上，并返回实际释放的字节数，供「清理旧文件」统计已删除文件数与释放空间。</summary>
        public static int CleanupUnusedFavicons(out long freedBytes)
        {
            int n = 0;
            long bytes = 0;
            try
            {
                SitesStore self = I;
                if (self != null && !self.SaveLocked && string.IsNullOrEmpty(self.LoadError))
                {
                    string dir = FaviconDir();
                    if (Directory.Exists(dir))
                    {
                        HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        bool canClean = false;
                        lock (SyncRoot)
                        {
                            if (self.Sites != null)
                            {
                                canClean = true;
                                for (int i = 0; i < self.Sites.Count; i++)
                                {
                                    string f = self.Sites[i].FaviconFile;
                                    if (!string.IsNullOrEmpty(f)) keep.Add(Path.GetFileName(f));
                                }
                            }
                        }
                        if (canClean)
                        {
                            foreach (string file in Directory.GetFiles(dir))
                            {
                                string name = Path.GetFileName(file);
                                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || !keep.Contains(name))
                                {
                                    long len = 0;
                                    try { len = new FileInfo(file).Length; } catch { }
                                    try { File.Delete(file); n++; bytes += len; } catch { }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            freedBytes = bytes;
            return n;
        }

        public static void FetchPreviewAsync(string url, Action<string, string, byte[]> done)
        {
            url = NormalizeUrl(url);
            if (url.Length == 0) { if (done != null) done("", "", null); return; }
            Thread t = new Thread(delegate()
            {
                string title = "", desc = ""; byte[] iconBytes = null;
                try { FetchMetadata(url, out title, out desc, out iconBytes); }
                catch { }
                if (done != null) done(title, desc, iconBytes);
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>把对话框里手动获取到的图标保存成 64x64 PNG，返回文件名。</summary>
        public static string SaveFaviconBytes(SiteItem s, byte[] iconBytes)
        {
            if (s == null || iconBytes == null || iconBytes.Length == 0) return "";
            try
            {
                using (MemoryStream ms = new MemoryStream(iconBytes))
                using (Image img = Image.FromStream(ms))
                using (Bitmap bmp = new Bitmap(64, 64))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    float scale = Math.Min(64f / img.Width, 64f / img.Height);
                    int w = Math.Max(1, (int)(img.Width * scale)), h = Math.Max(1, (int)(img.Height * scale));
                    g.DrawImage(img, (64 - w) / 2, (64 - h) / 2, w, h);
                    // 只取文件名部分，避免导入备份里带路径分隔符的 id 把图标写到 favicon 目录外
                    string baseId = Path.GetFileName(s.Id ?? "").Trim();
                    if (baseId.Length == 0 || baseId == "." || baseId == "..") return "";
                    string file = baseId + ".png";
                    string p = Path.Combine(FaviconDir(), file);
                    string tmp = p + ".tmp";
                    bmp.Save(tmp, System.Drawing.Imaging.ImageFormat.Png);
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                    File.Move(tmp, p);
                    s.FaviconFile = file;
                    return file;
                }
            }
            catch { return ""; }
        }

        // ---------- 后台抓取标题与 favicon ----------
        static string DecodeHtml(byte[] bytes, string contentType)
        {
            Encoding enc = Encoding.UTF8;
            try
            {
                string ct = contentType ?? "";
                Match cm = Regex.Match(ct, "charset\\s*=\\s*[\"']?([\\w-]+)", RegexOptions.IgnoreCase);
                if (cm.Success) { try { enc = Encoding.GetEncoding(cm.Groups[1].Value.Trim('"', '\'')); } catch { } }
                else
                {
                    string head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
                    Match mm = Regex.Match(head, "charset\\s*=\\s*[\"']?([\\w-]+)", RegexOptions.IgnoreCase);
                    if (mm.Success) { try { enc = Encoding.GetEncoding(mm.Groups[1].Value); } catch { } }
                }
            }
            catch { enc = Encoding.UTF8; }
            return enc.GetString(bytes);
        }

        // ---------- HTTP / HTML 书签导入导出 ----------
        public static void ExportHtml(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
            sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
            sb.AppendLine("<TITLE>Bookmarks</TITLE>");
            sb.AppendLine("<H1>Bookmarks</H1>");
            sb.AppendLine("<DL><p>");
            for (int ci = 0; ci < I.Categories.Count; ci++)
            {
                SiteCategory c = I.Categories[ci];
                sb.AppendLine("  <DT><H3>" + Esc(c.Name) + "</H3>");
                sb.AppendLine("  <DL><p>");
                WriteHtmlItems(sb, c.Id, "", "    ");
                for (int si = 0; si < c.Children.Count; si++)
                {
                    SiteCategory sub = c.Children[si];
                    sb.AppendLine("    <DT><H3>" + Esc(sub.Name) + "</H3>");
                    sb.AppendLine("    <DL><p>");
                    WriteHtmlItems(sb, c.Id, sub.Id, "      ");
                    sb.AppendLine("    </DL><p>");
                }
                sb.AppendLine("  </DL><p>");
            }
            sb.AppendLine("</DL><p>");
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
        static void WriteHtmlItems(StringBuilder sb, string cat, string sub, string indent)
        {
            for (int i = 0; i < I.Sites.Count; i++)
            {
                SiteItem s = I.Sites[i];
                if (s.CategoryId != cat || (s.SubCategoryId ?? "") != (sub ?? "")) continue;
                sb.AppendLine(indent + "<DT><A HREF=\"" + Esc(s.Url) + "\">" + Esc(s.Title) + "</A>");
                if (!string.IsNullOrEmpty(s.Description)) sb.AppendLine(indent + "<DD>" + Esc(s.Description));
            }
        }
        static string Esc(string s) { return (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }

        static int FindClosing(string html, int start, string close)
        {
            int p = html.IndexOf(close, start, StringComparison.OrdinalIgnoreCase);
            return p;
        }
        static string TagText(string s)
        {
            string t = Regex.Replace(s ?? "", "<[^>]+>", "");
            return WebUtility.HtmlDecode(t).Trim();
        }
        static string ImportDescText(string s)
        {
            // <br> 变空格，避免 "第一行<br>第二行" 去标签后粘成 "第一行第二行"；
            // 再把连续空白折叠成一个空格，简介在卡片里是单行展示的。
            string t = Regex.Replace(s ?? "", "<br\\s*/?>", " ", RegexOptions.IgnoreCase);
            t = TagText(t);
            return Regex.Replace(t, "\\s+", " ").Trim();
        }
        static string AttrHref(string tag)
        {
            Match m = Regex.Match(tag, "\\bHREF\\s*=\\s*\"([^\"]*)\"|\\bHREF\\s*=\\s*'([^']*)'|\\bHREF\\s*=\\s*([^\\s>]+)", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            string v = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            return WebUtility.HtmlDecode(v).Trim();
        }

        /// <summary>HTML 书签里的链接必须是完整的 http/https 地址；只有前缀没有主机名（如 http://）的坏链接不能导入。</summary>
        static bool IsImportableUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (!Regex.IsMatch(url, "^https?://", RegexOptions.IgnoreCase)) return false;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
            return !string.IsNullOrEmpty(u.Host);
        }

        public static int ImportHtml(string path)
        {
            string html = DecodeHtml(File.ReadAllBytes(path), "");
            List<SiteItem> oldSites = new List<SiteItem>(I.Sites);
            List<SiteCategory> oldCats = new List<SiteCategory>(I.Categories);
            List<List<SiteCategory>> oldChildren = new List<List<SiteCategory>>();
            for (int i = 0; i < I.Categories.Count; i++) oldChildren.Add(new List<SiteCategory>(I.Categories[i].Children));
            int n = 0;
            int nextOrder = 0;
            for (int k = 0; k < I.Sites.Count; k++)
                if (I.Sites[k].SortOrder >= nextOrder) nextOrder = I.Sites[k].SortOrder + 1;
            List<string> folders = new List<string>(); // null 项代表根 DL 或匿名 DL
            string pendingFolder = null;
            SiteItem lastAdded = null;
            int pos = 0;
            while (pos < html.Length)
            {
                int lt = html.IndexOf('<', pos);
                if (lt < 0) break;
                int gt = html.IndexOf('>', lt);
                if (gt < 0) break;
                string tag = html.Substring(lt, gt - lt + 1);
                string up = tag.ToUpperInvariant();
                if (up.StartsWith("<H3"))
                {
                    int end = FindClosing(html, gt + 1, "</H3>");
                    if (end < 0) break;
                    pendingFolder = TagText(html.Substring(gt + 1, end - gt - 1));
                    // 新的文件夹标题会打断上一条书签；后面若紧跟文件夹的 <DD> 说明，不能挂到上一条书签上
                    lastAdded = null;
                    pos = end + 5;
                    continue;
                }
                if (up.StartsWith("</DL"))
                {
                    if (folders.Count > 0) folders.RemoveAt(folders.Count - 1);
                    lastAdded = null;
                    pos = gt + 1;
                    continue;
                }
                if (up.StartsWith("<DL"))
                {
                    folders.Add(pendingFolder);
                    pendingFolder = null;
                    lastAdded = null;
                    pos = gt + 1;
                    continue;
                }
                if (up.StartsWith("</DT"))
                {
                    // 有些书签导出工具会写成 <DT><A>...</A></DT><DD>简介；闭合 DT 不能清掉刚解析出的书签，
                    // 否则紧随其后的 <DD> 简介会被丢掉
                    pos = gt + 1;
                    continue;
                }
                if (up.StartsWith("<A") && (up.Length == 2 || up[2] == '>' || char.IsWhiteSpace(up[2])))
                {
                    int end = FindClosing(html, gt + 1, "</A>");
                    if (end < 0) break;
                    string url = AttrHref(tag);
                    string title = TagText(html.Substring(gt + 1, end - gt - 1));
                    pos = end + 4;
                    if (url.Length == 0) continue;
                    if (!IsImportableUrl(url)) continue;
                    bool dup = false;
                    for (int k = 0; k < I.Sites.Count; k++) if (string.Equals(I.Sites[k].Url, url, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (dup) { lastAdded = null; continue; }
                    List<string> names = new List<string>();
                    for (int k = 0; k < folders.Count; k++) if (!string.IsNullOrEmpty(folders[k])) names.Add(folders[k]);
                    SiteCategory root = null, sub = null;
                    if (names.Count == 0) root = I.FindCategory("fav");
                    else
                    {
                        root = EnsureImportRoot(names[0]);
                        if (names.Count > 1) sub = EnsureImportSub(root, names[1]);
                    }
                    SiteItem s = new SiteItem();
                    s.Url = url;
                    s.Title = FitTitle(title.Length > 0 ? title : HostOf(url));
                    s.CategoryId = root == null ? "fav" : root.Id;
                    s.SubCategoryId = sub == null ? "" : sub.Id;
                    s.SortOrder = nextOrder++;
                    I.Sites.Add(s);
                    lastAdded = s;
                    n++;
                    continue;
                }
                if (lastAdded != null && up.StartsWith("<DD") && (up.Length == 3 || up[3] == '>' || char.IsWhiteSpace(up[3])))
                {
                    // <DD> 简介里可能嵌着 <b>/<i>/<a> 等标签，不能截到第一个 '<' 就停：
                    // 那样简介会被截断，后面的内联标签还会被外层循环当成新的书签结构解析。
                    // 一直读到下一个块级标签（下一条书签、文件夹或列表边界）再统一去标签。
                    int stop = html.Length;
                    string[] bounds = new string[] { "</DD", "<DT", "</DL", "<DL", "<H3" };
                    for (int bi = 0; bi < bounds.Length; bi++)
                    {
                        int p = html.IndexOf(bounds[bi], gt + 1, StringComparison.OrdinalIgnoreCase);
                        if (p >= 0 && p < stop) stop = p;
                    }
                    string rawDesc = html.Substring(gt + 1, stop - gt - 1);
                    string desc = ImportDescText(rawDesc);
                    if (desc.Length > 0) lastAdded.Description = FitDesc(desc);
                    lastAdded = null;
                    pos = stop;
                    continue;
                }
                lastAdded = null;
                pos = gt + 1;
            }
            if (n > 0 && !I.Save())
            {
                I.Sites.Clear();
                I.Sites.AddRange(oldSites);
                I.Categories.Clear();
                I.Categories.AddRange(oldCats);
                for (int i = 0; i < oldCats.Count; i++)
                {
                    oldCats[i].Children.Clear();
                    oldCats[i].Children.AddRange(oldChildren[i]);
                }
                throw new IOException("导入的网址未能写入磁盘，已取消导入。请检查数据目录是否可写。");
            }
            return n;
        }
        static SiteCategory EnsureImportRoot(string name)
        {
            string n = FitGroupName(name ?? "");
            if (n.Length == 0 || n == "收藏箱") { SiteCategory fav = I.FindCategory("fav"); if (fav != null) return fav; }
            for (int i = 0; i < I.Categories.Count; i++) if (string.Equals(I.Categories[i].Name, n, StringComparison.OrdinalIgnoreCase)) return I.Categories[i];
            SiteCategory c = new SiteCategory { Id = Guid.NewGuid().ToString("N"), Name = n };
            I.Categories.Add(c);
            return c;
        }
        static SiteCategory EnsureImportSub(SiteCategory root, string name)
        {
            string n = FitGroupName(name ?? "");
            if (root == null || n.Length == 0) return null;
            for (int i = 0; i < root.Children.Count; i++) if (string.Equals(root.Children[i].Name, n, StringComparison.OrdinalIgnoreCase)) return root.Children[i];
            SiteCategory c = new SiteCategory { Id = Guid.NewGuid().ToString("N"), Name = n };
            root.Children.Add(c);
            return c;
        }
    }
}
