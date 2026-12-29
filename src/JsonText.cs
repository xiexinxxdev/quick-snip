using System;
using System.Collections.Generic;
using System.Text;

namespace QuickSnip
{
    /// <summary>
    /// JSON 排版器。故意不走「解析成对象再序列化」那条路：
    /// 那种做法会把 1.0 / 1e5 / 键顺序 / 重复键 都改掉。
    /// 这里直接扫字符流重新缩进，值原样保留，只改排版。
    /// </summary>
    public static class JsonText
    {
        /// <summary>内容超过这个长度就提示，避免界面卡死。</summary>
        public const int MaxLength = 2 * 1024 * 1024;

        static bool IsWs(char c) { return c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF'; }


        /// <summary>
        /// 输入被人为多转义过（C# 逐字字符串的 ""、日志里的 \"）时，自动还原一次。
        /// 只在原文不是合法 JSON、且还原后能解析成功时才采用。
        /// </summary>
        public static bool TryNormalize(string src, out string fixedText, out string note)
        {
            fixedText = src;
            note = null;
            if (string.IsNullOrEmpty(src)) return false;
            if (LooksValid(src)) return false;

            if (src.IndexOf("\"\"", StringComparison.Ordinal) >= 0)
            {
                string a = src.Replace("\"\"", "\"");
                if (LooksValid(a)) { fixedText = a; note = "已把重复的引号还原"; return true; }
            }

            if (src.IndexOf("\\\"", StringComparison.Ordinal) >= 0)
            {
                // 先只还原引号/反斜杠：日志里常见的 `{\"msg\":\"a\nb\"}` 里，\n 本身是
                // JSON 字符串内的合法转义，不能再转成真实换行；只有整段格式化 JSON
                // 被转义（换行转义在字符串外面）时，才需要把 \n/\r/\t 也还原。
                string b = UnescapeAll(src, false);
                if (LooksValid(b)) { fixedText = b; note = "已还原被转义的引号"; return true; }
                b = UnescapeAll(src, true);
                if (LooksValid(b)) { fixedText = b; note = "已还原被转义的引号"; return true; }
            }
            return false;
        }

        static bool LooksValid(string s)
        {
            string err;
            try { return JsonParse.Parse(s, out err) != null; }
            catch { return false; }
        }

        static string UnescapeAll(string s, bool lineEscapes)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char d = s[i + 1];
                    if (d == '"') { sb.Append('"'); i++; continue; }
                    if (d == '\\') { sb.Append('\\'); i++; continue; }
                    if (d == '/') { sb.Append('/'); i++; continue; }
                    if (lineEscapes && d == 'n') { sb.Append('\n'); i++; continue; }
                    if (lineEscapes && d == 'r') { sb.Append('\r'); i++; continue; }
                    if (lineEscapes && d == 't') { sb.Append('\t'); i++; continue; }
                }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        static string Indent(int depth, int unit)
        {
            if (depth <= 0) return "";
            StringBuilder sb = new StringBuilder(depth * unit);
            for (int i = 0; i < depth * unit; i++) sb.Append(' ');
            return sb.ToString();
        }

        /// <summary>把下标换算成「第几行第几列」，用于报错定位。</summary>
        static string Where(string s, int index)
        {
            int line = 1, col = 1;
            int stop = index < 0 ? 0 : (index > s.Length ? s.Length : index);
            for (int i = 0; i < stop; i++)
            {
                if (s[i] == '\n') { line++; col = 1; }
                else if (s[i] == '\t') { col += 4; }
                else col++;
            }
            return "第 " + line + " 行第 " + col + " 列";
        }


        /// <summary>压缩成一行。失败时返回 false，error 里带行列号。</summary>
        public static bool TryMinify(string src, out string result, out string error)
        {
            return Run(src, 0, false, out result, out error);
        }

        static bool Run(string src, int unit, bool pretty, out string result, out string error)
        {
            result = "";
            error = null;

            if (src == null) { result = ""; return true; }
            if (src.Trim().Length == 0) { result = ""; return true; }
            if (src.Length > MaxLength)
            {
                error = "内容太大（" + (src.Length / 1024) + " KB），超过 " + (MaxLength / 1024) + " KB 会卡，建议分段处理。";
                return false;
            }

            StringBuilder sb = new StringBuilder(src.Length + (pretty ? src.Length / 2 : 0));
            List<char> stack = new List<char>();
            int depth = 0;
            int i = 0;
            int n = src.Length;

            while (i < n)
            {
                char c = src[i];

                // 字符串：原样抄，处理转义
                if (c == '"')
                {
                    int start = i;
                    sb.Append(c);
                    i++;
                    bool closed = false;
                    while (i < n)
                    {
                        char d = src[i];
                        sb.Append(d);
                        if (d == '\\')
                        {
                            i++;
                            if (i < n) { sb.Append(src[i]); i++; }
                            continue;
                        }
                        if (d == '"') { closed = true; i++; break; }
                        if (d == '\n' || d == '\r')
                        {
                            error = Where(src, i) + " 字符串里不能直接换行（是不是少了一个引号？）";
                            return false;
                        }
                        i++;
                    }
                    if (!closed)
                    {
                        error = Where(src, start) + " 字符串没有闭合（少了结束引号）";
                        return false;
                    }
                    continue;
                }

                if (IsWs(c)) { i++; continue; }

                if (c == '{' || c == '[')
                {
                    sb.Append(c);
                    stack.Add(c);
                    depth++;
                    // 空容器：{} / [] 不换行
                    int j = i + 1;
                    while (j < n && IsWs(src[j])) j++;
                    char close = c == '{' ? '}' : ']';
                    if (j < n && src[j] == close)
                    {
                        sb.Append(close);
                        stack.RemoveAt(stack.Count - 1);
                        depth--;
                        i = j + 1;
                        continue;
                    }
                    if (pretty) sb.Append("\r\n").Append(Indent(depth, unit));
                    i++;
                    continue;
                }

                if (c == '}' || c == ']')
                {
                    if (stack.Count == 0)
                    {
                        error = Where(src, i) + " 多出来一个 '" + c + "'，前面没有对应的开括号";
                        return false;
                    }
                    char open = stack[stack.Count - 1];
                    char want = open == '{' ? '}' : ']';
                    if (want != c)
                    {
                        error = Where(src, i) + " 括号类型不匹配：应该是 '" + want + "'，这里是 '" + c + "'";
                        return false;
                    }
                    stack.RemoveAt(stack.Count - 1);
                    depth--;
                    if (pretty) sb.Append("\r\n").Append(Indent(depth, unit));
                    sb.Append(c);
                    i++;
                    continue;
                }

                if (c == ',')
                {
                    sb.Append(',');
                    if (pretty) sb.Append("\r\n").Append(Indent(depth, unit));
                    i++;
                    continue;
                }

                if (c == ':')
                {
                    sb.Append(pretty ? ": " : ":");
                    i++;
                    continue;
                }

                sb.Append(c);
                i++;
            }

            if (stack.Count > 0)
            {
                char open = stack[stack.Count - 1];
                error = "有 " + stack.Count + " 个括号没有闭合（还缺 '" + (open == '{' ? "}" : "]") + "'）";
                return false;
            }

            result = sb.ToString();
            return true;
        }
    }
}
