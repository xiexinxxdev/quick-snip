using System;

namespace QuickSnip
{
    /// <summary>
    /// 剪贴板隐私过滤：按进程名或窗口标题排除不记录的程序（密码管理器、网银等）。
    /// 纯逻辑，方便回归测试；规则不区分大小写，.exe 后缀会被忽略。
    /// </summary>
    public static class ClipPrivacy
    {
        // 常见密码管理器内置排除；用户仍可在设置里追加自己的关键字（逗号/分号/换行分隔）。
        static readonly string[] BuiltIn = new string[]
        {
            "keepass", "keepassxc", "1password", "bitwarden", "lastpass",
            "dashlane", "enpass", "roboform", "protonpass", "nordpass", "keepass2"
        };

        public static string[] NormalizeRules(string rules)
        {
            string raw = rules == null ? "" : rules.Replace("\r", "\n").Replace("\r\n", "\n");
            string[] parts = raw.Split(new char[] { '\n', ',', '，', ';', '；', '|' }, StringSplitOptions.RemoveEmptyEntries);
            System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim().ToLowerInvariant();
                if (s.EndsWith(".exe", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 4);
                if (s.Length == 0) continue;
                if (!list.Contains(s)) list.Add(s);
            }
            return list.ToArray();
        }

        public static bool IsExcluded(string processName, string windowTitle, string userRules)
        {
            string proc = (processName ?? "").Trim().ToLowerInvariant();
            if (proc.EndsWith(".exe", StringComparison.Ordinal)) proc = proc.Substring(0, proc.Length - 4);
            string title = (windowTitle ?? "").ToLowerInvariant();
            for (int i = 0; i < BuiltIn.Length; i++)
                if (Match(proc, title, BuiltIn[i])) return true;
            string[] rules = NormalizeRules(userRules);
            for (int i = 0; i < rules.Length; i++)
                if (Match(proc, title, rules[i])) return true;
            return false;
        }

        static bool Match(string proc, string title, string rule)
        {
            if (string.IsNullOrEmpty(rule)) return false;
            if (proc.Length > 0 && proc.IndexOf(rule, StringComparison.Ordinal) >= 0) return true;
            if (title.Length > 0 && title.IndexOf(rule, StringComparison.Ordinal) >= 0) return true;
            return false;
        }
    }
}