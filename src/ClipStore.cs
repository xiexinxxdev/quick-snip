using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace QuickSnip
{
    public class ClipItem
    {
        public const int KindText = 0;
        public const int KindImage = 1;
        public const int KindFiles = 2;

        public int Kind;
        public string Text = "";     // 文本内容；文件类型时是多行路径
        public string Image = "";    // clips\ 下的 PNG 文件名
        public DateTime Time = DateTime.Now;
        public bool Pinned;
        public string Hash = "";

        public string Preview()
        {
            // 绘制路径上调用：Text 为空也要给出可画的文本，不能在这里抛异常
            string text = Text ?? "";
            if (Kind == KindFiles)
            {
                string[] lines = text.Split('\n');
                string first = "";
                try { first = lines.Length > 0 ? Path.GetFileName(lines[0].Trim()) : ""; }
                catch (ArgumentException)
                {
                    // 极少数来源会给出含控制字符/引号的“路径”，Path.GetFileName 会抛；
                    // 这是绘制时调用，绝不能让它把 OnPaint 打断。
                    first = lines.Length > 0 ? lines[0].Trim() : "";
                    if (first.Length > 120)
                    {
                        int cut = 120;
                        if (char.IsHighSurrogate(first[cut - 1])) cut--;
                        first = first.Substring(0, cut) + "…";
                    }
                }
                return lines.Length > 1 ? first + "  等 " + lines.Length + " 个文件" : first;
            }
            if (Kind == KindImage) return "图片";
            string t = text.Replace("\r", "").Replace("\n", " ");
            if (t.Length > 120) { int cut = 120; if (char.IsHighSurrogate(t[cut - 1])) cut--; t = t.Substring(0, cut) + "…"; }
            return t;
        }

        public string TimeText()
        {
            TimeSpan d = DateTime.Now - Time;
            if (d.TotalMinutes < 1) return "刚刚";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " 分钟前";
            if (d.TotalHours < 24 && Time.Date == DateTime.Today) return Time.ToString("HH:mm");
            if (Time.Date == DateTime.Today.AddDays(-1)) return "昨天 " + Time.ToString("HH:mm");
            return Time.ToString("M月d日 HH:mm");
        }
    }

    /// <summary>剪贴板历史的存取：正文和文件路径放进 JSON，图片另存 PNG。</summary>
    public static class ClipStore
    {
        public const int MaxPinned = 50;
        public const int MaxText = 200;
        public const int MaxImages = 100;
        public const long MaxImageBytes = 50L * 1024 * 1024;
        // 文本总字符预算：单条上限 10 万字符，若只按“条数 200”限制，最坏情况会有
        // 2 千万字符（约 40MB 托管内存）+ 几十 MB 的 clipboard.json，每次复制都同步
        // 整份重写会明显卡顿。这里再加一道总量闸门，超了就从最旧的未收藏开始丢。
        public const long MaxTextChars = 4L * 1024 * 1024;
        // 收藏是“永久保留”，不计入上面的总量预算，所以单独再限一下单条长度：
        // 超长文本收藏多了会长期占内存，也拖慢每次整份重写 clipboard.json。
        public const int MaxPinChars = 50000;
        // 单条记录的字符上限：文本和文件路径都按这个算。没有它的话，一次选中几千个文件
        // 拖进剪贴板就能写出一条几 MB 的记录，整份 JSON 重写也跟着变慢。
        public const int MaxEntryChars = 100000;

        public static readonly List<ClipItem> Items = new List<ClipItem>();
        public static bool Loaded;

        /// <summary>只保留最近 N 天的剪贴板记录；0 = 不按时间清理。收藏条目永远保留。</summary>
        public static int KeepDays;
        /// <summary>内容每次变化就 +1：列表页只比较这个数，判断要不要重画。</summary>
        public static int Version;
        /// <summary>最近一次收藏/删除/清空写盘失败时的提示；成功操作后清空。</summary>
        public static string LastError;

        public static string JsonPath()
        {
            string dir = Path.GetDirectoryName(Store.ResolveDataPath());
            return Path.Combine(dir, "QuickSnip.clipboard.json");
        }

        public static string ImageDir()
        {
            string dir = Path.Combine(Path.GetDirectoryName(JsonPath()), "clips");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        // 正常 hash 固定为 16 位小写十六进制；旧文件/手改文件缺 hash 时按内容重算，否则去重和收藏合并都会失效
        static bool IsValidHash(string h)
        {
            if (h == null || h.Length != 16) return false;
            for (int i = 0; i < h.Length; i++)
            {
                char c = h[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        // 历史 JSON 里的 image 字段不可信：只接受 clips 目录下的纯文件名，避免路径穿越读写/删除外部文件
        static bool IsSafeImageName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name == "." || name == "..") return false;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            if (!string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal)) return false;
            try
            {
                string dir = Path.GetFullPath(ImageDir());
                if (!dir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)) dir += Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(Path.Combine(dir, name));
                return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // 延迟保存期间被移出列表的图片先排队，等新 JSON 确实写盘成功后再删文件；
        // 否则后台写盘失败时旧 JSON 还引用着这些图片，文件却已经被删了。
        static readonly List<string> pendingImageDeletes = new List<string>();
        static void QueueImageDelete(string name)
        {
            if (!IsSafeImageName(name)) return;
            lock (pendingGate)
            {
                for (int i = 0; i < pendingImageDeletes.Count; i++)
                    if (string.Equals(pendingImageDeletes[i], name, StringComparison.OrdinalIgnoreCase)) return;
                pendingImageDeletes.Add(name);
            }
        }

        // usedImages 必须和已经写盘成功的那份 JSON 来自同一份快照，不能在后台线程遍历 Items：
        // UI 线程随时可能增删列表，既会抛“集合已修改”，也可能把刚重新复制回来的同名图片误删。
        static void PurgePendingImageDeletes(HashSet<string> usedImages)
        {
            if (usedImages == null) return;
            lock (pendingGate)
            {
                if (pendingImageDeletes.Count == 0) return;
                string dir = ImageDir();
                for (int i = pendingImageDeletes.Count - 1; i >= 0; i--)
                {
                    string name = pendingImageDeletes[i];
                    if (usedImages.Contains(name)) { pendingImageDeletes.RemoveAt(i); continue; }
                    try
                    {
                        string full = Path.Combine(dir, name);
                        if (File.Exists(full)) File.Delete(full);
                        pendingImageDeletes.RemoveAt(i);
                    }
                    catch { /* 文件被占用等情况留到下一次成功写盘后再试 */ }
                }
            }
        }

        // 解析失败时锁死保存，避免用空列表把原历史覆盖掉
        static bool saveLocked;
        public static bool SaveLocked { get { return saveLocked; } }

        public static void Load()
        {
            if (Loaded) return;
            Loaded = true;   // 只尝试读一次：失败也不重试，否则每次剪贴板变化都重解析、重复备份、条目堆积
            pendingImageDeletes.Clear();
            try
            {
                Items.Clear();
                string p = JsonPath();
                if (!File.Exists(p)) { Loaded = true; return; }
                string s = File.ReadAllText(p, Encoding.UTF8);
                Dictionary<string, object> root = Json.Parse(s) as Dictionary<string, object>;
                if (root == null)
                {
                    // 文件能解析但不是对象：和损坏文件一样先备份并锁死保存，别用空列表覆盖原历史
                    try { File.Copy(p, p + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { }
                    saveLocked = true;
                    Loaded = true;
                    Log.W("clip load invalid root, locked save");
                    return;
                }
                object rawItems;
                if (!root.TryGetValue("items", out rawItems) || !(rawItems is List<object>)) throw new FormatException("clipboard items missing");
                List<object> list = (List<object>)rawItems;
                foreach (object o in list)
                {
                    // 坏文件里的 null / 数字 / 字符串等非对象元素直接跳过，不能变成一条空白记录
                    if (!(o is Dictionary<string, object>)) continue;
                    Dictionary<string, object> d = (Dictionary<string, object>)o;
                    ClipItem it = new ClipItem();
                    it.Kind = Json.Int(d, "kind", 0);
                    if (it.Kind != ClipItem.KindText && it.Kind != ClipItem.KindFiles && it.Kind != ClipItem.KindImage) continue;
                    it.Text = Json.Str(d, "text", "");
                    it.Image = Json.Str(d, "image", "");
                    it.Pinned = Json.Bool(d, "pinned", false);
                    it.Hash = Json.Str(d, "hash", "");
                    it.Time = Json.Date(d, "time", DateTime.Now);
                    // 与 JSON / SM4 历史一致：手改或旧文件里的 0001-01-01 不能当真实时间，
                    // 否则界面显示“1月1日 00:00”，开启保留天数后还会立刻被清理。
                    if (it.Time == DateTime.MinValue) it.Time = DateTime.Now;
                    if (it.Kind == ClipItem.KindImage)
                    {
                        if (!IsSafeImageName(it.Image)) continue;
                        string imagePath = Path.Combine(ImageDir(), it.Image);
                        if (!File.Exists(imagePath)) continue;
                        it.Text = "";
                        if (!IsValidHash(it.Hash))
                        {
                            try { it.Hash = HashOf(File.ReadAllBytes(imagePath)); } catch { it.Hash = ""; }
                        }
                    }
                    else
                    {
                        // 文本/文件记录没有正文就没有任何可用内容，不能留一条只能显示时间或空白的幽灵记录
                        if (it.Text.Length == 0) continue;
                        if (it.Kind == ClipItem.KindFiles && it.Text.Trim().Length == 0) continue;
                        if (it.Text.Length > MaxEntryChars)
                        {
                            // 与 AddText/AddFiles 的单条 10 万字符上限保持一致，脏文件里的超大文本不读进列表
                            continue;
                        }
                        it.Image = "";
                        if (!IsValidHash(it.Hash)) it.Hash = HashOf(it.Text);
                    }
                    if (it.Text == null) it.Text = "";
                    Items.Add(it);
                }
                Loaded = true;
                Log.W("clip load, items=" + Items.Count);
            }
            catch (Exception ex)
            {
                // 坏文件先备份；本次运行不再写回，避免用空列表覆盖原文件
                try { File.Copy(JsonPath(), JsonPath() + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { }
                Items.Clear();   // 逐条解析到一半失败时，不能把半截列表留在界面上
                saveLocked = true;
                Log.W("clip load fail: " + ex.Message);
            }
        }

        /// <summary>把当前列表序列化成 JSON（在 UI 线程调用，避免后台线程遍历 Items 时被改）。</summary>
        static string BuildJson(out HashSet<string> usedImages)
        {
            usedImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            JsonWriter w = new JsonWriter();
            w.BeginObject(null);
            w.Int("version", 1);
            w.BeginArray("items");
            foreach (ClipItem it in Items)
            {
                w.BeginObject(null);
                w.Int("kind", it.Kind);
                if (it.Text.Length > 0) w.Str("text", it.Text);
                if (it.Image.Length > 0)
                {
                    w.Str("image", it.Image);
                    if (it.Kind == ClipItem.KindImage) usedImages.Add(it.Image);
                }
                if (it.Pinned) w.Bool("pinned", true);
                w.Str("hash", it.Hash);
                w.Date("time", it.Time);
                w.EndObject();
            }
            w.EndArray();
            w.EndObject();
            return w.ToString();
        }

        static readonly object writeLock = new object();

        static void WriteJsonAtomic(string json)
        {
            lock (writeLock)
            {
                string p = JsonPath(), tmp = p + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(p))
                {
                    try { File.Replace(tmp, p, p + ".bak"); }
                    catch { File.Copy(tmp, p, true); try { File.Delete(tmp); } catch { } }
                }
                else File.Move(tmp, p);
            }
        }

        public static void Save()
        {
            if (saveLocked) return;
            string json;
            HashSet<string> usedImages;
            try { json = BuildJson(out usedImages); }
            catch (Exception ex) { Log.W("clip serialize fail: " + ex.Message); return; }
            int gen;
            lock (pendingGate) { pendingJson = null; pendingUsedImages = null; gen = ++saveGeneration; }
            lock (writeGate)
            {
                try { WriteJsonAtomic(json); PurgePendingImageDeletes(usedImages); }
                catch (Exception ex) { Log.W("clip save fail: " + ex.Message); lock (pendingGate) { if (saveGeneration == gen) { pendingJson = json; pendingUsedImages = usedImages; } } }
            }
        }

        /// <summary>统一备份恢复用：同步写盘并返回是否成功，失败时由调用方回滚内存并提示。</summary>
        internal static bool SaveNow()
        {
            if (saveLocked) return false;
            string json;
            HashSet<string> usedImages;
            try { json = BuildJson(out usedImages); }
            catch (Exception ex) { Log.W("clip serialize fail: " + ex.Message); return false; }
            lock (pendingGate) { pendingJson = null; pendingUsedImages = null; saveGeneration++; }
            lock (writeGate)
            {
                try { WriteJsonAtomic(json); PurgePendingImageDeletes(usedImages); return true; }
                catch (Exception ex)
                {
                    Log.W("clip save fail: " + ex.Message);
                    // 显式保存失败由调用方回滚内存并提示，不再挂到后台重试队列，避免回滚后旧定时器又把失败状态写回磁盘
                    return false;
                }
            }
        }

        // 复制一次就整份写盘，遇上磁盘被占满/杀毒扫描会把界面线程堵住（用户看到“卡死”）。
        // 这里改成：UI 线程只生成字符串，真正的写文件交给后台定时器；退出前 Flush 一次。
        static string pendingJson;
        static HashSet<string> pendingUsedImages;
        static int saveGeneration;
        static System.Threading.Timer saveTimer;

        public static void SaveDeferred()
        {
            if (saveLocked) return;
            string json;
            HashSet<string> usedImages;
            try { json = BuildJson(out usedImages); }
            catch (Exception ex) { Log.W("clip serialize fail: " + ex.Message); return; }
            lock (pendingGate) { pendingJson = json; pendingUsedImages = usedImages; saveGeneration++; }
            if (saveTimer == null)
                saveTimer = new System.Threading.Timer(delegate { WriterTick(); }, null, 600, System.Threading.Timeout.Infinite);
            else
                saveTimer.Change(600, System.Threading.Timeout.Infinite);
        }

        // pendingGate 只保护 pendingJson 的交接；writeGate 保护磁盘写入。
        // UI 线程生成新 JSON 时不阻塞等磁盘写完，但也不会再被 WriterTick 把刚设的值清成 null。
        static readonly object pendingGate = new object();
        static readonly object writeGate = new object();
        static bool writerBusy;   // 后台 WriterTick 已取走 pendingJson、但还没写完/回滚完

        static void WriterTick()
        {
            string s;
            int gen;
            HashSet<string> usedImages;
            lock (pendingGate)
            {
                s = pendingJson;
                gen = saveGeneration;
                usedImages = pendingUsedImages;
                if (s == null) return;
                pendingJson = null;
                pendingUsedImages = null;
                writerBusy = true;
            }
            try
            {
                lock (writeGate)
                {
                    lock (pendingGate) { if (gen != saveGeneration) return; }
                    bool wrote = false;
                    try { WriteJsonAtomic(s); wrote = true; }
                    catch (Exception ex)
                    {
                        Log.W("clip save fail: " + ex.Message);
                        lock (pendingGate) { if (saveGeneration == gen) { pendingJson = s; pendingUsedImages = usedImages; } }
                        if (saveTimer != null) { try { saveTimer.Change(1500, System.Threading.Timeout.Infinite); } catch { } }
                    }
                    if (wrote)
                    {
                        // 延迟写盘成功后清掉被移出列表的图片；只有仍是同一代快照时才清，
                        // 否则 UI 线程可能刚又写入了同名图片，交给下一次写盘按新快照处理
                        lock (pendingGate)
                        {
                            if (gen == saveGeneration)
                            {
                                try { PurgePendingImageDeletes(usedImages); } catch { }
                            }
                        }
                    }
                }
            }
            finally
            {
                lock (pendingGate) { writerBusy = false; Monitor.PulseAll(pendingGate); }
            }
        }

        /// <summary>退出前把待写内容落盘（剪贴板历史最多晚 0.6 秒，退出时补上）。</summary>
        public static void Flush()
        {
            if (saveTimer != null) { try { saveTimer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite); } catch { } }
            int failures = 0;
            while (true)
            {
                string s;
                int gen;
                HashSet<string> usedImages;
                lock (pendingGate)
                {
                    if (pendingJson == null)
                    {
                        // 后台 WriterTick 已取走待写内容时不能直接返回：要等它写完（或失败回滚后接手重写），
                        // 否则进程退出会掐断正在进行的写盘，丢掉最后一次剪贴板历史。
                        if (writerBusy) { Monitor.Wait(pendingGate); continue; }
                        return;
                    }
                    s = pendingJson;
                    gen = saveGeneration;
                    usedImages = pendingUsedImages;
                    pendingJson = null;
                    pendingUsedImages = null;
                }
                lock (writeGate)
                {
                    bool current;
                    lock (pendingGate) { current = gen == saveGeneration; }
                    if (!current) continue;
                    try { WriteJsonAtomic(s); PurgePendingImageDeletes(usedImages); }
                    catch (Exception ex)
                    {
                        Log.W("clip save fail: " + ex.Message);
                        lock (pendingGate) { if (saveGeneration == gen) { pendingJson = s; pendingUsedImages = usedImages; } }
                        failures++;
                        if (failures >= 3) return;
                        try { Thread.Sleep(80); } catch { }
                        continue;
                    }
                }
            }
        }

        static string HashOf(string s)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                return BitConverter.ToString(h).Replace("-", "").Substring(0, 16).ToLowerInvariant();
            }
        }

        static string HashOf(byte[] b)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(b);
                return BitConverter.ToString(h).Replace("-", "").Substring(0, 16).ToLowerInvariant();
            }
        }

        /// <summary>同内容只保留一条并置顶；收藏状态沿用旧的。</summary>
        static void InsertOrPromote(ClipItem it)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                // 同哈希还必须同类型：文件记录的多行路径文本和普通文本可能完全一样，
                // 只看 Hash 会把原来的“文件”记录替换成文本（甚至删掉它的图片文件）
                if (Items[i].Hash == it.Hash && Items[i].Kind == it.Kind)
                {
                    it.Pinned = Items[i].Pinned;
                    if (Items[i].Kind == ClipItem.KindImage && !string.IsNullOrEmpty(Items[i].Image) && it.Image != Items[i].Image)
                    {
                        // 只有新图片文件确实已经写到磁盘，才能把旧文件排进待删队列；
                        // 否则新图缺失（例如写入失败/被外部清掉）时新记录会指向不存在的文件，
                        // 旧图却在写盘成功后或退出时被误删，连原图都回不来。
                        bool replacementReady = false;
                        try
                        {
                            if (IsSafeImageName(it.Image))
                            {
                                string replacementPath = Path.Combine(ImageDir(), it.Image);
                                replacementReady = File.Exists(replacementPath) && new FileInfo(replacementPath).Length > 0;
                            }
                        }
                        catch { }
                        if (replacementReady) QueueImageDelete(Items[i].Image);
                    }
                    Items.RemoveAt(i);
                    break;
                }
            }
            Items.Insert(0, it);
            Trim();
            Version++;
            SaveDeferred();
        }

        /// <summary>
        /// 应用内再次复制/粘贴一条已有记录时调用：刷新使用时间并提到最前，
        /// 和从外部重新复制同内容一致；否则开启「保留 N 天」后刚用过的旧记录仍会按旧时间被清掉。
        /// </summary>
        public static bool Touch(ClipItem it)
        {
            if (it == null) return false;
            int idx = -1;
            for (int i = 0; i < Items.Count; i++)
            {
                if (object.ReferenceEquals(Items[i], it)) { idx = i; break; }
            }
            if (idx < 0)
            {
                for (int i = 0; i < Items.Count; i++)
                {
                    ClipItem cur = Items[i];
                    if (cur != null && cur.Kind == it.Kind && cur.Hash == it.Hash) { idx = i; break; }
                }
            }
            if (idx < 0) return false;
            ClipItem hit = Items[idx];
            hit.Time = DateTime.Now;
            if (idx > 0)
            {
                Items.RemoveAt(idx);
                Items.Insert(0, hit);
            }
            Trim();
            Version++;
            SaveDeferred();
            return true;
        }

        /// <summary>按全局搜索结果的 hash + 文本定位收藏文本并 Touch；非收藏或不匹配时不改动列表。</summary>
        public static bool TouchPinnedText(string hash, string text)
        {
            if (text == null) return false;
            for (int i = 0; i < Items.Count; i++)
            {
                ClipItem cur = Items[i];
                if (cur == null || !cur.Pinned || cur.Kind != ClipItem.KindText) continue;
                if (!string.Equals(cur.Text ?? "", text, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(hash) && cur.Hash != hash) continue;
                return Touch(cur);
            }
            return false;
        }

        /// <summary>最近一次 AddText 被拒绝的原因（供界面提示）；成功或无需提示时为 null。</summary>
        public static string LastAddError;

        public static bool AddText(string text)
        {
            LastAddError = null;
            if (string.IsNullOrEmpty(text)) return false;
            if (text.Length > MaxEntryChars)
            {
                LastAddError = "这段内容有 " + text.Length + " 个字符，超过 10 万字符的单条上限，没有记入剪贴板历史。";
                return false;              // 超大文本不记
            }
            string h = HashOf(text);
            if (Items.Count > 0 && Items[0].Hash == h && Items[0].Kind == ClipItem.KindText)
            {
                // 顶部重复内容也要刷新时间：否则开启「保留 N 天」后，重新复制的旧顶部记录
                // 仍按旧 Time 参与清理，下一次复制别的内容时会被 Trim 误删。
                Items[0].Time = DateTime.Now;
                Trim();
                Version++;
                SaveDeferred();
                return true;
            }
            ClipItem it = new ClipItem();
            it.Kind = ClipItem.KindText;
            it.Text = text;
            it.Hash = h;
            it.Time = DateTime.Now;
            InsertOrPromote(it);
            return true;
        }

        public static bool AddFiles(string[] paths)
        {
            LastAddError = null;
            if (paths == null || paths.Length == 0) return false;
            int total = paths.Length - 1;   // 路径之间各一个 '\n'
            for (int i = 0; i < paths.Length; i++) total += paths[i] == null ? 0 : paths[i].Length;
            if (total > MaxEntryChars)
            {
                LastAddError = "这次复制了 " + paths.Length + " 个文件，路径总长超过 10 万字，没有记入剪贴板历史。";
                return false;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < paths.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(paths[i]);
            }
            string text = sb.ToString();
            string h = HashOf(text);
            ClipItem it = new ClipItem();
            it.Kind = ClipItem.KindFiles;
            it.Text = text;
            it.Hash = h;
            it.Time = DateTime.Now;
            InsertOrPromote(it);
            return true;
        }

        public static bool AddImage(Image img)
        {
            LastAddError = null;
            if (img == null) return false;
            try
            {
                byte[] png;
                using (MemoryStream ms = new MemoryStream())
                {
                    using (Bitmap bmp = new Bitmap(img)) bmp.Save(ms, ImageFormat.Png);
                    png = ms.ToArray();
                }
                if (png.Length > 8 * 1024 * 1024) { LastAddError = "这张图片压缩后超过 8 MB，没有记入剪贴板历史。"; return false; }
                string h = HashOf(png);
                string name = "img_" + h + ".png";
                string full = Path.Combine(ImageDir(), name);
                // 只有文件真的还在时才走“只刷新时间并置顶”的快捷分支；图片文件被外部清理掉时
                // 必须重新写出一份，否则记录还在但缩略图空白、粘贴时提示原文件不存在
                if (Items.Count > 0 && Items[0].Hash == h && Items[0].Kind == ClipItem.KindImage
                    && Items[0].Image == name && File.Exists(full))
                {
                    Items[0].Time = DateTime.Now;
                    Trim();
                    Version++;
                    SaveDeferred();
                    return true;
                }
                if (!File.Exists(full)) { string itmp = full + ".tmp"; File.WriteAllBytes(itmp, png); try { File.Move(itmp, full); } catch { try { if (File.Exists(itmp)) File.Delete(itmp); } catch { } if (!File.Exists(full)) throw; } }

                ClipItem it = new ClipItem();
                it.Kind = ClipItem.KindImage;
                it.Image = name;
                it.Hash = h;
                it.Time = DateTime.Now;
                InsertOrPromote(it);
                return true;
            }
            catch (Exception ex) { LastAddError = "这张图片没有记入剪贴板历史（保存失败）。"; Log.W("clip add image fail: " + ex.Message); return false; }
        }

        /// <summary>把保留天数夹到合法范围，避免数据被改成超大值时 AddDays 抛异常。</summary>
        static int EffectiveKeepDays(int days)
        {
            if (days <= 0) return 0;
            return days > Store.MaxClipKeepDays ? Store.MaxClipKeepDays : days;
        }

        public static void Trim()
        {
            int before = Items.Count;
            int texts = 0, images = 0;
            long bytes = 0, chars = 0;
            for (int i = 0; i < Items.Count; i++)
            {
                // 收藏条目永不删除：不能计入配额，否则收藏本身超标时会把未收藏的全删光也降不下来
                if (Items[i].Pinned) continue;
                if (Items[i].Kind == ClipItem.KindImage)
                {
                    images++;
                    try { bytes += new FileInfo(Path.Combine(ImageDir(), Items[i].Image)).Length; } catch { }
                }
                else
                {
                    texts++;
                    chars += (Items[i].Text == null ? 0 : Items[i].Text.Length);
                }
            }
            // 从最旧的未收藏开始丢；除了配额，还可以按「保留最近 N 天」清理
            int keepDays = EffectiveKeepDays(KeepDays);
            DateTime cutoff = keepDays > 0 ? DateTime.Now.AddDays(-keepDays) : DateTime.MinValue;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].Pinned) continue;
                bool over = texts > MaxText || images > MaxImages || bytes > MaxImageBytes || chars > MaxTextChars;
                bool old = keepDays > 0 && Items[i].Time < cutoff;
                if (!over && !old) continue;   // 列表顺序理论上新→旧，但为了稳，不从中间 break
                if (Items[i].Kind == ClipItem.KindImage)
                {
                    long sz = 0;
                    try { sz = new FileInfo(Path.Combine(ImageDir(), Items[i].Image)).Length; } catch { }
                    bytes -= sz;
                    images--;
                    // 不能在这里立刻删：Trim 后走的是 0.6 秒延迟写盘，写盘失败时旧 JSON 还引用这张图
                    QueueImageDelete(Items[i].Image);
                }
                else
                {
                    texts--;
                    chars -= (Items[i].Text == null ? 0 : Items[i].Text.Length);
                }
                Items.RemoveAt(i);
            }
            if (Items.Count != before) Version++;
        }

        /// <summary>设置里改「保留天数」时先算一下会删多少条，好让用户确认。</summary>
        public static int CountOlderThan(int days)
        {
            days = EffectiveKeepDays(days);
            if (days <= 0) return 0;
            DateTime cutoff = DateTime.Now.AddDays(-days);
            int n = 0;
            foreach (ClipItem it in Items)
                if (!it.Pinned && it.Time < cutoff) n++;
            return n;
        }

        public static int PinnedCount()
        {
            int n = 0;
            for (int i = 0; i < Items.Count; i++) if (Items[i].Pinned) n++;
            return n;
        }

        /// <summary>能否把这条加入收藏；返回 null 表示可以，否则是提示文案。</summary>
        public static string PinRefusal(int index)
        {
            if (index < 0 || index >= Items.Count) return "这条记录已经不在了，刷新一下再试。";
            ClipItem it = Items[index];
            if (it.Pinned) return null;
            if (PinnedCount() >= MaxPinned)
                return "收藏已达上限（" + MaxPinned + " 条），请先取消一些收藏。";
            if (it.Kind != ClipItem.KindImage && it.Text != null && it.Text.Length > MaxPinChars)
                return "这条内容有 " + it.Text.Length + " 个字符，收藏后会永久占用内存；"
                     + "超过 " + MaxPinChars + " 字符的记录不能收藏，需要的话请先精简再复制。";
            return null;
        }

        /// <summary>切换收藏；返回 false 表示被拒（达上限、内容太长或写盘失败），未改动内存。</summary>
        public static bool TogglePin(int index)
        {
            if (index < 0 || index >= Items.Count) return true;
            if (PinRefusal(index) != null) return false;
            LastError = null;
            ClipItem it = Items[index];
            int oldVersion = Version;
            it.Pinned = !it.Pinned;
            Version++;
            if (!SaveNow())
            {
                it.Pinned = !it.Pinned;
                Version = oldVersion;
                LastError = "收藏状态保存失败，已保持原样。请检查数据目录是否可写。";
                return false;
            }
            return true;
        }

        static void DeleteImageFile(ClipItem it)
        {
            if (it == null || it.Kind != ClipItem.KindImage || string.IsNullOrEmpty(it.Image)) return;
            try { File.Delete(Path.Combine(ImageDir(), it.Image)); } catch { }
        }

        /// <summary>删除一条历史；写盘失败时恢复内存列表并保留图片文件，避免界面与磁盘不一致。</summary>
        public static bool Delete(int index)
        {
            if (index < 0 || index >= Items.Count) return true;
            LastError = null;
            List<ClipItem> backup = new List<ClipItem>(Items);
            int oldVersion = Version;
            ClipItem it = Items[index];
            Items.RemoveAt(index);
            Version++;
            if (!SaveNow())
            {
                Items.Clear();
                Items.AddRange(backup);
                Version = oldVersion;
                LastError = "删除失败：剪贴板历史未能写入，记录已恢复。请检查数据目录是否可写。";
                return false;
            }
            DeleteImageFile(it);
            return true;
        }

        public static int UnpinnedCount()
        {
            int n = 0;
            for (int i = 0; i < Items.Count; i++) if (!Items[i].Pinned) n++;
            return n;
        }

        /// <summary>清空未收藏（或全部）历史；写盘失败时恢复内存列表并保留图片文件。</summary>
        public static bool Clear(bool keepPinned)
        {
            LastError = null;
            List<ClipItem> backup = new List<ClipItem>(Items);
            int oldVersion = Version;
            List<ClipItem> removedImages = new List<ClipItem>();
            bool changed = false;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (keepPinned && Items[i].Pinned) continue;
                if (Items[i].Kind == ClipItem.KindImage) removedImages.Add(Items[i]);
                Items.RemoveAt(i);
                changed = true;
            }
            if (!changed) return true;
            Version++;
            if (!SaveNow())
            {
                Items.Clear();
                Items.AddRange(backup);
                Version = oldVersion;
                LastError = "清空失败：剪贴板历史未能写入，记录已恢复。请检查数据目录是否可写。";
                return false;
            }
            for (int i = 0; i < removedImages.Count; i++) DeleteImageFile(removedImages[i]);
            return true;
        }

        /// <summary>
        /// 应用统一备份里的剪贴板收藏文本（只改内存，不写盘由调用方保存和回滚）。
        /// replace=true 只替换“收藏的文本”集合：保留本机未收藏历史、收藏图片和收藏文件；
        /// merge=true 合并去重，本机已有同文本的未收藏记录会置为收藏。
        /// </summary>
        public static int ApplyBackupPinnedText(List<ClipItem> imported, bool replace, out int skipped)
        {
            skipped = 0;
            if (imported == null) imported = new List<ClipItem>();
            int pinnedCount = 0;
            for (int i = 0; i < Items.Count; i++) if (Items[i].Pinned) pinnedCount++;

            if (replace)
            {
                List<ClipItem> kept = new List<ClipItem>();
                int removed = 0;
                int keptPinned = 0;
                for (int i = 0; i < Items.Count; i++)
                {
                    ClipItem it = Items[i];
                    if (it.Pinned && it.Kind == ClipItem.KindText) { removed++; continue; }
                    kept.Add(it);
                    if (it.Pinned) keptPinned++;
                }
                int remaining = MaxPinned - keptPinned;
                List<ClipItem> add = new List<ClipItem>();
                HashSet<string> seenHashes = new HashSet<string>(StringComparer.Ordinal);
                int promoted = 0;
                for (int i = 0; i < imported.Count; i++)
                {
                    ClipItem src = imported[i];
                    if (src == null || string.IsNullOrEmpty(src.Text)) continue;
                    if (src.Text.Length > MaxPinChars) { skipped++; continue; }
                    string h = HashOf(src.Text);
                    if (seenHashes.Contains(h)) continue;
                    // 本地已有同文本的未收藏历史时原地转收藏，否则会变成“收藏 + 未收藏”两条同内容记录
                    int found = -1;
                    for (int k = 0; k < kept.Count; k++)
                    {
                        ClipItem kv = kept[k];
                        if (kv.Kind == ClipItem.KindText && !kv.Pinned
                            && (kv.Hash == h || string.Equals(kv.Text ?? "", src.Text, StringComparison.Ordinal)))
                        { found = k; break; }
                    }
                    if (found >= 0)
                    {
                        if (remaining <= 0) { skipped++; continue; }
                        ClipItem kv = kept[found];
                        ClipItem promotedItem = new ClipItem();
                        promotedItem.Kind = kv.Kind;
                        promotedItem.Text = kv.Text;
                        promotedItem.Hash = h;
                        promotedItem.Time = kv.Time == DateTime.MinValue ? DateTime.Now : kv.Time;
                        promotedItem.Pinned = true;
                        kept[found] = promotedItem;
                        seenHashes.Add(h);
                        remaining--;
                        promoted++;
                        continue;
                    }
                    if (remaining <= 0) { skipped++; continue; }
                    ClipItem it = new ClipItem();
                    it.Kind = ClipItem.KindText;
                    it.Text = src.Text;
                    it.Hash = h;
                    it.Time = src.Time == DateTime.MinValue ? DateTime.Now : src.Time;
                    it.Pinned = true;
                    add.Add(it);
                    seenHashes.Add(h);
                    remaining--;
                }
                if (removed == 0 && add.Count == 0 && promoted == 0) return 0;
                List<ClipItem> result = new List<ClipItem>(add.Count + kept.Count);
                result.AddRange(add);
                result.AddRange(kept);
                Items.Clear();
                Items.AddRange(result);
                Version++;
                return add.Count + promoted;
            }

            int changed = 0;
            List<ClipItem> newOnes = new List<ClipItem>();
            HashSet<string> planned = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < imported.Count; i++)
            {
                ClipItem src = imported[i];
                if (src == null || string.IsNullOrEmpty(src.Text)) continue;
                if (src.Text.Length > MaxPinChars) { skipped++; continue; }
                string h = HashOf(src.Text);
                if (planned.Contains(h)) continue;
                int found = -1;
                for (int k = 0; k < Items.Count; k++)
                {
                    ClipItem it = Items[k];
                    if (it.Kind == ClipItem.KindText
                        && (it.Hash == h || string.Equals(it.Text ?? "", src.Text, StringComparison.Ordinal)))
                    { found = k; break; }
                }
                if (found >= 0)
                {
                    if (Items[found].Pinned) continue;
                    if (pinnedCount >= MaxPinned) { skipped++; continue; }
                    ClipItem copy = new ClipItem();
                    copy.Kind = Items[found].Kind;
                    copy.Text = Items[found].Text;
                    copy.Image = Items[found].Image;
                    copy.Time = Items[found].Time;
                    copy.Hash = h;
                    copy.Pinned = true;
                    Items[found] = copy;
                    pinnedCount++;
                    changed++;
                    continue;
                }
                if (pinnedCount >= MaxPinned) { skipped++; continue; }
                ClipItem ni = new ClipItem();
                ni.Kind = ClipItem.KindText;
                ni.Text = src.Text;
                ni.Hash = h;
                ni.Time = src.Time == DateTime.MinValue ? DateTime.Now : src.Time;
                ni.Pinned = true;
                newOnes.Add(ni);
                planned.Add(h);
                pinnedCount++;
                changed++;
            }
            if (changed > 0)
            {
                if (newOnes.Count > 0) Items.InsertRange(0, newOnes);
                Version++;
            }
            return changed;
        }

        public static List<ClipItem> Filter(string q, int kind, bool onlyPinned)
        {
            List<ClipItem> r = new List<ClipItem>();
            string qq = (q ?? "").Trim();
            foreach (ClipItem it in Items)
            {
                if (onlyPinned && !it.Pinned) continue;
                if (kind >= 0 && it.Kind != kind) continue;
                if (qq.Length > 0)
                {
                    // 不要对每条正文做 ToLowerInvariant：历史里可能有几百万字符，
                    // 每敲一个字都复制一遍会明显卡顿。IndexOf 的 OrdinalIgnoreCase 不分配新串。
                    string text = it.Text ?? "";
                    if (text.IndexOf(qq, StringComparison.OrdinalIgnoreCase) < 0
                        && it.Preview().IndexOf(qq, StringComparison.OrdinalIgnoreCase) < 0) continue;
                }
                r.Add(it);
            }
            return r;
        }

    }

    /// <summary>写文本到剪贴板：空字符串不能走 Clipboard.SetText（会抛 ArgumentException），
    /// 此时清空剪贴板即可，避免把空文本条目误报成“剪贴板被占用/复制失败”。</summary>
    internal static class ClipboardText
    {
        public static void Set(string text)
        {
            if (string.IsNullOrEmpty(text)) System.Windows.Forms.Clipboard.Clear();
            else System.Windows.Forms.Clipboard.SetText(text);
        }
    }
}
