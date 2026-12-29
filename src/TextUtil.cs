using System;

namespace QuickSnip
{
    /// <summary>按 UTF-16 长度截断文本的小工具：不会把 emoji 等代理对劈成半个字符。</summary>
    public static class TextUtil
    {
        public static string Cut(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || max <= 0) return "";
            if (s.Length <= max) return s;
            int cut = max;
            if (cut > 0 && char.IsHighSurrogate(s[cut - 1])) cut--;
            return cut <= 0 ? "" : s.Substring(0, cut);
        }

        /// <summary>取文本的第一个字符（emoji 等代理对返回完整的 2 个 char）；空串返回空串。</summary>
        public static string FirstChar(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length >= 2 && char.IsHighSurrogate(s[0]) && char.IsLowSurrogate(s[1])) return s.Substring(0, 2);
            return s.Substring(0, 1);
        }
    }
}