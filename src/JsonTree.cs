using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>JSON 节点：对象 / 数组 / 字符串 / 数字 / true|false / null。</summary>
    public class JNode
    {
        public const int Obj = 0, Arr = 1, Str = 2, Num = 3, Bool = 4, Null = 5;

        public int Kind;
        public string Key;           // 父容器的键名，根节点为 null
        public string Raw;           // 基本类型的原始文本（含引号）
        public List<JNode> Kids;     // 对象/数组的子节点
        public List<string> Keys;    // 对象每个子节点的键名
        public bool Collapsed;

        public bool IsContainer { get { return Kind == Obj || Kind == Arr; } }
        public int Count { get { return Kids == null ? 0 : Kids.Count; } }

        public string Bracket { get { return Kind == Obj ? "{" : "["; } }
        public string BracketEnd { get { return Kind == Obj ? "}" : "]"; } }
    }

    public class JsonError : Exception
    {
        public int Pos;
        public JsonError(int pos, string msg) : base(msg) { Pos = pos; }
    }

    /// <summary>把 JSON 文本解析成节点树（保留字符串/数字的原始写法）。</summary>
    public static class JsonParse
    {
        const int MaxDepth = 200;

        public static JNode Parse(string s, out string error)
        {
            error = null;
            if (s == null) s = "";
            int i = 0;
            try
            {
                SkipWs(s, ref i);
                if (i >= s.Length) { error = "内容为空。"; return null; }
                JNode n = ReadValue(s, ref i, 0);
                SkipWs(s, ref i);
                if (i < s.Length) throw new JsonError(i, "结构后面还有多余的内容");
                return n;
            }
            catch (JsonError e)
            {
                error = "第 " + LineOf(s, e.Pos) + " 行：" + e.Message;
                return null;
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                // 从带 UTF-8 BOM 的文件里复制出来的 JSON 很常见，BOM 当空白跳过，
                // 与通用 Json.SkipWs / Store.FromText 保持一致。
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') i++;
                else break;
            }
        }

        static JNode ReadValue(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new JsonError(i, "嵌套太深了");
            if (i >= s.Length) throw new JsonError(i, "内容意外结束");
            char c = s[i];
            if (c == '{') return ReadObject(s, ref i, depth);
            if (c == '[') return ReadArray(s, ref i, depth);
            if (c == '"') return new JNode { Kind = JNode.Str, Raw = ReadString(s, ref i) };
            if (c == 't' || c == 'f') return new JNode { Kind = JNode.Bool, Raw = ReadLiteral(s, ref i) };
            if (c == 'n') return new JNode { Kind = JNode.Null, Raw = ReadLiteral(s, ref i) };
            if (c == '-' || (c >= '0' && c <= '9')) return new JNode { Kind = JNode.Num, Raw = ReadNumber(s, ref i) };
            throw new JsonError(i, "这里不该出现 '" + c + "'");
        }

        static JNode ReadObject(string s, ref int i, int depth)
        {
            JNode n = new JNode { Kind = JNode.Obj, Kids = new List<JNode>(), Keys = new List<string>() };
            i++; // {
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return n; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new JsonError(i, "对象的键必须用双引号包起来");
                string k = ReadString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new JsonError(i, "键后面缺少冒号");
                i++;
                SkipWs(s, ref i);
                JNode v = ReadValue(s, ref i, depth + 1);
                v.Key = k;
                n.Keys.Add(k);
                n.Kids.Add(v);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; break; }
                throw new JsonError(i, "对象缺少 } 或者多余的内容");
            }
            return n;
        }

        static JNode ReadArray(string s, ref int i, int depth)
        {
            JNode n = new JNode { Kind = JNode.Arr, Kids = new List<JNode>(), Keys = new List<string>() };
            i++; // [
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return n; }
            int index = 0;
            while (true)
            {
                SkipWs(s, ref i);
                JNode v = ReadValue(s, ref i, depth + 1);
                n.Kids.Add(v);
                n.Keys.Add(null);
                index++;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; break; }
                throw new JsonError(i, "数组缺少 ] 或者多余的内容");
            }
            return n;
        }

        static string ReadString(string s, ref int i)
        {
            int start = i;
            i++; // "
            while (i < s.Length)
            {
                char c = s[i];
                if (c < 0x20) throw new JsonError(i, "字符串里有未转义的控制字符");
                if (c == '\\')
                {
                    if (i + 1 >= s.Length) throw new JsonError(i, "转义符后内容意外结束");
                    char esc = s[i + 1];
                    if (esc == '"' || esc == '\\' || esc == '/' || esc == 'b' || esc == 'f' ||
                        esc == 'n' || esc == 'r' || esc == 't')
                    {
                        i += 2;
                        continue;
                    }
                    if (esc == 'u')
                    {
                        if (i + 6 > s.Length) throw new JsonError(i, "Unicode 转义需要 4 位十六进制数");
                        for (int k = i + 2; k < i + 6; k++)
                        {
                            char h = s[k];
                            bool ok = (h >= '0' && h <= '9') || (h >= 'a' && h <= 'f') || (h >= 'A' && h <= 'F');
                            if (!ok) throw new JsonError(i, "Unicode 转义需要 4 位十六进制数");
                        }
                        i += 6;
                        continue;
                    }
                    throw new JsonError(i, "无效的转义字符 \\" + esc);
                }
                if (c == '"') { i++; return s.Substring(start, i - start); }
                i++;
            }
            throw new JsonError(start, "字符串没有结束的双引号");
        }

        static string ReadLiteral(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && char.IsLetter(s[i])) i++;
            string w = s.Substring(start, i - start);
            if (w != "true" && w != "false" && w != "null") throw new JsonError(start, "无法识别的字面量 " + w);
            return w;
        }

        static string ReadNumber(string s, ref int i)
        {
            // 按 JSON 规范逐段校验（和 Json.cs 里数据解析的 ParseNumber 一致）：
            // 以前是把 - . e E + - 和数字一路吞到底，{"a": -} / {"a": 1.2.3} / {"a": 01} / {"a": 1e}
            // 都会被当成“合法 JSON”通过校验并排版。
            int start = i;
            if (s[i] == '-') i++;
            if (i >= s.Length) throw new JsonError(start, "数字不完整");
            if (s[i] == '0')
            {
                i++;
                if (i < s.Length && s[i] >= '0' && s[i] <= '9') throw new JsonError(start, "数字不能有前导零");
            }
            else if (s[i] >= '1' && s[i] <= '9')
            {
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            else throw new JsonError(start, "数字格式不对");
            if (i < s.Length && s[i] == '.')
            {
                i++;
                if (i >= s.Length || s[i] < '0' || s[i] > '9') throw new JsonError(start, "数字小数点后缺少数字");
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                if (i >= s.Length || s[i] < '0' || s[i] > '9') throw new JsonError(start, "数字指数部分缺少数字");
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            return s.Substring(start, i - start);
        }

        static int LineOf(string s, int pos)
        {
            int line = 1;
            for (int i = 0; i < pos && i < s.Length; i++) if (s[i] == '\n') line++;
            return line;
        }

        /// <summary>
        /// 去掉对象里重复的键（递归）。同名键保留最后一个值，和主流 JSON 解析器的行为一致：
        /// 字符串键按解码后的文本比较（"a\u0062" 与 "ab" 视为同一个键），区分大小写。
        /// 返回被去掉的键值对数量（含被丢弃子树里的重复键，先递归后合并，计数才准）。
        /// </summary>
        public static int DedupeKeys(JNode n)
        {
            if (n == null || !n.IsContainer || n.Kids == null) return 0;
            int removed = 0;
            // 先处理子节点：被丢掉的键值对里也可能有重复键，先数进去，提示里的数字才是真实去掉的数量
            for (int i = 0; i < n.Kids.Count; i++) removed += DedupeKeys(n.Kids[i]);
            if (n.Kind == JNode.Obj && n.Keys != null && n.Kids.Count > 1)
            {
                int cnt = Math.Min(n.Keys.Count, n.Kids.Count);
                Dictionary<string, int> last = new Dictionary<string, int>(cnt, StringComparer.Ordinal);
                for (int i = 0; i < cnt; i++) last[Json.Unquote(n.Keys[i])] = i;
                if (last.Count != cnt)
                {
                    List<JNode> kids = new List<JNode>(last.Count);
                    List<string> keys = new List<string>(last.Count);
                    for (int i = 0; i < cnt; i++)
                    {
                        if (last[Json.Unquote(n.Keys[i])] != i) { removed++; continue; }
                        kids.Add(n.Kids[i]);
                        keys.Add(n.Keys[i]);
                    }
                    n.Kids = kids;
                    n.Keys = keys;
                }
            }
            return removed;
        }

        /// <summary>把某个节点序列化回文本（用于“复制这个节点”）。</summary>
        public static string Serialize(JNode n, int indentUnit)
        {
            if (n == null) return "";
            StringBuilder sb = new StringBuilder();
            Write(sb, n, 0, indentUnit, false);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, JNode n, int depth, int unit, bool inline)
        {
            if (!n.IsContainer)
            {
                sb.Append(n.Raw);
                return;
            }
            string pad = new string(' ', depth * unit);
            string pad2 = new string(' ', (depth + 1) * unit);
            sb.Append(n.Bracket);
            if (n.Count == 0)
            {
                sb.Append(n.BracketEnd);
                return;
            }
            if (inline)
            {
                for (int i = 0; i < n.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    if (n.Kind == JNode.Obj) { sb.Append(Quote(n.Keys[i])); sb.Append(": "); }
                    Write(sb, n.Kids[i], 0, unit, true);
                }
                sb.Append(n.BracketEnd);
                return;
            }
            sb.Append("\r\n");
            for (int i = 0; i < n.Count; i++)
            {
                sb.Append(pad2);
                if (n.Kind == JNode.Obj) { sb.Append(Quote(n.Keys[i])); sb.Append(": "); }
                Write(sb, n.Kids[i], depth + 1, unit, false);
                if (i < n.Count - 1) sb.Append(',');
                sb.Append("\r\n");
            }
            sb.Append(pad);
            sb.Append(n.BracketEnd);
        }

        // 注意：Keys 里存的是 ReadString 的原始片段，本身已经带了首尾引号，
        // 这里千万不能再包一层，否则输出会变成 ""base""。
        static string Quote(string k)
        {
            if (k == null) return "\"\"";
            if (k.Length >= 2 && k[0] == '"' && k[k.Length - 1] == '"') return k;
            return "\"" + k + "\"";
        }
    }

    /// <summary>可折叠的 JSON 树视图：点三角折叠/展开，上下键选择，Ctrl+C 复制选中节点。</summary>
    public class JsonTree : Control
    {
        class Line
        {
            public JNode Node;
            public int Depth;
            public int Type;      // 0=容器开始 1=容器结束 2=基本值
            public bool Last;     // 同级最后一个（决定逗号）
            public string Text;   // 折行后的这一段文字（Type=4 为续行内容；Type=2 为首段内容）
            public int X;         // 续行的起始 X（与值对齐）
        }

        JNode root;
        int gen;   // 每次换树/清空 +1：编辑框靠它发现“我正在改的节点已经不在树里了”
        /// <summary>当前树的代次，SetRoot/Clear 时递增。</summary>
        public int Generation { get { return gen; } }
        List<Line> lines = new List<Line>();
        /// <summary>未折行的原始行；Wrap() 每次从它出发，所以窗口变宽变窄都能重新折。</summary>
        List<Line> rawLines = new List<Line>();
        bool showNums;
        Font fontSmall;
        Font fontMain;

        /// <summary>是否在左侧显示行号。</summary>
        public bool ShowLineNumbers
        {
            get { return showNums; }
            set { if (showNums != value) { showNums = value; Invalidate(); } }
        }

        /// <summary>行号栏宽度（0 表示不显示）。</summary>
        int Gutter { get { return showNums ? Theme.Px(40) : 0; } }
        int scroll, sel = -1;
        int rowH, indentW;
        // 键名在同一个文档里高度重复（id/name/ok…），逐行 MeasureText 是 SetRoot 卡顿的主因
        readonly Dictionary<string, int> keyWidthCache = new Dictionary<string, int>();
        int advAscii = -1;
        double fastAsciiW = -1, fastWideW = -1;
        /// <summary>等宽字体下一个 ASCII 字符的宽度（Consolas 下恒定，用来给超长行估上限）。</summary>
        int AsciiAdvance()
        {
            if (advAscii < 0)
            {
                int w = TextRenderer.MeasureText("0000000000", Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                advAscii = Math.Max(1, w / 10);
            }
            return advAscii;
        }

        /// <summary>超长字符串折行用的字宽估算：用 100 个字符的平均宽度抵掉 GDI 尾部留白，避免折行比实际短一截。</summary>
        double FastAsciiWidth()
        {
            if (fastAsciiW < 0)
            {
                int w = TextRenderer.MeasureText("0000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000",
                    Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                fastAsciiW = Math.Max(1.0, w / 100.0);
            }
            return fastAsciiW;
        }

        double FastWideWidth()
        {
            if (fastWideW < 0)
            {
                int w = TextRenderer.MeasureText("中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中中",
                    Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                fastWideW = Math.Max(FastAsciiWidth(), w / 50.0);
            }
            return fastWideW;
        }

        // 搜索：命中的行号 + 当前命中序号
        string searchText = "";
        List<int> hits = new List<int>();
        int hitIndex = -1;
        // 当前命中的锚点（所在节点 + 该节点内第几个命中）：折叠/重排/缩放后用来找回原命中
        JNode hitAnchorNode;
        int hitAnchorOrdinal;

        public event EventHandler SelectionChanged;
        /// <summary>滚动了竖直偏移（编辑框要跟着收起）。</summary>
        public event EventHandler Scrolled;

        public JsonTree()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            try
            {
                fontMain = new Font("Consolas", 10.5f);
                if (fontMain.Name.IndexOf("Consolas", StringComparison.OrdinalIgnoreCase) < 0) { fontMain.Dispose(); fontMain = new Font("Courier New", 10.5f); }
                Font = fontMain;
            }
            catch { fontMain = Font; }
            TabStop = true;
            rowH = Theme.Px(21);
            indentW = Theme.Px(15);
            fontSmall = new Font(fontMain != null ? fontMain.FontFamily : Font.FontFamily, 8.6f);
            vbar = new VScrollBar();
            vbar.Visible = false;
            vbar.Width = Theme.Px(15);
            vbar.SmallChange = 1;
            vbar.ValueChanged += delegate
            {
                int pos = VBarValueToScroll(vbar.Value);
                int max = MaxScroll;
                if (pos > max) pos = max;
                if (pos < 0) pos = 0;
                if (!syncVBar && scroll != pos)
                {
                    scroll = pos;
                    if (Scrolled != null) Scrolled(this, EventArgs.Empty);
                    Invalidate();
                }
            };
            Controls.Add(vbar);
        }

        public void SetNodeText(JNode n, string text)
        {
            if (n == null) return;
            n.Raw = text;
            Rebuild();
            Invalidate();
        }

        public void SetRoot(JNode r)
        {
            gen++;
            compact = null;
            compactStarts.Clear();
            compactLens.Clear();
            compactHits.Clear();
            compactHitIndex = -1;
            root = r;
            sel = -1;
            scroll = 0;
            // 换了一份文档：搜索词若还留着，命中从第一条重新开始
            hitIndex = -1;
            hitAnchorNode = null;
            hitAnchorOrdinal = 0;
            Rebuild();
            Invalidate();
        }

        public void Clear()
        {
            // 压缩视图与"双击复制的 token"都还指向旧文档，清空时必须一起复位，
            // 否则清空后右侧还显示上一次压缩成一行的那串 JSON，Ctrl+C 也还是旧内容。
            gen++;
            compact = null;
            compactStarts.Clear();
            compactLens.Clear();
            compactHits.Clear();
            compactHitIndex = -1;
            ClearToken();
            root = null;
            sel = -1;
            scroll = 0;
            Rebuild();
            SyncVBar();
            Invalidate();
        }

        public bool HasRoot { get { return root != null; } }
        /// <summary>树节点被展开/折叠后触发，用于同步“全部折叠/展开”按钮状态。</summary>
        public event EventHandler FoldChanged;
        public event Action<JNode, Rectangle> ValueActivated;
        public event Action<JNode, Rectangle> KeyActivated;
        public JNode Root { get { return root; } }
        /// <summary>RenameKey 失败时给界面用的原因（成功或非改名原因为 null）。</summary>
        public string LastRenameError;

        string compact;   // 压缩成一行后的展示文本（非 null 时右侧只显示这一行）
        // 压缩视图按当前宽度折行后的每行起点/长度；单独缓存，滚动时不再重排整串。
        List<int> compactStarts = new List<int>();
        List<int> compactLens = new List<int>();
        // 压缩视图下的搜索命中：存命中的起始字符下标（不是行号），滚动/重绘都按字符区间处理。
        List<int> compactHits = new List<int>();
        int compactHitIndex = -1;

        int CompactTop { get { return Theme.Px(10); } }
        int CompactLeft { get { return Theme.Px(14); } }
        /// <summary>压缩视图可用文字宽度；固定预留滚动条宽度，避免滚动条出现/消失时反复重排。</summary>
        int CompactTextWidth
        {
            get
            {
                int sb = (vbar != null ? vbar.Width : 0) + Theme.Px(2);
                return Math.Max(Theme.Px(20), Width - CompactLeft - Theme.Px(14) - sb);
            }
        }
        int CompactContentHeight
        {
            get { return compactStarts.Count * rowH + CompactTop * 2; }
        }

        bool keepEscape = true;
        /// <summary>字符串值是否保留 \n 等转义显示；false 时按真实换行展开成多行（只改显示，不改数据）。</summary>
        public bool KeepEscape
        {
            get { return keepEscape; }
            set
            {
                if (keepEscape == value) return;
                keepEscape = value;
                sel = -1;
                scroll = 0;
                Rebuild();
                Invalidate();
            }
        }
        public bool IsCompact { get { return compact != null; } }
        /// <summary>压缩后显示的那一行文本（未压缩时为 null）。</summary>
        public string CompactText { get { return compact; } }
        public void SetCompact(string text)
        {
            compact = text;
            scroll = 0;
            BuildCompactLayout();
            if (searchText.Length > 0) RecountCompactHits(true);
            else { compactHits.Clear(); compactHitIndex = -1; }
            SyncVBar();
            Invalidate();
        }
        public void ClearCompact()
        {
            if (compact != null)
            {
                compact = null;
                compactStarts.Clear();
                compactLens.Clear();
                compactHits.Clear();
                compactHitIndex = -1;
                scroll = 0;
                if (searchText.Length > 0) RecountHits(true);
                else { hits.Clear(); hitIndex = -1; hitAnchorNode = null; hitAnchorOrdinal = 0; }
                SyncVBar();
                Invalidate();
            }
        }

        /// <summary>是否还有展开着的容器（用来决定“展开/折叠”按钮显示什么）。</summary>
        public bool HasExpanded
        {
            get { return root != null && AnyOpen(root); }
        }

        // 判断“还有没有展开着的容器”：根节点也要算进去，
        // 否则根对象里全是基本值时会被误判成“已全部折叠”，点“折叠”反而执行了展开。
        // 已折叠节点内部的子节点不可见，不能递归进去把按钮误判为“还有展开项”。
        static bool AnyOpen(JNode n)
        {
            if (n == null || !n.IsContainer) return false;
            if (n.Collapsed) return false;
            return n.Count > 0;
        }

        /// <summary>全部展开后的文本（复制结果用）。</summary>
        public string FullText()
        {
            if (root == null) return "";
            return JsonParse.Serialize(root, 2);
        }

        public int TotalLines { get { return lines.Count; } }

        /// <summary>当前搜索词（空串表示没在搜索）。</summary>
        public string SearchText
        {
            get { return searchText; }
            set
            {
                string q = value ?? "";
                if (q == searchText) return;
                searchText = q;
                if (compact != null)
                {
                    // 压缩视图用字符位置记录命中；底层的普通树命中先清掉，退出压缩后重算
                    hits.Clear();
                    hitIndex = -1;
                    hitAnchorNode = null;
                    hitAnchorOrdinal = 0;
                    RecountCompactHits(true);
                }
                else
                {
                    compactHits.Clear();
                    compactHitIndex = -1;
                    RecountHits(true);
                }
            }
        }

        /// <summary>命中总数。</summary>
        public int HitCount { get { return compact != null ? compactHits.Count : hits.Count; } }
        /// <summary>当前命中是第几个（1 起，0 表示没有）。</summary>
        public int HitIndex
        {
            get
            {
                if (compact != null) return compactHits.Count == 0 ? 0 : compactHitIndex + 1;
                return hits.Count == 0 ? 0 : hitIndex + 1;
            }
        }

        /// <summary>跳到下一个（dir=-1 上一个）命中，返回序号。</summary>
        public int HitNext(int dir)
        {
            if (compact != null)
            {
                if (compactHits.Count == 0) return 0;
                compactHitIndex = (compactHitIndex + (dir < 0 ? compactHits.Count - 1 : 1)) % compactHits.Count;
                ScrollToCompactHit(compactHitIndex);
                Invalidate();
                return compactHitIndex + 1;
            }
            if (hits.Count == 0) return 0;
            hitIndex = (hitIndex + (dir < 0 ? hits.Count - 1 : 1)) % hits.Count;
            CaptureHitAnchor();
            ScrollToLine(hits[hitIndex]);
            Invalidate();
            return hitIndex + 1;
        }

        void CaptureHitAnchor()
        {
            hitAnchorNode = null;
            hitAnchorOrdinal = 0;
            if (hitIndex < 0 || hitIndex >= hits.Count) return;
            int line = hits[hitIndex];
            if (line < 0 || line >= lines.Count) return;
            JNode node = lines[line].Node;
            if (node == null) return;
            hitAnchorNode = node;
            int ord = 0;
            for (int h = 0; h < hitIndex; h++)
            {
                int hl = hits[h];
                if (hl >= 0 && hl < lines.Count && object.ReferenceEquals(lines[hl].Node, node)) ord++;
            }
            hitAnchorOrdinal = ord;
        }

        static int CountMatches(string text, string lowerKey)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(lowerKey)) return 0;
            int n = 0, pos = 0;
            while (pos <= text.Length - lowerKey.Length)
            {
                int idx = text.IndexOf(lowerKey, pos, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) break;
                n++;
                pos = idx + lowerKey.Length;
            }
            return n;
        }

        void RecountHits(bool resetToFirst)
        {
            int oldIndex = resetToFirst ? -1 : hitIndex;
            JNode anchorNode = resetToFirst ? null : hitAnchorNode;
            int anchorOrdinal = resetToFirst ? 0 : hitAnchorOrdinal;
            hits.Clear();
            hitIndex = -1;
            hitAnchorNode = null;
            hitAnchorOrdinal = 0;
            if (searchText.Length > 0 && lines.Count > 0)
            {
                string k = searchText.ToLowerInvariant();
                for (int i = 0; i < lines.Count; i++)
                {
                    Line ln = lines[i];
                    if (ln.Node == null) continue;
                    // 只按「实际画出来的文字」计数：一个长值折成 8 行时，
                    // Node.Raw 在这 8 行里都存在，按 Raw 比会把同一处命中算 8 次。
                    int n = 0;
                    if ((ln.Type == 0 || ln.Type == 2) && ln.Node.Key != null)
                        n += CountMatches(ln.Node.Key, k);
                    if (ln.Type == 2)
                        n += CountMatches(ln.Text != null ? ln.Text : ln.Node.Raw, k);
                    else if (ln.Type == 4)
                        n += CountMatches(ln.Text, k);
                    // 同一行出现两次就记两次：上一处/下一处按命中处走，而不是按行走。
                    for (int c = 0; c < n; c++) hits.Add(i);
                }
            }
            // 搜索期间把「选中行」「双击选中的值」的底色清掉，
            // 否则它们也是蓝的，看着像多处命中。
            sel = -1;
            ClearToken();
            if (hits.Count > 0)
            {
                int pick = -1;
                // 优先按「同一节点 + 同一处」找回原命中：折叠节点、窗口缩放导致折行变化时位置不丢
                if (anchorNode != null)
                {
                    int seen = 0;
                    for (int h = 0; h < hits.Count; h++)
                    {
                        int lnIdx = hits[h];
                        if (lnIdx < 0 || lnIdx >= lines.Count) continue;
                        if (!object.ReferenceEquals(lines[lnIdx].Node, anchorNode)) continue;
                        if (seen == anchorOrdinal) { pick = h; break; }
                        seen++;
                    }
                }
                // 原命中所在内容被折叠/改动时退回旧序号（夹到范围内），仍比强制跳回第一条近
                if (pick < 0 && oldIndex >= 0) pick = Math.Min(oldIndex, hits.Count - 1);
                if (pick < 0) pick = 0;
                hitIndex = pick;
                CaptureHitAnchor();
                ScrollToLine(hits[hitIndex]);
            }
            Invalidate();
        }

        void ScrollToLine(int line)
        {
            int y = line * rowH;
            if (y < scroll) scroll = y;
            else if (y + rowH > scroll + Height) scroll = y + rowH - Height + rowH;
            ClampScroll();
            SyncVBar();
            Invalidate();
        }

        /// <summary>压缩视图的搜索：按字符位置找命中，并重绘命中高亮。</summary>
        void RecountCompactHits(bool resetToFirst)
        {
            int oldIndex = compactHitIndex;
            compactHits.Clear();
            compactHitIndex = -1;
            string text = compact;
            if (searchText.Length > 0 && !string.IsNullOrEmpty(text) && text.Length >= searchText.Length)
            {
                int pos = 0;
                while (pos <= text.Length - searchText.Length)
                {
                    int idx = text.IndexOf(searchText, pos, StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) break;
                    compactHits.Add(idx);
                    pos = idx + searchText.Length;
                }
            }
            if (compactHits.Count > 0)
            {
                compactHitIndex = resetToFirst || oldIndex < 0 ? 0 : Math.Min(oldIndex, compactHits.Count - 1);
                ScrollToCompactHit(compactHitIndex);
            }
            Invalidate();
        }

        /// <summary>把压缩视图滚动到第 idx 个命中所在的折行。</summary>
        void ScrollToCompactHit(int idx)
        {
            if (idx < 0 || idx >= compactHits.Count || compactStarts.Count == 0) return;
            int pos = compactHits[idx];
            int row = compactStarts.BinarySearch(pos);
            if (row < 0) row = ~row - 1;
            if (row < 0) row = 0;
            if (row >= compactStarts.Count) row = compactStarts.Count - 1;
            int top = CompactTop + row * rowH;
            int bottom = top + rowH;
            if (top < scroll) scroll = Math.Max(0, top - CompactTop);
            else if (bottom > scroll + Height) scroll = Math.Min(MaxScroll, bottom - Height + rowH);
            ClampScroll();
            SyncVBar();
        }

        void Rebuild()
        {
            lines.Clear();
            rawLines.Clear();
            if (root != null) Walk(root, 0, true);
            rawLines.AddRange(lines);
            rowH = Theme.Px(21);
            indentW = Theme.Px(15);
            Wrap();
            ClampScroll();
            if (searchText.Length > 0) RecountHits(false);
        }


        void Walk(JNode n, int depth, bool last)
        {
            if (n.IsContainer)
            {
                lines.Add(new Line { Node = n, Depth = depth, Type = 0, Last = last });
                if (!n.Collapsed)
                {
                    for (int i = 0; i < n.Count; i++)
                        Walk(n.Kids[i], depth + 1, i == n.Count - 1);
                    lines.Add(new Line { Node = n, Depth = depth, Type = 1, Last = last });
                }
            }
            else
            {
                lines.Add(new Line { Node = n, Depth = depth, Type = 2, Last = last });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (fontSmall != null) { fontSmall.Dispose(); fontSmall = null; }
                if (fontMain != null) { if (Font == fontMain) Font = Control.DefaultFont; fontMain.Dispose(); fontMain = null; }
            }
            base.Dispose(disposing);
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // 压缩视图也要按新宽度重排，否则缩放窗口后折行和滚动条高度都对不上
            if (compact != null)
            {
                BuildCompactLayout();
                if (searchText.Length > 0 && compactHits.Count > 0) RecountCompactHits(false);
                ClampScroll();
                SyncVBar();
                Invalidate();
                return;
            }
            // 窗口变宽/变窄都要按新宽度重新折行，否则行尾会一直停在旧宽度上（右侧留白）。
            if (rawLines.Count > 0)
            {
                Wrap();
                SyncVBar();
                if (searchText.Length > 0) RecountHits(false);
                Invalidate();
            }
            ClampScroll();
        }

        void ClampScroll()
        {
            int max = MaxScroll;
            if (scroll > max) scroll = max;
            if (scroll < 0) scroll = 0;
        }

        int MaxScroll
        {
            get
            {
                int total = compact != null ? CompactContentHeight : lines.Count * rowH;
                return Math.Max(0, total - Height);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Card);
            if (compact != null)
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                SyncVBar();
                DrawCompact(g);
                return;
            }
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            SyncVBar();
            int gutter = Gutter;
            int left = Theme.Px(12) + gutter;
            int first = scroll / rowH;
            int last = Math.Min(lines.Count - 1, first + Height / rowH + 1);

            for (int i = first; i <= last; i++)
            {
                Line ln = lines[i];
                int y = i * rowH - scroll;
                int x = left + ln.Depth * indentW;

                // 当前命中行：左侧强调条 + 命中字符改用黄色底；其余命中行仍是蓝底。
                hlActiveRow = hits.Count > 0 && hitIndex >= 0 && hitIndex < hits.Count && hits[hitIndex] == i;
                if (hlActiveRow)
                {
                    using (SolidBrush hb = new SolidBrush(Theme.Accent))
                        g.FillRectangle(hb, 0, y, Theme.Px(3), rowH);
                }

                bool searching = searchText.Length > 0;
                if (!searching && i == sel)
                {
                    using (SolidBrush b = new SolidBrush(Theme.Sel))
                        g.FillRectangle(b, 0, y, Width, rowH);
                }

                // 双击选中的字段：淡蓝底（用户自己按 Ctrl+C 复制）
                if (!searching && i == tokLine && tokX1 > tokX0)
                {
                    using (SolidBrush tb = new SolidBrush(Theme.AccentSoft))
                        g.FillRectangle(tb, tokX0 - Theme.Px(1), y + Theme.Px(2), tokX1 - tokX0 + Theme.Px(2), rowH - Theme.Px(4));
                }

                if (gutter > 0 && i != sel)
                {
                    string num = (i + 1).ToString();
                    Rectangle nr = new Rectangle(0, y, gutter - Theme.Px(8), rowH);
                    TextRenderer.DrawText(g, num, fontSmall, nr, Theme.Dim2,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }

                if (ln.Type == 0 && ln.Node.Count > 0)
                {
                    DrawTriangle(g, x + Theme.Px(2), y + rowH / 2, ln.Node.Collapsed, i == sel);
                }

                if (i == sel && gutter > 0)
                {
                    using (SolidBrush sb = new SolidBrush(Theme.Accent))
                        g.FillRectangle(sb, gutter - Theme.Px(3), y, Theme.Px(3), rowH);
                    string num2 = (i + 1).ToString();
                    Rectangle nr2 = new Rectangle(0, y, gutter - Theme.Px(8), rowH);
                    TextRenderer.DrawText(g, num2, fontSmall, nr2, Theme.OnSel,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }

                int tx = x + Theme.Px(16);
                Color fg = i == sel ? Theme.OnSel : Theme.Text;
                Color dim = i == sel ? Theme.OnSel : Theme.Dim2;

                if (ln.Node.Key != null && ln.Type != 1 && ln.Type != 4)
                {
                    string key = ln.Node.Key;
                    if (key.Length < 2 || key[0] != '"') key = "\"" + key + "\"";
                    int kx0 = tx;
                    tx = DrawRunHl(g, key, tx, y, fg);
                    EnsureKeyArrays();
                    if (i < keyX0.Length) { keyX0[i] = kx0; keyX1[i] = tx; }
                    tx = DrawRun(g, ": ", tx, y, dim);
                }

                if (ln.Type == 4)
                {
                    Color vc4 = i == sel ? Theme.OnSel : ValueColor(ln.Node.Kind);
                    DrawRunHl(g, ln.Text == null ? "" : ln.Text, ln.X, y, vc4);
                }
                else if (ln.Type == 1)
                {
                    string close = ln.Node.BracketEnd + (ln.Last ? "" : ",");
                    DrawRun(g, close, tx, y, fg);
                }
                else if (ln.Type == 0)
                {
                    string shown = ln.Node.Bracket;
                    if (ln.Node.Collapsed)
                        shown = ln.Node.Bracket + " … " + ln.Node.BracketEnd + (ln.Last ? "" : ",");
                    tx = DrawRun(g, shown, tx, y, fg);
                    if (ln.Node.Collapsed)
                    {
                        string badge = ln.Node.Kind == JNode.Arr ? ("Array[" + ln.Node.Count + "]") : ("Object{" + ln.Node.Count + "}");
                        DrawRun(g, "  " + badge, tx, y, i == sel ? Theme.OnSel : Theme.Accent);
                    }
                }
                else
                {
                    string val = (ln.Text != null ? ln.Text : ln.Node.Raw) + (ln.Last ? "" : ",");
                    Color vc = i == sel ? Theme.OnSel : ValueColor(ln.Node.Kind);
                    DrawRunHl(g, val, tx, y, vc);
                }
            }

            g.ResetTransform();
        }

        JNode pendNode;
        Rectangle pendRect;
        bool pendKey;
        int lastDownTick;
        int lastDownIndex = -1;

        bool hlActiveRow;
        int[] keyX0 = new int[0];
        int[] keyX1 = new int[0];

        // 双击选中的「字段/键/值」高亮
        int tokLine = -1, tokX0, tokX1;
        string tokText = null;

        void EnsureKeyArrays()
        {
            if (keyX0.Length == lines.Count) return;
            keyX0 = new int[lines.Count];
            keyX1 = new int[lines.Count];
            for (int i = 0; i < lines.Count; i++) { keyX0[i] = -1; keyX1[i] = -1; }
        }

        static string Unquote(string raw)
        {
            if (raw == null) return "";
            if (raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"')
            {
                string body = raw.Substring(1, raw.Length - 2);
                return body.Replace("\\\"", "\"").Replace("\\\\", "\\");
            }
            return raw;
        }

        /// <summary>按当前宽度把压缩后的单行文本切成每行一段，结果缓存起来供绘制与滚动条共用。</summary>
        void BuildCompactLayout()
        {
            compactStarts.Clear();
            compactLens.Clear();
            string text = compact;
            if (string.IsNullOrEmpty(text)) return;
            int w = CompactTextWidth;
            if (w <= 0)
            {
                compactStarts.Add(0);
                compactLens.Add(text.Length);
                return;
            }
            // 超大压缩结果走字宽估算快路径，避免一次压缩就对 2MB 文本做上万次 GDI 测量
            if (text.Length > 4000)
            {
                double cwAscii = Math.Max(1.0, FastAsciiWidth());
                double cwWide = Math.Max(cwAscii, FastWideWidth());
                double limit = Math.Max(1.0, w - 1.0);
                int start = 0;
                while (start < text.Length)
                {
                    double acc = 0;
                    int i = start;
                    while (i < text.Length)
                    {
                        char c = text[i];
                        double cw = c < 128 ? cwAscii : cwWide;
                        if (i > start && acc + cw > limit) break;
                        acc += cw;
                        i++;
                    }
                    if (i < text.Length && i - start > 1 && char.IsHighSurrogate(text[i - 1]) && char.IsLowSurrogate(text[i])) i--;
                    if (i <= start) i = start + 1;
                    if (i == start + 1 && char.IsHighSurrogate(text[start]) && start + 1 < text.Length && char.IsLowSurrogate(text[start + 1])) i = start + 2;
                    compactStarts.Add(start);
                    compactLens.Add(i - start);
                    start = i;
                }
                return;
            }
            int avgChar = Math.Max(1, TextRenderer.MeasureText("0000000000", Font, new Size(0, 0), TextFormatFlags.NoPadding).Width / 10);
            int pos = 0;
            while (pos < text.Length)
            {
                int remain = text.Length - pos;
                int take = Math.Min(remain, Math.Max(1, w / avgChar + 1));
                while (take > 1 && MeasureCompactWidth(text, pos, take) > w) take = take * 95 / 100;
                int tried = 0;
                while (take < remain && tried < 8 && MeasureCompactWidth(text, pos, take + 1) <= w) { take++; tried++; }
                if (take < 1) take = 1;
                if (take > 1 && pos + take < text.Length && char.IsHighSurrogate(text[pos + take - 1]) && char.IsLowSurrogate(text[pos + take])) take--;
                if (take == 1 && char.IsHighSurrogate(text[pos]) && pos + 1 < text.Length && char.IsLowSurrogate(text[pos + 1])) take = 2;
                compactStarts.Add(pos);
                compactLens.Add(take);
                pos += take;
            }
        }

        void DrawCompact(Graphics g)
        {
            string text = compact;
            if (string.IsNullOrEmpty(text) || compactStarts.Count == 0) return;
            int left = CompactLeft;
            int top = CompactTop;
            // 按滚动偏移找到第一条可见行；只画视口里的行，超长压缩文本滚动也不会卡
            int first = scroll > top ? (scroll - top) / Math.Max(1, rowH) : 0;
            if (first < 0) first = 0;
            if (first >= compactStarts.Count) return;
            int y = top + first * rowH - scroll;
            for (int i = first; i < compactStarts.Count && y < Height; i++)
            {
                if (y + rowH > 0)
                    DrawCompactRow(g, text, compactStarts[i], compactLens[i], left, y);
                y += rowH;
            }
        }

        int FirstCompactHitAtOrAfter(int pos)
        {
            int lo = 0, hi = compactHits.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (compactHits[mid] < pos) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        /// <summary>画压缩视图的一行，并在搜索时把命中字符按区间标底色（跨行命中两边都会画到）。</summary>
        void DrawCompactRow(Graphics g, string text, int rowStart, int rowLen, int x, int y)
        {
            int rowEnd = rowStart + rowLen;
            if (searchText.Length == 0 || compactHits.Count == 0 || rowLen <= 0)
            {
                DrawRun(g, text.Substring(rowStart, rowLen), x, y, Theme.Text);
                return;
            }
            int idx = FirstCompactHitAtOrAfter(rowStart);
            // 命中可能从前一行跨过来：检查前一个命中是否还没结束
            if (idx > 0 && compactHits[idx - 1] + searchText.Length > rowStart) idx--;
            int pos = rowStart, cx = x;
            while (idx < compactHits.Count && compactHits[idx] < rowEnd)
            {
                int hs = compactHits[idx];
                int he = hs + searchText.Length;
                if (he <= pos) { idx++; continue; }
                int a = Math.Max(hs, pos), b = Math.Min(he, rowEnd);
                if (a > pos)
                {
                    cx = DrawRun(g, text.Substring(pos, a - pos), cx, y, Theme.Text);
                    pos = a;
                }
                string hit = text.Substring(a, b - a);
                bool active = idx == compactHitIndex;
                Color back = active ? Theme.MarkHi : Theme.AccentSoftHi;
                Color fore = active ? (Theme.IsLight ? Theme.Text : Theme.Bg) : Theme.Text;
                TextRenderer.DrawText(g, hit, Font, new Point(cx, y), fore, back,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                cx += TextRenderer.MeasureText(g, hit, Font, new Size(0, 0),
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                pos = b;
                // 跨到下一行的命中不推进 idx，让下一行继续处理同一个命中
                if (he <= rowEnd) idx++; else break;
            }
            if (pos < rowEnd) DrawRun(g, text.Substring(pos, rowEnd - pos), cx, y, Theme.Text);
        }

        int MeasureCompactWidth(string s, int start, int len)
        {
            return TextRenderer.MeasureText(s.Substring(start, len), Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
        }

        VScrollBar vbar;
        bool syncVBar;
        // 内容特别长时滚动条改用“行号制”：Win32 的拖动位置只有 16 位，
        // 像素制 Maximum 超过 32767（约 1560 行）后拖动会回绕、滑块位置失真。
        bool vbarInRows;

        int VBarValueToScroll(int v) { return vbarInRows ? v * rowH : v; }
        int ScrollToVBarValue(int s) { return vbarInRows ? s / Math.Max(1, rowH) : s; }

        /// <summary>按像素宽度把字符串切成若干段（逐字符累加，中文自然占两格）。</summary>
        List<string> SplitByWidth(string s, int firstLimit, int nextLimit)
        {
            List<string> outp = new List<string>();
            if (string.IsNullOrEmpty(s)) return outp;
            // 超长值不走每行多次 TextRenderer.MeasureText 的二分测量：1.9MB 的单行字符串会折出
            // 一万七千多行，逐行 GDI 测量要 10 秒以上；改用实测字宽累加的线性快路径，毫秒级完成。
            if (s.Length > 4000) return SplitByWidthFast(s, firstLimit, nextLimit);
            // 逐字符累加测量会带系统性的偏大误差（每字符多 1~2px），一行六七十字符就短一大截，
            // 右侧于是空出一条。这里改成「整段二分测量」：找到真正放得下的最长前缀。
            int start = 0;
            int limit = firstLimit;
            while (start < s.Length)
            {
                int rest = s.Length - start;
                // 二分上界先用字宽估算，避免对 10 万字符的剩余串直接测量（GDI 会返回假宽度）
                int est = Math.Max(1, limit / AsciiAdvance());
                int hi = Math.Min(rest, est * 2 + 16);
                int lo = 1, best = 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    int w = TextRenderer.MeasureText(s.Substring(start, mid), Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                    if (w <= limit) { best = mid; lo = mid + 1; }
                    else hi = mid - 1;
                }
                // 估算的上界可能偏小（中文/宽字符），继续往后扩，直到真的放不下
                if (best == hi && best < rest)
                {
                    int probe = best;
                    while (probe < rest)
                    {
                        int next = Math.Min(rest, probe + Math.Max(4, probe / 4));
                        int w2 = TextRenderer.MeasureText(s.Substring(start, next), Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                        if (w2 > limit) break;
                        best = next; probe = next;
                    }
                }
                // 不把代理对（emoji / 生僻字）从中间切开：二分/扩展可能刚好停在高低代理项之间
                if (best > 0 && best < rest && char.IsHighSurrogate(s[start + best - 1]) && char.IsLowSurrogate(s[start + best]))
                {
                    if (best > 1) best--;
                    else if (rest >= 2) best = 2;
                }
                outp.Add(s.Substring(start, best));
                start += best;
                limit = nextLimit;
            }
            return outp;
        }

        List<string> SplitByWidthFast(string s, int firstLimit, int nextLimit)
        {
            List<string> outp = new List<string>();
            double cwAscii = FastAsciiWidth();
            double cwWide = FastWideWidth();
            int start = 0;
            int limit = Math.Max(1, firstLimit);
            while (start < s.Length)
            {
                double w = 0;
                int i = start;
                while (i < s.Length)
                {
                    char c = s[i];
                    double cw = c < 128 ? cwAscii : cwWide;
                    if (i > start && w + cw > limit) break;
                    w += cw;
                    i++;
                }
                // 不把代理对从中间切开（emoji / 生僻字）：一行里前面还有字符时退回 1 格，只剩首个字符时把低代理一起带上
                if (i < s.Length && char.IsHighSurrogate(s[i - 1]) && char.IsLowSurrogate(s[i]))
                {
                    if (i - start > 1) i--;
                    else i++;
                }
                if (i <= start) i = start + 1;
                outp.Add(s.Substring(start, i - start));
                start = i;
                limit = Math.Max(1, nextLimit);
            }
            return outp;
        }

        /// <summary>先按真实换行切段，再对每段按宽度折行；用于“不保留转义”的显示模式。</summary>
        List<string> SplitValue(string s, int firstLimit, int nextLimit)
        {
            List<string> outp = new List<string>();
            int start = 0, limit = firstLimit;
            while (true)
            {
                int nl = s.IndexOf('\n', start);
                string logical = nl < 0 ? s.Substring(start) : s.Substring(start, nl - start);
                List<string> segs = SplitByWidth(logical, limit, nextLimit);
                if (segs.Count == 0) segs.Add("");
                outp.AddRange(segs);
                if (nl < 0) break;
                start = nl + 1;
                limit = nextLimit;
            }
            return outp;
        }

        /// <summary>把过长的值折成多行：首行留 key，后面每行与值对齐。</summary>
        void Wrap()
        {
            // 重排/换文档后行下标会变，旧的键名双击热区必须作废，否则续行或结尾行会沿用
            // 上一次布局里同下标的键名矩形，双击时误触发改名。
            keyX0 = new int[0];
            keyX1 = new int[0];
            if (rawLines.Count == 0) return;
            // 右边界按「绘制起点 + 实际滚动条宽度」逐行算，保证行尾永远不压到滚动条上。
            int sbw = (vbar != null && vbar.Visible) ? vbar.Width : 0;
            int right = Width - sbw - Theme.Px(10);
            List<Line> outp = new List<Line>(rawLines.Count + 32);
            // 等宽字体（Consolas）：ASCII 一档、中文一档，先用“最坏情况”估算宽度，
            // 明显放得下就不必调用 TextRenderer.MeasureText —— 上万个节点时这是主要开销。
            int cwAscii = 0, cwWide = 0;
            if (rawLines.Count > 200)
            {
                cwAscii = TextRenderer.MeasureText("0", Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                cwWide = TextRenderer.MeasureText("中", Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                if (cwWide <= 0) cwWide = cwAscii * 2;
            }
            for (int i = 0; i < rawLines.Count; i++)
            {
                Line ln = rawLines[i];
                outp.Add(ln);
                if (ln.Type != 2) continue;
                string keyPart = (ln.Node.Key != null ? QuoteLike(ln.Node.Key) + ": " : "");
                int keyW = 0;
                if (keyPart.Length > 0)
                {
                    if (!keyWidthCache.TryGetValue(keyPart, out keyW))
                    {
                        keyW = TextRenderer.MeasureText(keyPart, Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                        if (keyWidthCache.Count < 512) keyWidthCache[keyPart] = keyW;
                    }
                }
                string raw = ln.Node.Raw == null ? "" : ln.Node.Raw;
                // 不勾“保留转义”时，字符串值按真实换行展开显示（只影响显示，不改数据）
                // 注意去掉 \r：GDI 的 DrawText 遇到单独的回车会把后续文字画回行首，造成文字重叠
                bool decode = !keepEscape && ln.Node.Kind == JNode.Str;
                string shown = decode ? "\"" + Json.Unquote(raw).Replace("\r\n", "\n").Replace("\r", "") + "\"" : raw;
                bool hardBreak = decode && shown.IndexOf('\n') >= 0;
                int baseX = Theme.Px(12) + Gutter + ln.Depth * indentW;
                bool fits;
                // GDI 的 MeasureText 对超长字符串会失败并返回 8px 之类的假宽度，
                // 于是 10 万字符的值会被当成“放得下”而不折行，右边的文字就被裁掉看不见。
                // 超过 4000 字符一律按“需要折行”处理，由 SplitByWidth 分段。
                if (shown.Length > 4000) fits = false;
                else if (cwAscii > 0 && !hardBreak)
                {
                    // 估算到超出可用宽度就停，避免为超长值整串累加
                    int limit = right - baseX - keyW;
                    int est = 0, k = 0;
                    for (; k < shown.Length; k++)
                    {
                        est += shown[k] < 128 ? cwAscii : cwWide;
                        if (est > limit) break;
                    }
                    if (k >= shown.Length) fits = true;
                    else fits = keyW + TextRenderer.MeasureText(shown, Font, new Size(0, 0), TextFormatFlags.NoPadding).Width <= right - baseX;
                }
                else
                {
                    int full = keyW + TextRenderer.MeasureText(shown, Font, new Size(0, 0), TextFormatFlags.NoPadding).Width;
                    fits = full <= right - baseX;
                }
                if (!hardBreak && fits)
                {
                    if (decode) outp[outp.Count - 1] = CopyLine(ln, ln.Type, ln.Last, shown);
                    continue;
                }
                // raw 这一段是从「值列」开始画的（key 已经单独画在它左边），
                // 所以首段和续行都必须用同一个右边界，否则首行会多出 keyW 那么宽、压到滚动条。
                int valueX = baseX + Theme.Px(16) + keyW;
                int firstLimit = Math.Max(Theme.Px(40), right - valueX);
                int nextLimit = Math.Max(Theme.Px(40), right - valueX);
                List<string> parts = hardBreak ? SplitValue(shown, firstLimit, nextLimit) : SplitByWidth(shown, firstLimit, nextLimit);
                if (parts.Count <= 1)
                {
                    if (decode) outp[outp.Count - 1] = CopyLine(ln, ln.Type, ln.Last, shown);
                    continue;
                }
                string tail = ln.Last ? "" : ",";
                // 不要改 rawLines 里的 Line：它是每次 Wrap 的原始数据，改坏了窗口一缩放就只剩首段、逗号也丢了。
                outp[outp.Count - 1] = CopyLine(ln, ln.Type, true, parts[0]);
                int vx = Theme.Px(12) + Gutter + ln.Depth * indentW + Theme.Px(16) + keyW;
                for (int k = 1; k < parts.Count; k++)
                {
                    string seg = parts[k];
                    if (k == parts.Count - 1) seg += tail;
                    outp.Add(new Line { Node = ln.Node, Depth = ln.Depth, Type = 4, Last = true, Text = seg, X = vx });
                }
            }
            lines = outp;
        }

        static Line CopyLine(Line src, int type, bool last, string text)
        {
            return new Line { Node = src.Node, Depth = src.Depth, Type = type, Last = last, Text = text, X = src.X };
        }

        /// <summary>把原生滚动条同步到当前内容（不再自绘）。</summary>
        void SyncVBar()
        {
            // 压缩视图按折行后的实际高度决定是否显示滚动条，超长压缩结果才能滚到最后
            if (compact != null)
            {
                int totalC = CompactContentHeight;
                bool needC = totalC > Height;
                if (vbar.Visible != needC) vbar.Visible = needC;
                if (!needC) { vbarInRows = false; scroll = 0; return; }
                int wC = Theme.Px(15);
                Rectangle wantC = new Rectangle(Width - wC, 0, wC, Math.Max(Theme.Px(10), Height));
                if (vbar.Bounds != wantC) vbar.Bounds = wantC;
                vbarInRows = totalC > 32000;
                int maxScroll = MaxScroll;
                int maxC = vbarInRows ? Math.Max(0, (totalC - 1) / Math.Max(1, rowH)) : Math.Max(0, totalC - 1);
                int largeC = vbarInRows ? Math.Max(1, Height / Math.Max(1, rowH)) : Math.Max(1, Height);
                syncVBar = true;
                try
                {
                    if (vbar.LargeChange != largeC) vbar.LargeChange = largeC;
                    int smallC = vbarInRows ? 1 : Math.Max(1, rowH);
                    if (vbar.SmallChange != smallC) vbar.SmallChange = smallC;
                    if (vbar.Maximum != maxC) vbar.Maximum = maxC;
                    if (scroll > maxScroll) scroll = maxScroll;
                    int vC = ScrollToVBarValue(scroll);
                    if (vC > vbar.Maximum) vC = vbar.Maximum;
                    if (vC < 0) vC = 0;
                    if (vbar.Value != vC) vbar.Value = vC;
                }
                finally { syncVBar = false; }
                return;
            }
            int total = lines.Count * rowH;
            bool need = total > Height;
            if (vbar.Visible != need) vbar.Visible = need;
            if (!need) return;
            int w = Theme.Px(15);
            Rectangle want = new Rectangle(Width - w, 0, w, Math.Max(Theme.Px(10), Height));
            if (vbar.Bounds != want) vbar.Bounds = want;
            // Maximum / Value / LargeChange 必须同单位。
            // 平时用像素（LargeChange = 一屏高度）；内容超过 32000 像素（约 1560 行）时
            // 退化为行号制，避免 Win32 16 位拖动位置回绕、滑块与内容对不上。
            vbarInRows = total > 32000;
            int max = vbarInRows ? Math.Max(0, lines.Count - 1) : Math.Max(0, total - 1);
            int large = vbarInRows ? Math.Max(1, Height / Math.Max(1, rowH)) : Math.Max(1, Height);
            // syncVBar 必须在改 LargeChange/Maximum 之前置位：WinForms 会在夹紧 Value 时
            // 触发 ValueChanged，若那时 syncVBar 还是 false，就会在 OnPaint/OnResize 里
            // 重入 Scrolled → CommitEdit。
            syncVBar = true;
            try
            {
                if (vbar.LargeChange != large) vbar.LargeChange = large;
                int small = vbarInRows ? 1 : Math.Max(1, rowH);
                if (vbar.SmallChange != small) vbar.SmallChange = small;
                if (vbar.Maximum != max) vbar.Maximum = max;
                if (scroll > MaxScroll) scroll = MaxScroll;
                int v = ScrollToVBarValue(scroll);
                if (v > vbar.Maximum) v = vbar.Maximum;
                if (v < 0) v = 0;
                if (vbar.Value != v) vbar.Value = v;
            }
            finally { syncVBar = false; }
        }


        static Color ValueColor(int kind)
        {
            switch (kind)
            {
                case JNode.Str: return Theme.Accent;
                case JNode.Num: return Theme.Danger;
                case JNode.Bool: return Theme.Text;
                case JNode.Null: return Theme.Dim2;
            }
            return Theme.Text;
        }

        int DrawRun(Graphics g, string text, int x, int y, Color color)
        {
            TextRenderer.DrawText(g, text, Font, new Point(x, y), color,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return x + TextRenderer.MeasureText(g, text, Font, new Size(0, 0),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        }

        /// <summary>画一段文本；搜索期间只给命中的字符加底色，其余字符保持原样。</summary>
        int DrawRunHl(Graphics g, string text, int x, int y, Color color)
        {
            // 亮黄底上不能用浅色文字（深色主题的正文是浅灰），命中段统一改成深色字。
            Color hlBack = hlActiveRow ? Theme.MarkHi : Theme.AccentSoftHi;
            Color hlFore = hlActiveRow ? (Theme.IsLight ? Theme.Text : Theme.Bg) : color;
            if (string.IsNullOrEmpty(text)) return x;
            if (searchText.Length == 0 || text.Length < searchText.Length)
                return DrawRun(g, text, x, y, color);

            int idx = text.IndexOf(searchText, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return DrawRun(g, text, x, y, color);

            int cx = x, pos = 0;
            while (idx >= 0)
            {
                if (idx > pos) cx = DrawRun(g, text.Substring(pos, idx - pos), cx, y, color);
                string hit = text.Substring(idx, searchText.Length);
                TextRenderer.DrawText(g, hit, Font, new Point(cx, y), hlFore, hlBack,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                cx += TextRenderer.MeasureText(g, hit, Font, new Size(0, 0),
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                pos = idx + searchText.Length;
                idx = pos < text.Length ? text.IndexOf(searchText, pos, StringComparison.OrdinalIgnoreCase) : -1;
            }
            if (pos < text.Length) cx = DrawRun(g, text.Substring(pos), cx, y, color);
            return cx;
        }

        void DrawTriangle(Graphics g, int x, int cy, bool collapsed, bool onSel)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int s = Theme.Px(4);
            Point[] pts;
            if (collapsed) pts = new Point[] { new Point(x, cy - s), new Point(x + s + 1, cy), new Point(x, cy + s) };
            else pts = new Point[] { new Point(x, cy - s / 2 - 1), new Point(x + s + 2, cy - s / 2 - 1), new Point(x + 1, cy + s / 2) };
            using (SolidBrush b = new SolidBrush(onSel ? Theme.OnSel : Theme.Dim))
                g.FillPolygon(b, pts);
        }

        int IndexAt(int clientY)
        {
            int i = (clientY + scroll) / rowH;
            if (i < 0 || i >= lines.Count) return -1;
            return i;
        }

        void Select(int i)
        {
            if (i < 0 || i >= lines.Count) return;
            sel = i;
            if (i != tokLine) ClearToken();
            EnsureVisible(i);
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        void EnsureVisible(int i)
        {
            int top = i * rowH, bottom = top + rowH;
            if (top < scroll) scroll = top;
            else if (bottom > scroll + Height) scroll = bottom - Height;
            ClampScroll();
        }

        void Toggle(int i)
        {
            if (i < 0 || i >= lines.Count) return;
            Line ln = lines[i];
            if (ln.Type != 0 || ln.Node.Count == 0) return;
            ln.Node.Collapsed = !ln.Node.Collapsed;
            Rebuild();
            // 搜索状态下 RecountHits() 已把 sel 清成 -1（不能和搜索高亮混在一起），
            // 只有非搜索状态才把选中行恢复为刚折叠的节点行。
            if (searchText.Length == 0) sel = Math.Min(i, lines.Count - 1);
            ClampScroll();
            Invalidate();
            RaiseFoldChanged();
        }

        void RaiseFoldChanged()
        {
            if (FoldChanged != null) FoldChanged(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
        }

        void FlushPending()
        {
            JNode n = pendNode;
            Rectangle rr = pendRect;
            bool isKey = pendKey;
            pendNode = null;
            if (n == null) return;
            if (isKey) { if (KeyActivated != null) KeyActivated(n, rr); }
            else { if (ValueActivated != null) ValueActivated(n, rr); }
        }

        /// <summary>某个值在整个折行块里的屏幕矩形（编辑框按这个定位）。</summary>
        public Rectangle NodeValueRect(JNode n)
        {
            if (n == null) return Rectangle.Empty;
            int first = -1, last = -1, vx = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                Line ln = lines[i];
                if (ln.Node != n || (ln.Type != 2 && ln.Type != 4)) continue;
                if (first < 0)
                {
                    first = i;
                    vx = ln.Type == 2
                        ? (i < keyX1.Length && keyX1[i] >= 0 ? keyX1[i] : Theme.Px(12) + Gutter + ln.Depth * indentW + Theme.Px(16))
                        : ln.X;
                }
                last = i;
            }
            if (first < 0) return Rectangle.Empty;
            int sbw = (vbar != null && vbar.Visible) ? vbar.Width + Theme.Px(4) : Theme.Px(10);
            int w = Math.Max(Theme.Px(80), Width - vx - sbw);
            Rectangle r = new Rectangle(vx, first * rowH - scroll, w, (last - first + 1) * rowH);
            return RectangleToScreen(r);
        }

        /// <summary>当前选中的文本（双击选中的字段优先，其次整行；压缩视图下就是这一行）。</summary>
        public string TokenText()
        {
            if (compact != null) return compact;
            if (tokText != null) return tokText;
            return SelectedText();
        }

        void ClearToken()
        {
            if (tokLine < 0 && tokText == null) return;
            tokLine = -1; tokText = null; tokX0 = 0; tokX1 = 0;
        }

        static string QuoteLike(string key)
        {
            if (key == null) return "";
            if (key.Length >= 2 && key[0] == '"') return key;
            return "\"" + key + "\"";
        }

        /// <summary>改键名：序列化用的是父节点的 Keys 列表，必须一起改。</summary>
        public bool RenameKey(JNode node, string newName)
        {
            LastRenameError = null;
            if (node == null || root == null) return false;
            JNode parent = FindParent(root, node);
            if (parent == null || parent.Kind != JNode.Obj) return false;
            int idx = parent.Kids.IndexOf(node);
            if (idx < 0 || idx >= parent.Keys.Count) return false;
            // 同级键名不能重复：否则序列化出去是两份同名键，Json.Str 只能取到第一个，
            // 别的解析器行为也不一致（后值覆盖 / 报错）
            for (int k = 0; k < parent.Keys.Count; k++)
            {
                if (k == idx) continue;
                if (Json.Unquote(parent.Keys[k]) == newName)
                {
                    LastRenameError = "同级已经有「" + newName + "」这个键了";
                    return false;
                }
            }
            string quoted = quoteKey(newName);
            parent.Keys[idx] = quoted;
            node.Key = quoted;
            Rebuild();
            Invalidate();
            return true;
        }

        static string quoteKey(string k)
        {
            // 一律当普通文本重新转义：旧实现遇到 `"a" "b"` 这种首尾都是引号的输入会原样放行，
            // 拼出非法 JSON 再把整棵树带崩。
            return Json.Quote(k == null ? "" : k);
        }

        static JNode FindParent(JNode cur, JNode target)
        {
            if (cur == null || !cur.IsContainer) return null;
            for (int i = 0; i < cur.Count; i++)
            {
                if (cur.Kids[i] == target) return cur;
                JNode r = FindParent(cur.Kids[i], target);
                if (r != null) return r;
            }
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            // 压缩视图下面是一行文本，底下还留着压缩前的行模型；
            // 允许在这里点选会把"看不见的行"选上，复制出来和屏幕上完全不是一回事。
            if (compact != null) { Focus(); return; }
            Focus();
            int i = IndexAt(e.Y);
            if (i < 0) return;
            Line ln = lines[i];
            int triX = Theme.Px(12) + Gutter + ln.Depth * indentW + Theme.Px(2);
            if (ln.Type == 0 && ln.Node.Count > 0 && e.X >= triX - Theme.Px(4) && e.X <= triX + Theme.Px(12))
            {
                Toggle(i);
                return;
            }
            Select(i);
            if (e.Button != MouseButtons.Left) return;

            int now = Environment.TickCount;
            bool second = (lastDownIndex == i) && (now - lastDownTick < SystemInformation.DoubleClickTime);
            lastDownTick = now;
            lastDownIndex = i;

            // 单击只选中（上面已经 Select(i)），双击才进编辑——先用单击选行/看内容，确认要改再双击，
            // 不会像以前那样「点一下 260ms 后就弹框」，也就不会把双击的第二下吃掉。
            if (!second) return;

            int px = e.X;
            if (i < keyX0.Length && keyX0[i] >= 0 && px >= keyX0[i] - Theme.Px(2) && px <= keyX1[i] + Theme.Px(2) && KeyActivated != null)
            {
                pendKey = true;
                pendNode = ln.Node;
                pendRect = RectangleToScreen(new Rectangle(keyX0[i], i * rowH - scroll, Math.Max(Theme.Px(40), keyX1[i] - keyX0[i]), rowH));
                FlushPending();
                return;
            }
            if ((ln.Type == 2 || ln.Type == 4) && ValueActivated != null && px > triX + Theme.Px(8))
            {
                pendKey = false;
                pendNode = ln.Node;
                pendRect = RectangleToScreen(new Rectangle(Theme.Px(12) + Gutter + ln.Depth * indentW, i * rowH - scroll, Width - Theme.Px(20), rowH));
                FlushPending();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // 先乘后除：触控板/高精度滚轮一格的 Delta 可能小于 120，整数除法会把滚动量算成 0
            scroll -= e.Delta * rowH * 3 / 120;
            ClampScroll();
            if (compact != null) SyncVBar();
            if (Scrolled != null) Scrolled(this, EventArgs.Empty);
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right ||
                k == Keys.Space || k == Keys.Home || k == Keys.End || k == Keys.PageUp || k == Keys.PageDown) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // 压缩视图下底层 lines 仍是压缩前的树，键盘操作不能选中/折叠那些看不见的行；
            // 但上下、翻页、Home/End 可以用来滚动压缩后的长文本。
            if (compact != null)
            {
                if (compactStarts.Count == 0) return;
                int page = Math.Max(1, Math.Max(1, Height / Math.Max(1, rowH)) - 1) * rowH;
                bool handled = true;
                switch (e.KeyCode)
                {
                    case Keys.Down: scroll += rowH; break;
                    case Keys.Up: scroll -= rowH; break;
                    case Keys.PageDown: scroll += page; break;
                    case Keys.PageUp: scroll -= page; break;
                    case Keys.Home: scroll = 0; break;
                    case Keys.End: scroll = MaxScroll; break;
                    default: handled = false; break;
                }
                if (!handled) return;
                ClampScroll();
                SyncVBar();
                if (Scrolled != null) Scrolled(this, EventArgs.Empty);
                Invalidate();
                e.SuppressKeyPress = true;
                return;
            }
            if (lines.Count == 0) return;
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.A)
            {
                Select(0);
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Down) { Select(Math.Min(lines.Count - 1, (sel < 0 ? -1 : sel) + 1)); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Up) { Select(Math.Max(0, (sel < 0 ? 1 : sel) - 1)); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageDown) { Select(Math.Min(lines.Count - 1, (sel < 0 ? 0 : sel) + Math.Max(1, Height / rowH - 1))); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageUp) { Select(Math.Max(0, (sel < 0 ? 0 : sel) - Math.Max(1, Height / rowH - 1))); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Home) { Select(0); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.End) { Select(lines.Count - 1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Space)
            {
                if (sel >= 0) Toggle(sel);
                e.SuppressKeyPress = true;
            }
        }

        public string SelectedText()
        {
            if (sel < 0 || sel >= lines.Count) return "";
            return JsonParse.Serialize(lines[sel].Node, 2);
        }

        public void ExpandAll()
        {
            if (root == null) return;
            Expand(root, true);
            Rebuild();
            ClampSelAfterFold();
            Invalidate();
            RaiseFoldChanged();
        }

        public void CollapseAll()
        {
            if (root == null) return;
            Expand(root, false);
            Rebuild();
            ClampSelAfterFold();
            Invalidate();
            RaiseFoldChanged();
        }

        // 全部折叠后行数骤减，旧 sel 可能越界导致 ↑/PageUp 的 Select() 直接返回、像按键失灵
        void ClampSelAfterFold()
        {
            if (lines.Count == 0) sel = -1;
            else if (sel >= lines.Count) sel = lines.Count - 1;
            else if (sel < -1) sel = -1;
        }

        static void Expand(JNode n, bool open)
        {
            if (!n.IsContainer) return;
            n.Collapsed = !open;
            for (int i = 0; i < n.Count; i++) Expand(n.Kids[i], open);
        }
    }
}
