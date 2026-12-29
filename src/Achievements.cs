using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace QuickSnip
{
    /// <summary>
    /// 成就数据。刻意独立成一个文件（QuickSnip.achievements.json），
    /// 不跟片段/剪贴板/历史混在一起：删掉它只丢成就，不影响其它数据。
    /// </summary>
    internal sealed class Achievements
    {
        public static Achievements I;

        // 选项卡成就的档位门槛：7 个门槛 = 8 个档位（0 次算第 1 档见习），
        // 必须和 BadgeGfx 的 8 枚徽章一一对应，否则最后一档会被夹到第 8 档、永远显示不出来。
        public static readonly int[] TabSteps = { 10, 50, 100, 200, 500, 1000, 2000 };
        // 主成就（顶部大徽章）的等级门槛：同样 7 个门槛 = 8 级，第 8 级封顶。
        // 2026-11 重新排布：第一档 2 次太容易（用两次就探索），且 200→1000 的 5 倍跳太陡，
        // 末档 4000 也偏低。新曲线从 10 起、每档约 1.5~3 倍递增，神话封顶 6000 次总操作
        // （按中度用户每天 20 次估算约 10 个月满级；10000 要一年多，偏久）。
        public static readonly int[] MainSteps = { 10, 60, 200, 600, 1600, 4000, 6000 };

        public DateTime FirstRun = DateTime.Today;
        public int DaysUsed = 1;
        public readonly Dictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        string lastDay = "";
        bool dirty;
        // 去重/节流都按功能分开记（以前是全局一份，不同页面会互相顶掉）
        // 同一功能下按「功能+内容签名」分别记最后计数时间，交替使用 A/B 内容也不会绕过 10 分钟去重
        readonly Dictionary<string, DateTime> lastSigAtBySig = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        readonly Dictionary<string, DateTime> lastBumpByKey = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        string dayKey = "";
        System.Collections.Generic.Dictionary<string, int> dayCount;
        DateTime lastSave = DateTime.MinValue;

        public static string FilePath()
        {
            string dir;
            try { dir = Path.GetDirectoryName(Store.ResolveDataPath()); }
            catch { dir = Store.ExeDir(); }
            if (string.IsNullOrEmpty(dir)) dir = Store.ExeDir();
            return Path.Combine(dir, "QuickSnip.achievements.json");
        }

        public static Achievements LoadOnce()
        {
            if (I != null) return I;
            I = new Achievements();
            I.Load();
            return I;
        }

        void Load()
        {
            bool fixedRange = false;
            try
            {
                string p = FilePath();
                if (!File.Exists(p)) { Touch(); Save(true); return; }
                string t = File.ReadAllText(p);
                if (string.IsNullOrEmpty(t.Trim())) throw new FormatException("成就数据文件内容为空");
                object root = Json.Parse(t);
                Dictionary<string, object> o = root as Dictionary<string, object>;
                if (o == null || (!o.ContainsKey("firstRun") && !o.ContainsKey("counts") && !o.ContainsKey("daysUsed")))
                    throw new FormatException("成就数据根结构无效");
                FirstRun = Json.Date(o, "firstRun", DateTime.Today).Date;
                int savedDaysUsed = Json.Int(o, "daysUsed", 1);
                // 和导入/备份校验保持同一套合理范围：坏日期/超大天数不能把陪伴天数撑成几十万天
                if (FirstRun < MinFirstRunDate || FirstRun > DateTime.Today) { FirstRun = DateTime.Today; fixedRange = true; }
                if (savedDaysUsed < 1) savedDaysUsed = 1;
                if (savedDaysUsed > MaxDaysUsed) savedDaysUsed = MaxDaysUsed;
                DaysUsed = savedDaysUsed;
                if (fixedRange) dirty = true;
                lastDay = Json.Str(o, "lastDay", "");
                string savedDayKey = Json.Str(o, "dayKey", "");
                Dictionary<string, object> savedDayCounts = Json.Obj(Get(o, "dayCounts"));
                if (!string.IsNullOrEmpty(savedDayKey) && savedDayKey == DateTime.Now.ToString("yyyyMMdd") && savedDayCounts != null)
                {
                    dayKey = savedDayKey;
                    dayCount = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (KeyValuePair<string, object> kv in savedDayCounts)
                    {
                        if (!IsKnownKey(kv.Key)) continue;
                        int n = 0;
                        if (kv.Value is double) n = (int)Math.Round((double)kv.Value);
                        else int.TryParse(Convert.ToString(kv.Value), out n);
                        if (n > 0) dayCount[kv.Key] = n;
                    }
                }
                Dictionary<string, object> c = Json.Obj(Get(o, "counts"));
                bool removedUnknown = false;
                foreach (KeyValuePair<string, object> kv in c)
                {
                    if (!IsKnownKey(kv.Key)) { removedUnknown = true; continue; }
                    object v = kv.Value;
                    int n = 0;
                    if (v is double) n = (int)Math.Round((double)v);
                    else int.TryParse(Convert.ToString(v), out n);
                    if (n > 0) Counts[kv.Key] = n;
                }
                if (removedUnknown) { dirty = true; Save(false); }
            }
            catch (Exception ex)
            {
                // 只重置会把损坏的成就档直接覆盖掉，先留一份 .corrupt 备份再重来
                Log.W("achievements load failed: " + ex.Message);
                try { AtomicFile.BackupCorrupt(FilePath()); } catch { }
                FirstRun = DateTime.Today;
                DaysUsed = 1;
                lastDay = "";
                dayKey = "";
                dayCount = null;
                Counts.Clear();
            }
            Touch();
            if (fixedRange) Save(false);
        }

        static object Get(Dictionary<string, object> o, string key)
        {
            object v;
            if (o != null && o.TryGetValue(key, out v)) return v;
            return null;
        }

        /// <summary>只有这五个页面计数是合法 key；导入/读档都要过滤，避免脏 key 污染导出 JSON。</summary>
        static bool IsKnownKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return string.Equals(key, "json", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "clip", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "lib", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "sm4", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "sites", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>记一次“今天用过”。跨天时累计使用天数 +1。</summary>
        public void Touch()
        {
            string today = DateTime.Today.ToString("yyyy-MM-dd");
            if (lastDay != today)
            {
                if (lastDay.Length > 0) DaysUsed = Math.Max(1, DaysUsed + 1);
                else DaysUsed = Math.Max(1, DaysUsed);
                lastDay = today;
                dirty = true;
            }
        }

        /// <summary>解锁时的回调（参数是给用户看的文案）；静音时不触发。</summary>
        public static event Action<string> Unlocked;

        /// <summary>给某个动作 +1（json / clip / lib / sm4 / sites），返回本次新解锁的文案（没有则 null）。</summary>
        public string Bump(string key) { return Bump(key, null); }

        /// <summary>带内容指纹的计数：同一功能、同一内容 10 分钟内只记一次；同一功能两次计数至少间隔 3 秒；单日每项上限 200。</summary>
        public string Bump(string key, string sig)
        {
            if (string.IsNullOrEmpty(key)) return null;
            DateTime now = DateTime.Now;
            string s = sig == null ? "" : sig.Trim();
            if (s.Length > 400) s = TextUtil.Cut(s, 400);

            // 节流按功能分开：3 秒内连续用同一个功能只记一次，
            // 但不影响用户顺手去用别的功能（以前是全局 3 秒，跨页操作会被吞）。
            DateTime lastBump;
            if (lastBumpByKey.TryGetValue(key, out lastBump) && (now - lastBump).TotalSeconds < 3) return null;

            // 同一功能下相同内容 10 分钟内只记一次（避免反复点“复制”刷计数）
            string sigKey = s.Length > 0 ? key.ToLowerInvariant() + "\u0001" + s : null;
            if (s.Length > 0)
            {
                DateTime prevAt;
                if (lastSigAtBySig.TryGetValue(sigKey, out prevAt) && (now - prevAt).TotalMinutes < 10) return null;
            }

            string todayKey = DateTime.Now.ToString("yyyyMMdd");
            bool firstBumpToday = dayCount == null || dayKey != todayKey;
            if (DayCount(key) >= 200) return null;

            lastBumpByKey[key] = now;
            if (s.Length > 0)
            {
                PruneSig(now);
                lastSigAtBySig[sigKey] = now;
            }
            DayAdd(key);

            int before = TabLevel(Get(key));
            // 陪伴天数门槛在跨过零点时就已经满足，等到当天第一次操作才弹提示；
            // 计算“操作前”的特殊成就数时按前一天算，否则 before/after 都包含新门槛，
            // 陪伴 7/30/60/180/365 天的解锁提示永远不会触发；同一天后续操作不再重复弹。
            int beforeSpecial = SpecialCountAt(TotalOps, Math.Max(1, Days - (firstBumpToday ? 1 : 0)));
            int beforeMain = MainLevel;
            int n;
            Counts.TryGetValue(key, out n);
            Counts[key] = n + 1;
            dirty = true;
            Touch();
            if ((DateTime.Now - lastSave).TotalSeconds >= 3) Save(false);

            int after = TabLevel(Counts[key]);
            int afterSpecial = SpecialCount();
            int afterMain = MainLevel;
            string msg = null;
            if (afterMain > beforeMain)
                msg = "总成就升到 Lv." + afterMain + " " + BadgeGfx.TierName(afterMain);
            if (after > before)
            {
                string tabMsg = TabName(key) + " · 本页升到 Lv." + after + " " + BadgeGfx.TierName(after);
                msg = msg == null ? tabMsg : msg + " · " + tabMsg;
            }
            if (afterSpecial > beforeSpecial)
            {
                // 同一次操作既跨了档位又碰上陪伴天数时，两条都要提示，不能只弹一条
                string sp = SpecialMessage(afterSpecial);
                msg = msg == null ? sp : msg + " · " + sp;
            }
            return msg == null ? null : Raise(msg);
        }

        /// <summary>清理已经超过 10 分钟去重窗口的签名记录，避免长期运行后字典无限增长。</summary>
        void PruneSig(DateTime now)
        {
            if (lastSigAtBySig.Count < 64) return;
            List<string> dead = null;
            foreach (KeyValuePair<string, DateTime> kv in lastSigAtBySig)
            {
                if ((now - kv.Value).TotalMinutes >= 10)
                {
                    if (dead == null) dead = new List<string>();
                    dead.Add(kv.Key);
                }
            }
            if (dead != null) for (int i = 0; i < dead.Count; i++) lastSigAtBySig.Remove(dead[i]);
        }

        static string SpecialMessage(int n)
        {
            if (n == 1) return "小试牛刀";
            if (n == 2) return "陪伴 7 天";
            if (n == 3) return "陪伴 30 天";
            if (n == 4) return "陪伴 60 天";
            if (n == 5) return "陪伴 180 天";
            if (n == 6) return "陪伴 365 天";
            return "";
        }

        int DayCount(string key)
        {
            string d = DateTime.Now.ToString("yyyyMMdd");
            if (dayCount == null || dayKey != d) { dayKey = d; dayCount = new System.Collections.Generic.Dictionary<string, int>(); }
            int n;
            dayCount.TryGetValue(key, out n);
            return n;
        }

        void DayAdd(string key)
        {
            int n = DayCount(key);
            if (dayCount != null) dayCount[key] = n + 1;
        }

        string Raise(string msg)
        {
            try { if (Unlocked != null) Unlocked(msg); }
            catch (Exception ex) { Log.W("achievement notify failed: " + ex.Message); }
            return msg;
        }

        /// <summary>选项卡的中文名，用于解锁提示。</summary>
        public static string TabName(string key)
        {
            if (key == "json") return "JSON 格式化";
            if (key == "clip") return "超级剪切板";
            if (key == "lib") return "文本快贴";
            if (key == "sm4") return "SM4 加解密";
            if (key == "sites") return "网址快贴";
            return key;
        }

        /// <summary>导出成一份 JSON（含首次启动日期与各页计数）。</summary>
        public string ExportJson()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"version\": 1,\n");
            sb.Append("  \"firstRun\": \"" + FirstRun.ToString("yyyy-MM-dd") + "\",\n");
            sb.Append("  \"daysUsed\": " + DaysUsed + ",\n");
            sb.Append("  \"counts\": {");
            bool first = true;
            foreach (KeyValuePair<string, int> kv in Counts)
            {
                if (!IsKnownKey(kv.Key)) continue;
                if (!first) sb.Append(",");
                sb.Append("\n    \"" + kv.Key + "\": " + kv.Value);
                first = false;
            }
            if (!first) sb.Append("\n  ");
            sb.Append("}\n}\n");
            return sb.ToString();
        }

        // 导入文件的合理范围：早于 2020 年的“首次启动”或超过 10 年的使用天数都视为损坏/伪造文件，
        // 避免一条坏日期把界面撑成“已陪伴您 739xxx 天”。
        static readonly DateTime MinFirstRunDate = new DateTime(2020, 1, 1);
        const int MaxDaysUsed = 3650;

        static bool TryParseDateValue(string s, out DateTime d)
        {
            if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d)
                && !DateTime.TryParse(s, out d))
            {
                d = DateTime.MinValue;
                return false;
            }
            return true;
        }

        static bool TryReadIntValue(object v, out int n)
        {
            n = 0;
            if (v is double)
            {
                double d = (double)v;
                if (double.IsNaN(d) || double.IsInfinity(d) || d < int.MinValue || d > int.MaxValue) return false;
                n = (int)Math.Round(d);
                return true;
            }
            if (v is string) return int.TryParse((string)v, out n);
            return false;
        }

        /// <summary>导入并合并（各计数取较大值，天数不倒退），返回合并的条目数；文件格式不对时抛 FormatException。</summary>
        public int ImportJson(string text)
        {
            if (string.IsNullOrEmpty(text)) throw new FormatException("成就文件内容为空");
            object root;
            try { root = Json.Parse(text); }
            catch (FormatException ex) { throw new FormatException("不是合法的 JSON：" + ex.Message); }
            Dictionary<string, object> o = root as Dictionary<string, object>;
            if (o == null) throw new FormatException("不是有效的成就文件（根节点应为 JSON 对象）");

            object rawFirst, rawDays, rawCounts;
            bool hasFirst = o.TryGetValue("firstRun", out rawFirst);
            bool hasDays = o.TryGetValue("daysUsed", out rawDays);
            bool hasCounts = o.TryGetValue("counts", out rawCounts);
            if (!hasFirst && !hasDays && !hasCounts)
                throw new FormatException("不是有效的成就文件（缺少 firstRun、daysUsed、counts 字段）");

            DateTime fr = DateTime.MinValue;
            if (hasFirst)
            {
                DateTime parsed;
                string fs = rawFirst as string;
                if (fs == null || !TryParseDateValue(fs, out parsed))
                    throw new FormatException("首次启动日期格式不正确");
                fr = parsed.Date;
                if (fr < MinFirstRunDate || fr > DateTime.Today)
                    throw new FormatException("首次启动日期不在合理范围内");
            }
            int du = 0;
            if (hasDays && (!TryReadIntValue(rawDays, out du) || du < 1 || du > MaxDaysUsed))
                throw new FormatException("累计使用天数不在合理范围内");
            if (hasDays && hasFirst)
            {
                // 带 firstRun 的文件先按自身日期范围校验，避免本机更早的 FirstRun
                // 在合并校验时掩盖“首次启动今天、天数却有几百天”的矛盾
                int fileElapsed = (int)(DateTime.Today - fr.Date).TotalDays + 1;
                if (fileElapsed < 1) fileElapsed = 1;
                if (du > fileElapsed)
                    throw new FormatException("累计使用天数和首次启动日期对不上，文件可能已损坏");
            }
            Dictionary<string, object> cs = null;
            if (hasCounts)
            {
                cs = rawCounts as Dictionary<string, object>;
                if (cs == null) throw new FormatException("成就计数格式不正确");
            }

            DateTime newFirst = FirstRun;
            if (hasFirst && fr < newFirst.Date) newFirst = fr;
            int newDaysUsed = DaysUsed;
            if (hasDays)
            {
                // 用合并后的最早首次启动日期校验：只带 daysUsed、不带 firstRun 的导入文件也不能把天数吹大
                int elapsed = (int)(DateTime.Today - newFirst.Date).TotalDays + 1;
                if (elapsed < 1) elapsed = 1;
                if (du > elapsed)
                    throw new FormatException("累计使用天数和首次启动日期对不上，文件可能已损坏");
                if (du > newDaysUsed) newDaysUsed = du;
            }

            // 先校验并把要合并的计数算好，最后再一次性写入，避免半途报错留下改了一半的成就
            List<KeyValuePair<string, int>> updates = new List<KeyValuePair<string, int>>();
            if (cs != null)
            {
                foreach (KeyValuePair<string, object> kv in cs)
                {
                    if (!IsKnownKey(kv.Key)) continue;
                    int n;
                    if (!TryReadIntValue(kv.Value, out n) || n <= 0) continue;
                    int cur;
                    Counts.TryGetValue(kv.Key, out cur);
                    if (n > cur) updates.Add(new KeyValuePair<string, int>(kv.Key, n));
                }
            }

            int changed = updates.Count;
            if (newFirst.Date != FirstRun.Date) changed++;
            if (newDaysUsed != DaysUsed) changed++;
            FirstRun = newFirst;
            DaysUsed = newDaysUsed;
            for (int i = 0; i < updates.Count; i++) Counts[updates[i].Key] = updates[i].Value;
            dirty = true;
            Save(true);
            return changed;
        }

        int PlanBackupData(DateTime fr, int du, Dictionary<string, int> counts, bool replace,
            out DateTime newFirst, out int newDaysUsed, out Dictionary<string, int> plannedCounts)
        {
            fr = fr.Date;
            if (fr < MinFirstRunDate || fr > DateTime.Today)
                throw new FormatException("首次启动日期不在合理范围内");
            if (du < 1 || du > MaxDaysUsed)
                throw new FormatException("累计使用天数不在合理范围内");
            // 备份自身必须自洽：du 不能超过从备份 firstRun 到今天的日历天数。
            // 不能只拿合并后的 candidateFirst（min(备份 firstRun, 本机 FirstRun)）校验：
            // 本机装得比备份早时，更早的本机日期会掩盖备份里“今天首次启动却有 800 天”的矛盾。
            int fileElapsed = (int)(DateTime.Today - fr).TotalDays + 1;
            if (fileElapsed < 1) fileElapsed = 1;
            if (du > fileElapsed)
                throw new FormatException("累计使用天数和首次启动日期对不上，文件可能已损坏");
            DateTime candidateFirst = replace ? fr : (fr < FirstRun.Date ? fr : FirstRun.Date);
            int elapsed = (int)(DateTime.Today - candidateFirst.Date).TotalDays + 1;
            if (elapsed < 1) elapsed = 1;
            if (du > elapsed)
                throw new FormatException("累计使用天数和首次启动日期对不上，文件可能已损坏");

            plannedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (!replace)
            {
                foreach (KeyValuePair<string, int> kv in Counts)
                    if (IsKnownKey(kv.Key) && kv.Value > 0) plannedCounts[kv.Key] = kv.Value;
                if (counts != null)
                {
                    foreach (KeyValuePair<string, int> kv in counts)
                    {
                        if (!IsKnownKey(kv.Key) || kv.Value <= 0) continue;
                        int cur;
                        plannedCounts.TryGetValue(kv.Key, out cur);
                        if (kv.Value > cur) plannedCounts[kv.Key] = kv.Value;
                    }
                }
                newFirst = candidateFirst;
                newDaysUsed = Math.Max(DaysUsed, du);
            }
            else
            {
                if (counts != null)
                {
                    foreach (KeyValuePair<string, int> kv in counts)
                        if (IsKnownKey(kv.Key) && kv.Value > 0) plannedCounts[kv.Key] = kv.Value;
                }
                newFirst = fr;
                newDaysUsed = du;
            }

            int changed = 0;
            if (newFirst.Date != FirstRun.Date) changed++;
            if (newDaysUsed != DaysUsed) changed++;
            HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, int> kv in plannedCounts) keys.Add(kv.Key);
            foreach (KeyValuePair<string, int> kv in Counts) keys.Add(kv.Key);
            foreach (string k in keys)
            {
                int a, b;
                plannedCounts.TryGetValue(k, out a);
                Counts.TryGetValue(k, out b);
                if (a != b) changed++;
            }
            return changed;
        }

        /// <summary>统一备份导入前先校验成就数据，不修改内存和磁盘。</summary>
        internal void ValidateBackupData(DateTime fr, int du, Dictionary<string, int> counts, bool replace)
        {
            DateTime nf;
            int nd;
            Dictionary<string, int> pc;
            PlanBackupData(fr, du, counts, replace, out nf, out nd, out pc);
        }

        /// <summary>应用统一备份里的成就数据；写盘失败时恢复内存并抛 IOException，交给上层回滚。</summary>
        internal int ApplyBackupData(DateTime fr, int du, Dictionary<string, int> counts, bool replace)
        {
            DateTime newFirst;
            int newDaysUsed;
            Dictionary<string, int> plannedCounts;
            int changed = PlanBackupData(fr, du, counts, replace, out newFirst, out newDaysUsed, out plannedCounts);
            DateTime oldFirst = FirstRun;
            int oldDaysUsed = DaysUsed;
            Dictionary<string, int> oldCounts = new Dictionary<string, int>(Counts, StringComparer.OrdinalIgnoreCase);
            FirstRun = newFirst;
            DaysUsed = newDaysUsed;
            Counts.Clear();
            foreach (KeyValuePair<string, int> kv in plannedCounts) Counts[kv.Key] = kv.Value;
            dirty = true;
            if (!SaveCore(true))
            {
                FirstRun = oldFirst;
                DaysUsed = oldDaysUsed;
                Counts.Clear();
                foreach (KeyValuePair<string, int> kv in oldCounts) Counts[kv.Key] = kv.Value;
                throw new IOException("成就数据未能写入磁盘。");
            }
            return changed;
        }

        public int Get(string key)
        {
            int n;
            Counts.TryGetValue(key, out n);
            return n;
        }

        /// <summary>陪伴天数（从首次启动算起，至少 1）。</summary>
        public int Days
        {
            get
            {
                int d = (int)(DateTime.Today - FirstRun.Date).TotalDays + 1;
                if (d < 1) d = 1;
                if (d < DaysUsed) d = DaysUsed;
                return d;
            }
        }

        /// <summary>返回当前次数的下一个门槛；满级时返回最后一个门槛。</summary>
        public static int NextStep(int[] steps, int count)
        {
            for (int i = 0; i < steps.Length; i++) if (count < steps[i]) return steps[i];
            return steps[steps.Length - 1];
        }

        public static int StepsLevel(int[] steps, int count)
        {
            int n = 0;
            for (int i = 0; i < steps.Length; i++) if (count >= steps[i]) n = i + 2;
            // 第 1 级是“还没过第一个门槛”，最后一级是“过了最后一个门槛”
            return Math.Min(steps.Length + 1, Math.Max(1, n));
        }

        public int TotalOps
        {
            get
            {
                string[] keys = { "lib", "clip", "sites", "json", "sm4" };
                int s = 0;
                for (int i = 0; i < keys.Length; i++) s += Get(keys[i]);
                return s;
            }
        }

        public int MainLevel { get { return StepsLevel(MainSteps, TotalOps); } }

        public static int MainNextStep(int total) { return NextStep(MainSteps, total); }

        public double MainProgress
        {
            get
            {
                int total = TotalOps;
                int lv = StepsLevel(MainSteps, total);
                if (lv > MainSteps.Length) return 1.0;
            int prev = lv <= 1 ? 0 : MainSteps[lv - 2];
                int next = MainSteps[lv - 1];
                if (next <= prev) return 1.0;
                double pr2 = (total - prev) / (double)(next - prev);
                if (pr2 < 0) pr2 = 0; if (pr2 > 1) pr2 = 1;
                return pr2;
            }
        }

        public static int TabLevel(int count)
        {
            int n = 0;
            for (int i = 0; i < TabSteps.Length; i++) if (count >= TabSteps[i]) n = i + 2;
            return n;
        }

        public int SpecialCount()
        {
            return SpecialCountAt(TotalOps, Days);
        }

        static int SpecialCountAt(int totalOps, int days)
        {
            int n = 0;
            if (totalOps >= 1) n++;
            if (days >= 7) n++;
            if (days >= 30) n++;
            if (days >= 60) n++;
            if (days >= 180) n++;
            if (days >= 365) n++;
            return n;
        }

        public void Save(bool force)
        {
            SaveCore(force);
        }

        internal bool SaveCore(bool force)
        {
            if (!dirty && !force) return true;
            try
            {
                JsonWriter w = new JsonWriter();
                w.BeginObject(null);
                w.Int("version", 1);
                w.Str("firstRun", FirstRun.ToString("yyyy-MM-dd"));
                w.Str("lastDay", lastDay);
                w.Int("daysUsed", DaysUsed);
                w.Str("dayKey", dayKey);
                w.BeginObject("dayCounts");
                if (dayCount != null)
                {
                    foreach (KeyValuePair<string, int> kv in dayCount) w.Int(kv.Key, kv.Value);
                }
                w.EndObject();
                w.BeginObject("counts");
                foreach (KeyValuePair<string, int> kv in Counts) w.Int(kv.Key, kv.Value);
                w.EndObject();
                w.EndObject();
                string p = FilePath();
                string tmp = p + ".tmp";
                File.WriteAllText(tmp, w.ToString());
                if (File.Exists(p))
                {
                    try { File.Replace(tmp, p, null); }
                    catch { File.Copy(tmp, p, true); try { File.Delete(tmp); } catch { } }
                }
                else File.Move(tmp, p);
                dirty = false;
                lastSave = DateTime.Now;
                return true;
            }
            catch (Exception ex)
            {
                Log.W("achievements save failed: " + ex.Message);
                return false;
            }
        }
    }
}