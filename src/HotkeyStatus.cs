using System;
using System.Collections.Generic;

namespace QuickSnip
{
    /// <summary>页面全局热键的注册状态。</summary>
    public enum HotkeyState
    {
        Unknown,
        Registered,
        Busy,
        Reserved,
        Fallback,
        ParseError,
        Disabled,
        Unset,
        Failed
    }

    /// <summary>单个页面全局热键的状态快照：请求键、实际生效键、原因和推荐替代键。</summary>
    public sealed class PageHotkeyStatus
    {
        public string Key = "";
        public string RequestedKey = "";
        public string EffectiveKey = "";
        public HotkeyState State;
        public string Message = "";
        public List<string> Suggestions = new List<string>();

        public bool HasProblem
        {
            get
            {
                return State == HotkeyState.Busy || State == HotkeyState.Reserved || State == HotkeyState.Failed || State == HotkeyState.ParseError;
            }
        }
    }

    /// <summary>热键冲突时的推荐替代键：避开当前键、已占用键，并在可探测时避开被其它程序占用的组合。</summary>
    public static class HotkeyAdvisor
    {
        static readonly string[] Pool = new string[]
        {
            "Ctrl+Alt+X", "Ctrl+Alt+K", "Ctrl+Alt+U", "Ctrl+Alt+Q", "Ctrl+Alt+W",
            "Ctrl+Shift+Space", "Alt+Shift+V", "Ctrl+Alt+Z",
            "Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+3"
        };

        public static List<string> Recommend(string current, IList<string> taken, Func<string, bool> isFree, int max)
        {
            List<string> result = new List<string>();
            List<string> candidates = BuildCandidates(current);
            for (int i = 0; i < candidates.Count && result.Count < max; i++)
            {
                string c = candidates[i];
                uint mods, vk;
                if (string.IsNullOrEmpty(c) || !Hotkeys.Parse(c, out mods, out vk)) continue;
                if (Hotkeys.IsBuiltinSearchKey(c)) continue;
                if (!string.IsNullOrEmpty(current) && Hotkeys.Same(c, current)) continue;
                if (taken != null)
                {
                    bool used = false;
                    for (int k = 0; k < taken.Count; k++)
                    {
                        if (Hotkeys.Same(c, taken[k])) { used = true; break; }
                    }
                    if (used) continue;
                }
                bool dup = false;
                for (int k = 0; k < result.Count; k++)
                    if (Hotkeys.Same(c, result[k])) { dup = true; break; }
                if (dup) continue;
                if (isFree != null)
                {
                    bool free = false;
                    try { free = isFree(c); } catch { free = false; }
                    if (!free) continue;
                }
                result.Add(c);
            }
            return result;
        }

        /// <summary>只有原键带 Ctrl+Alt 时才保留修饰键换主键；单修饰键（如 Ctrl+X/Ctrl+V）是通用编辑键，不能推荐。</summary>
        static List<string> BuildCandidates(string current)
        {
            List<string> list = new List<string>();
            uint mods, vk;
            if (!string.IsNullOrEmpty(current) && Hotkeys.Parse(current, out mods, out vk)
                && (mods & Win.MOD_CONTROL) != 0 && (mods & Win.MOD_ALT) != 0)
            {
                string prefix = "";
                if ((mods & Win.MOD_CONTROL) != 0) prefix += "Ctrl+";
                if ((mods & Win.MOD_ALT) != 0) prefix += "Alt+";
                if ((mods & Win.MOD_SHIFT) != 0) prefix += "Shift+";
                if ((mods & Win.MOD_WIN) != 0) prefix += "Win+";
                bool letter = vk >= 'A' && vk <= 'Z';
                bool digit = vk >= '0' && vk <= '9';
                if (letter)
                {
                    char[] letters = new char[] { 'X', 'K', 'U', 'Q', 'W', 'Z', 'P', 'L' };
                    for (int i = 0; i < letters.Length; i++)
                        if (letters[i] != (char)vk) list.Add(prefix + letters[i]);
                }
                else if (digit)
                {
                    for (int i = 1; i <= 5; i++)
                        if (i != (int)(vk - '0')) list.Add(prefix + i);
                }
            }
            for (int i = 0; i < Pool.Length; i++) list.Add(Pool[i]);
            return list;
        }
    }
}