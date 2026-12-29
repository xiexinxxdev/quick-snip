
namespace QuickSnip
{
    /// <summary>
    /// 双击选词规则（左右两侧共用）。. / : # _ 以及字母数字中文都算“词内”，
    /// 引号、逗号、空格、括号、中文标点都是边界 —— 这样 "json.url" 整段、https://x 整段都能一次选中，
    /// 双击「你好，世界。」只选中词，不会把整句和标点一起选中。
    /// </summary>
    public static class WordSel
    {
        public static bool IsWordChar(char c)
        {
            if (c >= 'a' && c <= 'z') return true;
            if (c >= 'A' && c <= 'Z') return true;
            if (c >= '0' && c <= '9') return true;
            if (c == '_' || c == '.' || c == '/' || c == ':' || c == '#') return true;
            if (c >= 0x2E80)
            {
                // 中文标点、全角标点和兼容形式标点同样是边界；只把表意文字/假名/谚文等当成词内字符
                if (c >= 0x3000 && c <= 0x303F) return false;
                if (c >= 0xFE30 && c <= 0xFE4F) return false;
                if ((c >= 0xFF01 && c <= 0xFF0F) || (c >= 0xFF1A && c <= 0xFF20)
                    || (c >= 0xFF3B && c <= 0xFF40) || (c >= 0xFF5B && c <= 0xFF65)) return false;
                return true;
            }
            return false;
        }

        /// <summary>从 index 向两侧扩出词边界；index 不在词内时返回 false。</summary>
        public static bool Expand(string s, int index, out int a, out int b)
        {
            a = b = index;
            if (s == null || index < 0 || index >= s.Length) return false;
            if (!IsWordChar(s[index]))
            {
                // 点在引号上时，往里挪一格再试
                if (index + 1 < s.Length && IsWordChar(s[index + 1])) index++;
                else if (index - 1 >= 0 && IsWordChar(s[index - 1])) index--;
                else return false;
            }
            a = index; b = index + 1;
            while (a > 0 && IsWordChar(s[a - 1])) a--;
            while (b < s.Length && IsWordChar(s[b])) b++;
            return b > a;
        }
    }
}
