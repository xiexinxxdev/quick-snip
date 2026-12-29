using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace QuickSnip
{
    public class HistoryItem
    {
        public DateTime Time;
        public string Text;
        /// <summary>只有 SM4 的密钥 / IV 历史用：给自己看的备注，默认空。</summary>
        public string Note = "";

        public HistoryItem() { Time = DateTime.Now; Text = ""; }
        public HistoryItem(DateTime t, string s) { Time = t; Text = s; }

    }

    /// <summary>JSON 选项卡的历史记录：单文件、最多 20 条、只存原文。</summary>
    public static class JsonHistory
    {
        public const int MaxItems = 50;
        /// <summary>单条历史正文的字符上限（与手动静默拒绝的上限保持一致，界面据此给出提示）。</summary>
        public const int MaxItemChars = 400 * 1024;
        const int MaxBytes = 1024 * 1024;

        public static readonly List<HistoryItem> Items = new List<HistoryItem>();
        static bool saveLocked;
        /// <summary>最近一次 Add 未能保存到磁盘时的原因；成功或内容/上限被拒时为 null。</summary>
        public static string LastError;

        public static string FilePath()
        {
            string dir = null;
            try { dir = Path.GetDirectoryName(Store.ResolveDataPath()); }
            catch { }
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(dir, "QuickSnip.jsonhistory.json");
        }

        public static void Load()
        {
            Items.Clear();
            string path = FilePath();
            if (!File.Exists(path)) return;
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                if (text.Trim().Length == 0) throw new FormatException("empty history file");
                object root = Json.Parse(text);
                Dictionary<string, object> o = root as Dictionary<string, object>;
                if (o == null) throw new FormatException("history root is not object");
                if (!o.ContainsKey("items") || !(o["items"] is List<object>)) throw new FormatException("history items missing");
                List<object> arr = (List<object>)o["items"];
                foreach (object it in arr)
                {
                    Dictionary<string, object> e = Json.Obj(it);
                    if (e == null) continue;
                    string body = Json.Str(e, "text", null);
                    // 与 Add 的准入规则一致：空正文或超过单条字符上限的脏记录不读进历史，
                    // 否则手工改过/旧版本留下的超大条目会绕过 400K 限制把页面卡住
                    if (string.IsNullOrEmpty(body) || body.Length > MaxItemChars) continue;
                    DateTime t = Json.Date(e, "time", DateTime.MinValue);
                    if (t == DateTime.MinValue) t = DateTime.Now;
                    Items.Add(new HistoryItem(t, body));
                }
                // 读档后立即按上限裁剪，避免手工改过或旧版本留下的超量历史在下一次保存前继续显示
                Trim();
            }
            catch (Exception ex)
            {
                Items.Clear();
                saveLocked = true;
                Log.W("json history load fail: " + ex.Message);
                AtomicFile.BackupCorrupt(path);
            }
        }

        public static bool Save()
        {
            if (saveLocked)
            {
                LastError = "历史记录文件读取失败，本次运行已锁定保存，未写入磁盘。";
                return false;
            }
            try
            {
                Trim();
                JsonWriter w = new JsonWriter();
                w.BeginObject(null);
                w.Int("version", 1);
                w.BeginArray("items");
                foreach (HistoryItem it in Items)
                {
                    w.BeginObject(null);
                    w.Date("time", it.Time);
                    w.Str("text", it.Text);
                    w.EndObject();
                }
                w.EndArray();
                w.EndObject();
                AtomicFile.WriteAllText(FilePath(), w.ToString());
                LastError = null;
                return true;
            }
            catch (Exception ex)
            {
                LastError = "JSON 历史记录未能写入磁盘，请检查数据目录是否可写或被占用。";
                Log.W("json history save fail: " + ex.Message);
                return false;
            }
        }

        /// <summary>加一条；内容相同则只把时间刷新并提到最前。返回是否真的发生变化并成功写入磁盘。</summary>
        public static bool Add(string text)
        {
            LastError = null;
            if (string.IsNullOrEmpty(text)) return false;
            if (text.Length > MaxItemChars) return false;

            // 写盘失败时回滚内存，避免列表里出现一条实际没保存、重启就消失的记录
            List<HistoryItem> backup = new List<HistoryItem>(Items);
            for (int i = 0; i < Items.Count; i++)
            {
                if (string.Equals(Items[i].Text, text, StringComparison.Ordinal))
                {
                    Items.RemoveAt(i);
                    break;
                }
            }
            Items.Insert(0, new HistoryItem(DateTime.Now, text));
            Trim();
            if (!Save())
            {
                Items.Clear();
                Items.AddRange(backup);
                return false;
            }
            return true;
        }

        public static bool Delete(int index)
        {
            if (index < 0 || index >= Items.Count) return true;
            List<HistoryItem> backup = new List<HistoryItem>(Items);
            Items.RemoveAt(index);
            if (!Save())
            {
                Items.Clear();
                Items.AddRange(backup);
                return false;
            }
            return true;
        }

        public static bool Clear()
        {
            List<HistoryItem> backup = new List<HistoryItem>(Items);
            Items.Clear();
            if (!Save())
            {
                Items.Clear();
                Items.AddRange(backup);
                return false;
            }
            return true;
        }

        static void Trim()
        {
            // 防御性兜底：不管数据来自 Add 还是读档/内存注入，空正文和超单条上限的记录都不留在历史里
            for (int i = Items.Count - 1; i >= 0; i--)
                if (string.IsNullOrEmpty(Items[i].Text) || Items[i].Text.Length > MaxItemChars) Items.RemoveAt(i);
            while (Items.Count > MaxItems) Items.RemoveAt(Items.Count - 1);

            long total = 0;
            for (int i = 0; i < Items.Count; i++) total += Utf8Bytes(Items[i].Text);
            // MaxBytes 按真实 UTF-8 字节数算：以前数的是字符数，中文一多历史文件能到 3 MB 以上
            while (Items.Count > 1 && total > MaxBytes)
            {
                total -= Utf8Bytes(Items[Items.Count - 1].Text);
                Items.RemoveAt(Items.Count - 1);
            }
        }

        static long Utf8Bytes(string s)
        {
            return string.IsNullOrEmpty(s) ? 0 : Encoding.UTF8.GetByteCount(s);
        }

        public static string SizeText(int bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / 1048576.0).ToString("0.0") + " MB";
        }
    }
}
