using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace QuickSnip
{
    /// <summary>极简 JSON：只做本项目用得到的那部分（对象/数组/字符串/数字/布尔/null），无第三方依赖。</summary>
    internal static class Json
    {
        // ---------------- 读 ----------------

        public static object Parse(string text)
        {
            if (text == null) throw new FormatException("空内容");
            int i = 0;
            object v = ParseValue(text, ref i);
            SkipWs(text, ref i);
            if (i < text.Length) throw new FormatException("JSON 末尾有多余内容（位置 " + i + "）");
            return v;
        }

        const int MaxDepth = 200;

        static object ParseValue(string s, ref int i) { return ParseValue(s, ref i, 0); }

        static object ParseValue(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON 嵌套层数超过 " + MaxDepth + " 层（位置 " + i + "）");
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON 意外结束");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i, depth + 1);
            if (c == '[') return ParseArray(s, ref i, depth + 1);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' || c == 'f') return ParseBool(s, ref i);
            if (c == 'n') { Expect(s, ref i, "null"); return null; }
            return ParseNumber(s, ref i);
        }

        static Dictionary<string, object> ParseObject(string s, ref int i, int depth)
        {
            // JSON 的键名区分大小写：用 Ordinal 才能让 "a" 和 "A" 同时存在；
            // 以前用 OrdinalIgnoreCase，解析 {"a":1,"A":2} 会只剩一个键。
            Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.Ordinal);
            i++;                       // {
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return map; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("JSON 对象缺少键名（位置 " + i + "）");
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("JSON 对象缺少冒号（位置 " + i + "）");
                i++;
                map[key] = ParseValue(s, ref i, depth);
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON 对象未闭合");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return map; }
                throw new FormatException("JSON 对象出现意外字符 '" + s[i] + "'（位置 " + i + "）");
            }
        }

        static List<object> ParseArray(string s, ref int i, int depth)
        {
            List<object> list = new List<object>();
            i++;                       // [
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ParseValue(s, ref i, depth));
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON 数组未闭合");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return list; }
                throw new FormatException("JSON 数组出现意外字符 '" + s[i] + "'（位置 " + i + "）");
            }
        }

        static string ParseString(string s, ref int i)
        {
            StringBuilder sb = new StringBuilder();
            i++;                       // "
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c < 0x20) throw new FormatException("JSON 字符串包含未转义控制字符");
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("JSON \\u 转义不完整");
                        int code;
                        if (!int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)) throw new FormatException("JSON \\u 转义非法");
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default: throw new FormatException("JSON 非法转义 \\" + e);
                }
            }
            throw new FormatException("JSON 字符串未闭合");
        }

        static object ParseBool(string s, ref int i)
        {
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            throw new FormatException("JSON 非法布尔值（位置 " + i + "）");
        }

        static object ParseNumber(string s, ref int i)
        {
            int start = i;
            if (i < s.Length && s[i] == '-') i++;
            if (i >= s.Length) throw new FormatException("JSON 非法数字（位置 " + start + "）");
            if (s[i] == '0') { i++; if (i < s.Length && char.IsDigit(s[i])) throw new FormatException("JSON 数字不能有前导零（位置 " + start + "）"); }
            else if (s[i] >= '1' && s[i] <= '9') { while (i < s.Length && char.IsDigit(s[i])) i++; }
            else throw new FormatException("JSON 非法数字（位置 " + start + "）");
            if (i < s.Length && s[i] == '.') { i++; if (i >= s.Length || !char.IsDigit(s[i])) throw new FormatException("JSON 小数点后缺少数字（位置 " + start + "）"); while (i < s.Length && char.IsDigit(s[i])) i++; }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E')) { i++; if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++; if (i >= s.Length || !char.IsDigit(s[i])) throw new FormatException("JSON 指数部分缺少数字（位置 " + start + "）"); while (i < s.Length && char.IsDigit(s[i])) i++; }
            string raw = s.Substring(start, i - start);
            double d;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d) || double.IsNaN(d) || double.IsInfinity(d))
                throw new FormatException("JSON 非法数字 '" + raw + "'");
            return d;
        }

        static void Expect(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                throw new FormatException("JSON 期望 " + word + "（位置 " + i + "）");
            i += word.Length;
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') i++;
                else break;
            }
        }

        // ---------------- 取值助手 ----------------

        public static Dictionary<string, object> Obj(object o)
        {
            Dictionary<string, object> m = o as Dictionary<string, object>;
            return m ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }

        public static List<object> Arr(Dictionary<string, object> o, string key)
        {
            if (o == null) return new List<object>();
            object v;
            if (!o.TryGetValue(key, out v)) return new List<object>();
            List<object> l = v as List<object>;
            return l ?? new List<object>();
        }

        public static string Str(Dictionary<string, object> o, string key, string def)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return def;
            return v as string ?? v.ToString();
        }

        public static bool Bool(Dictionary<string, object> o, string key, bool def)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            return Str(o, key, "").Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public static int Int(Dictionary<string, object> o, string key, int def)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return def;
            if (v is double) return (int)Math.Round((double)v);
            int n;
            return int.TryParse(Str(o, key, ""), out n) ? n : def;
        }

        public static DateTime Date(Dictionary<string, object> o, string key, DateTime def)
        {
            string s = Str(o, key, "");
            DateTime d;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d)) return d;
            if (DateTime.TryParse(s, out d)) return d;
            return def;
        }

        // ---------------- 写 ----------------

        public static string Quote(string s)
        {
            if (s == null) return "null";
            StringBuilder sb = new StringBuilder(s.Length + 8);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>把带引号的 JSON 字符串字面量还原成实际文本；不是完整字面量时原样返回。</summary>
        public static string Unquote(string quoted)
        {
            if (quoted == null) return null;
            if (quoted.Length < 2 || quoted[0] != '"' || quoted[quoted.Length - 1] != '"') return quoted;
            StringBuilder sb = new StringBuilder(quoted.Length);
            int last = quoted.Length - 1;   // 闭引号下标
            for (int i = 1; i < last; i++)
            {
                char c = quoted[i];
                if (c != '\\') { sb.Append(c); continue; }
                if (i + 1 >= last) { sb.Append('\\'); break; }
                char d = quoted[++i];
                switch (d)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        int code;
                        if (i + 4 < last &&
                            int.TryParse(quoted.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            sb.Append((char)code);
                            i += 4;
                        }
                        else
                        {
                            sb.Append('\\').Append('u');
                        }
                        break;
                    default:
                        sb.Append('\\').Append(d);
                        break;
                }
            }
            return sb.ToString();
        }

        public static string Num(double d)
        {
            if (Math.Abs(d - Math.Round(d)) < 0.0000001) return ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture);
            return d.ToString("0.####", CultureInfo.InvariantCulture);
        }

        public static string DateStr(DateTime d)
        {
            return Quote(d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>带缩进的 JSON 构造器，写出来的文件人眼可读、可手改。</summary>
    internal sealed class JsonWriter
    {
        readonly StringBuilder sb = new StringBuilder(4096);
        readonly bool compact;
        int depth;
        bool needComma;

        public JsonWriter() { }

        /// <summary>compact=true 时输出单行紧凑 JSON（备份文件用，省空间）。</summary>
        public JsonWriter(bool compact) { this.compact = compact; }

        void Indent()
        {
            if (compact) return;
            sb.Append('\n');
            for (int i = 0; i < depth; i++) sb.Append("  ");
        }

        void Pre()
        {
            if (needComma) sb.Append(',');
            needComma = false;
        }

        public JsonWriter BeginObject(string key)
        {
            Pre(); Indent();
            if (key != null) sb.Append(Json.Quote(key)).Append(": ");
            sb.Append('{');
            depth++; needComma = false;
            return this;
        }

        public JsonWriter EndObject()
        {
            depth--; 
            if (needComma) Indent();
            sb.Append('}');
            needComma = true;
            return this;
        }

        public JsonWriter BeginArray(string key)
        {
            Pre(); Indent();
            if (key != null) sb.Append(Json.Quote(key)).Append(": ");
            sb.Append('[');
            depth++; needComma = false;
            return this;
        }

        public JsonWriter EndArray()
        {
            depth--;
            if (needComma) Indent();
            sb.Append(']');
            needComma = true;
            return this;
        }

        /// <summary>数组里的裸值（没有 key），只在 BeginArray/EndArray 之间用。</summary>
        public JsonWriter Val(string v)
        {
            Pre(); Indent();
            sb.Append(Json.Quote(v ?? ""));
            needComma = true;
            return this;
        }

        public JsonWriter Str(string key, string v)
        {
            Pre(); Indent();
            sb.Append(Json.Quote(key)).Append(": ").Append(Json.Quote(v ?? ""));
            needComma = true;
            return this;
        }

        public JsonWriter Bool(string key, bool v)
        {
            Pre(); Indent();
            sb.Append(Json.Quote(key)).Append(": ").Append(v ? "true" : "false");
            needComma = true;
            return this;
        }

        public JsonWriter Int(string key, int v)
        {
            Pre(); Indent();
            sb.Append(Json.Quote(key)).Append(": ").Append(v.ToString(CultureInfo.InvariantCulture));
            needComma = true;
            return this;
        }

        public JsonWriter Date(string key, DateTime v)
        {
            Pre(); Indent();
            sb.Append(Json.Quote(key)).Append(": ").Append(Json.DateStr(v));
            needComma = true;
            return this;
        }

        public override string ToString() { return compact ? sb.ToString() : sb.ToString() + "\n"; }
    }
}
