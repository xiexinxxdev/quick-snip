using System;
using System.Windows.Forms;

namespace QuickSnip
{
    public static class Hotkeys
    {
        public static string Format(Keys mods, Keys key)
        {
            string k = KeyName(key);
            if (k == null) return null;
            string s = "";
            if ((mods & Keys.Control) == Keys.Control) s += "Ctrl+";
            if ((mods & Keys.Alt) == Keys.Alt) s += "Alt+";
            if ((mods & Keys.Shift) == Keys.Shift) s += "Shift+";
            if (s.Length == 0) return null;   // 裸键注册了也不生效，干脆不收

            return s + k;
        }

        public static string KeyName(Keys key)
        {
            if (key >= Keys.A && key <= Keys.Z) return key.ToString();
            if (key >= Keys.D0 && key <= Keys.D9) return ((int)key - (int)Keys.D0).ToString();
            if (key >= Keys.F1 && key <= Keys.F12) return key.ToString();
            if (key == Keys.Space) return "Space";
            if (key == Keys.Oemtilde) return "`";
            if (key == Keys.OemMinus) return "-";
            if (key == Keys.Oemplus) return "=";
            if (key == Keys.OemOpenBrackets) return "[";
            if (key == Keys.OemCloseBrackets) return "]";
            if (key == Keys.OemSemicolon) return ";";
            if (key == Keys.OemQuotes) return "'";
            if (key == Keys.Oemcomma) return ",";
            if (key == Keys.OemPeriod) return ".";
            if (key == Keys.OemQuestion) return "/";
            return null;
        }

        /// <summary>两个热键字符串是否表示同一个组合键（忽略大小写、空格与修饰键顺序；无法解析时退回文本比较）。</summary>
        public static bool Same(string a, string b)
        {
            a = (a ?? "").Trim();
            b = (b ?? "").Trim();
            if (a.Length == 0 || b.Length == 0) return a.Length == 0 && b.Length == 0;
            uint modsA, vkA, modsB, vkB;
            bool okA = Parse(a, out modsA, out vkA);
            bool okB = Parse(b, out modsB, out vkB);
            if (okA && okB) return modsA == modsB && vkA == vkB;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>软件内置搜索快捷键（Ctrl+K 全局搜索 / Ctrl+F 当前页搜索）只在主窗口内生效，不能注册为系统全局热键。</summary>
        public static bool IsBuiltinSearchKey(string s)
        {
            return Same(s, "Ctrl+K") || Same(s, "Ctrl+F");
        }

        public static bool Parse(string s, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrEmpty(s)) return false;
            string[] parts = s.Split('+');
            bool hasKey = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                string low = p.ToLowerInvariant();
                if (low == "ctrl" || low == "control") { mods |= Win.MOD_CONTROL; continue; }
                if (low == "alt") { mods |= Win.MOD_ALT; continue; }
                if (low == "shift") { mods |= Win.MOD_SHIFT; continue; }
                if (low == "win") { mods |= Win.MOD_WIN; continue; }
                uint v;
                if (!KeyCode(p, out v)) return false;
                // 一个组合键只能有一个主键；"Ctrl+A+B" 不能静默解析成 Ctrl+B
                if (hasKey) return false;
                hasKey = true;
                vk = v;
            }
            return hasKey && mods != 0;
        }

        static bool KeyCode(string name, out uint vk)
        {
            vk = 0;
            if (name.Length == 1)
            {
                char c = char.ToUpperInvariant(name[0]);
                if (c >= 'A' && c <= 'Z') { vk = (uint)c; return true; }
                if (c >= '0' && c <= '9') { vk = (uint)c; return true; }
                switch (c)
                {
                    case '`': vk = 0xC0; return true;
                    case '-': vk = 0xBD; return true;
                    case '=': vk = 0xBB; return true;
                    case '[': vk = 0xDB; return true;
                    case ']': vk = 0xDD; return true;
                    case ';': vk = 0xBA; return true;
                    case '\'': vk = 0xDE; return true;
                    case ',': vk = 0xBC; return true;
                    case '.': vk = 0xBE; return true;
                    case '/': vk = 0xBF; return true;
                }
                return false;
            }
            if (name.Equals("Space", StringComparison.OrdinalIgnoreCase)) { vk = 0x20; return true; }
            if (name.Length >= 2 && (name[0] == 'F' || name[0] == 'f'))
            {
                int n;
                if (int.TryParse(name.Substring(1), out n) && n >= 1 && n <= 12)
                {
                    vk = (uint)(0x6F + n);
                    return true;
                }
            }
            return false;
        }
    }
}
