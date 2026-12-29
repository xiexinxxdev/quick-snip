using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace QuickSnip
{
    /// <summary>SM4 页的密钥 / IV 历史：单文件、各最多 10 条，内容相同的只保留最新一条。</summary>
    public static class Sm4History
    {
        public const int MaxItems = 10;

        public static readonly List<HistoryItem> Keys = new List<HistoryItem>();
        public static readonly List<HistoryItem> Ivs = new List<HistoryItem>();
        static bool saveLocked;
        /// <summary>最近一次保存失败的原因；成功时为 null。</summary>
        public static string LastError;

        public static string FilePath()
        {
            string dir = null;
            try { dir = Path.GetDirectoryName(Store.ResolveDataPath()); }
            catch { }
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(dir, "QuickSnip.sm4history.json");
        }

        static List<HistoryItem> ListOf(bool iv)
        {
            return iv ? Ivs : Keys;
        }

        public static void Load()
        {
            Keys.Clear();
            Ivs.Clear();
            string path = FilePath();
            if (!File.Exists(path)) return;
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                if (text.Trim().Length == 0) throw new FormatException("empty history file");
                Dictionary<string, object> o = Json.Parse(text) as Dictionary<string, object>;
                if (o == null) throw new FormatException("history root is not object");
                ReadInto(o, "keys", Keys);
                ReadInto(o, "ivs", Ivs);
            }
            catch (Exception ex)
            {
                Keys.Clear();
                Ivs.Clear();
                saveLocked = true;
                Log.W("sm4 history load fail: " + ex.Message);
                AtomicFile.BackupCorrupt(path);
            }
        }

        static void ReadInto(Dictionary<string, object> o, string key, List<HistoryItem> into)
        {
            if (o == null) return;
            List<object> arr = Json.Arr(o, key);
            if (arr == null) return;
            foreach (object it in arr)
            {
                Dictionary<string, object> e = Json.Obj(it);
                if (e == null) continue;
                string body = Json.Str(e, "text", null);
                if (body == null || body.Length == 0) continue;
                // 旧版本/手改文件可能留着重复内容：与 Add 一样只保留最新一条（文件按新→旧存，第一条即最新），
                // 并且在去重后再数 MaxItems，避免前面重复项把后面的有效记录挤出上限
                bool dup = false;
                for (int k = 0; k < into.Count; k++)
                    if (string.Equals(into[k].Text, body, StringComparison.Ordinal)) { dup = true; break; }
                if (dup) continue;
                DateTime hTime = Json.Date(e, "time", DateTime.MinValue);
                if (hTime == DateTime.MinValue) hTime = DateTime.Now;
                HistoryItem hi = new HistoryItem(hTime, body);
                string note = Json.Str(e, "note", null);
                if (!string.IsNullOrEmpty(note)) hi.Note = note;
                into.Add(hi);
                if (into.Count >= MaxItems) break;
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
                Trim(Keys);
                Trim(Ivs);
                JsonWriter w = new JsonWriter();
                w.BeginObject(null);
                w.Int("version", 1);
                WriteList(w, "keys", Keys);
                WriteList(w, "ivs", Ivs);
                w.EndObject();
                AtomicFile.WriteAllText(FilePath(), w.ToString());
                LastError = null;
                return true;
            }
            catch (Exception ex)
            {
                LastError = "历史记录未能写入磁盘，请检查数据目录是否可写或被占用。";
                Log.W("sm4 history save fail: " + ex.Message);
                return false;
            }
        }

        static void WriteList(JsonWriter w, string name, List<HistoryItem> list)
        {
            w.BeginArray(name);
            foreach (HistoryItem it in list)
            {
                w.BeginObject(null);
                w.Date("time", it.Time);
                w.Str("text", it.Text);
                if (!string.IsNullOrEmpty(it.Note)) w.Str("note", it.Note);
                w.EndObject();
            }
            w.EndArray();
        }

        /// <summary>记一条；内容相同则把时间刷新并提到最前。写盘失败时回滚内存并返回 false。</summary>
        public static bool Add(bool iv, string text)
        {
            LastError = null;
            if (text == null) return false;
            // 不能 Trim：UTF-8 格式下首尾空格本身就是密钥/IV 的字节（例如 15 个字符加 1 个尾随空格正好 16 字节），
            // 裁掉后从历史里选回来会得到另一把密钥，导致之前算出的密文解不开。
            if (text.Length == 0) return false;
            List<HistoryItem> list = ListOf(iv);
            List<HistoryItem> backup = new List<HistoryItem>(list);
            HistoryItem hit = null;
            DateTime oldTime = DateTime.MinValue;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Text, text, StringComparison.Ordinal))
                {
                    hit = list[i];
                    oldTime = hit.Time;
                    if (i > 0) list.RemoveAt(i);
                    break;
                }
            }
            if (hit != null)
            {
                hit.Time = DateTime.Now;
                if (list.Count == 0 || !object.ReferenceEquals(list[0], hit)) list.Insert(0, hit);
            }
            else
            {
                list.Insert(0, new HistoryItem(DateTime.Now, text));
            }
            Trim(list);
            if (!Save())
            {
                list.Clear();
                list.AddRange(backup);
                if (hit != null) hit.Time = oldTime;
                return false;
            }
            return true;
        }

        /// <summary>改备注：空备注就删掉这个键，老文件不会突然多出一堆空字段。写盘失败时回滚并返回 false。</summary>
        public static bool SetNote(bool iv, int index, string note)
        {
            List<HistoryItem> list = ListOf(iv);
            if (index < 0 || index >= list.Count) return true;
            string v = (note == null ? "" : note.Trim());
            string old = list[index].Note ?? "";
            if (v == old) return true;
            list[index].Note = v;
            if (!Save())
            {
                list[index].Note = old;
                return false;
            }
            return true;
        }

        public static bool Delete(bool iv, int index)
        {
            List<HistoryItem> list = ListOf(iv);
            if (index < 0 || index >= list.Count) return true;
            List<HistoryItem> backup = new List<HistoryItem>(list);
            list.RemoveAt(index);
            if (!Save())
            {
                list.Clear();
                list.AddRange(backup);
                return false;
            }
            return true;
        }

        public static bool Clear(bool iv)
        {
            List<HistoryItem> list = ListOf(iv);
            List<HistoryItem> backup = new List<HistoryItem>(list);
            list.Clear();
            if (!Save())
            {
                list.Clear();
                list.AddRange(backup);
                return false;
            }
            return true;
        }

        static void Trim(List<HistoryItem> list)
        {
            while (list.Count > MaxItems) list.RemoveAt(list.Count - 1);
        }
    }
}
