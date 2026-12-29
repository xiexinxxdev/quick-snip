using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using QuickSnip;

/// <summary>
/// 轻量视觉回归（-IncludeVisual 时运行）：固定 9 个关键界面，在浅色/深色与 100%/125%/150% 缩放下
/// 离屏截图，逐张与 visual-baseline 做像素对比，并拼出 6 张总览图方便人工快速扫一遍。
/// 只使用临时目录和内存中的演示数据，不读取/覆盖真实用户数据，不显示可见窗口。
/// </summary>
static class VisualCheck
{
    static int fail;
    static string outDir;
    static string baseDir;

    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    static readonly string[] Themes = new string[] { "light", "dark" };
    static readonly int[] Scales = new int[] { 100, 125, 150 };

    struct Shot
    {
        public string Key;
        public string Title;
        public Bitmap Image;
        public Shot(string key, string title, Bitmap image) { Key = key; Title = title; Image = image; }
    }

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) fail++;
    }

    static object CallPrivate(object target, string name, params object[] args)
    {
        MethodInfo mi = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
        if (mi == null)
        {
            MethodInfo[] all = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name == name && all[i].GetParameters().Length == args.Length) { mi = all[i]; break; }
            }
        }
        if (mi == null) throw new MissingMethodException(target.GetType().Name, name);
        return mi.Invoke(target, args);
    }

    static void SetTheme(string theme, int scalePercent)
    {
        Type tt = typeof(Store).Assembly.GetType("QuickSnip.Theme");
        float s = scalePercent / 100f;
        tt.GetField("S", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, s);
        FieldInfo fs = tt.GetField("FontScale", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (fs != null) fs.SetValue(null, s);
        tt.GetMethod("ApplyFromSetting", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, new object[] { theme });
    }

    static int ThemePx(int v)
    {
        Type tt = typeof(Store).Assembly.GetType("QuickSnip.Theme");
        return (int)tt.GetMethod("Px", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, new object[] { v });
    }

    static Color ThemeBg()
    {
        Type tt = typeof(Store).Assembly.GetType("QuickSnip.Theme");
        return (Color)tt.GetField("Bg", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
    }

    static int ThemeWindowRadius()
    {
        Type tt = typeof(Store).Assembly.GetType("QuickSnip.Theme");
        return (int)tt.GetProperty("WindowRadius", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null, null);
    }

    static GraphicsPath ThemeRound(Rectangle r, int rad)
    {
        Type tt = typeof(Store).Assembly.GetType("QuickSnip.Theme");
        return (GraphicsPath)tt.GetMethod("Round", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, new object[] { r, rad });
    }

    static Store BuildStore(string theme)
    {
        Store s = new Store();
        s.DataPath = @"C:\Users\Demo\AppData\Roaming\QuickSnip\QuickSnip.data.json";
        s.ThemeMode = theme;
        s.Hotkey = "Ctrl+Alt+Space";
        s.LibHotkey = "Ctrl+Alt+Space";
        s.ClipHotkey = "Alt+V";
        s.SitesHotkey = "Ctrl+Alt+O";
        s.JsonHotkey = "Ctrl+Alt+J";
        s.Sm4Hotkey = "Ctrl+Alt+M";
        s.TabOrder = "lib,clip,sites,json,sm4";
        s.TabLib = s.TabClip = s.TabSites = s.TabJson = s.TabSm4 = true;
        s.GroupList.Add("工作");
        s.GroupList.Add("个人");
        s.GroupList.Add("空分组");
        s.Snippets.Add(MakeSnippet("s1", "查询 mail", "qm,mail", "SELECT id, name FROM users WHERE email LIKE '%@example.com%';", "工作", 6, "Ctrl+Alt+1"));
        s.Snippets.Add(MakeSnippet("s2", "签名", "qm", "解来新\r\n某某科技有限公司\r\n电话：138-0000-0000", "工作", 12, ""));
        s.Snippets.Add(MakeSnippet("s3", "部署命令", "deploy", "dotnet publish -c Release -o out\r\nrobocopy out \\\\server\\deploy /MIR", "工作", 3, ""));
        s.Snippets.Add(MakeSnippet("s4", "常用地址", "addr", "北京市海淀区中关村大街 1 号\r\n上海市浦东新区世纪大道 100 号", "个人", 2, ""));
        s.Snippets.Add(MakeSnippet("s5", "问候语", "hello", "您好，邮件已收到，我稍后处理并回复您。", "", 5, ""));
        return s;
    }

    static Snippet MakeSnippet(string id, string title, string keywords, string content, string group, int uses, string hotkey)
    {
        Snippet s = new Snippet();
        s.Id = id;
        s.Title = title;
        s.Keywords = keywords;
        s.Content = content;
        s.Group = group;
        s.Enabled = true;
        s.UseCount = uses;
        s.Hotkey = hotkey;
        s.Created = new DateTime(2026, 1, 2, 3, 4, 5);
        return s;
    }

    static SitesStore BuildSitesStore()
    {
        SitesStore ss = new SitesStore();
        ss.EnsureDefaults(true);
        if (ss.Categories.Count > 0) ss.Categories[0].Id = "fav";
        if (ss.Categories.Count > 1)
        {
            ss.Categories[1].Id = "cat-personal";
            ss.Categories[1].Name = "个人";
            ss.Categories[1].Children.Add(new SiteCategory { Id = "sub-daily", Name = "日常" });
        }
        if (ss.Categories.Count > 2) { ss.Categories[2].Id = "cat-work"; ss.Categories[2].Name = "工作"; }
        ss.Sites.Add(MakeSite("site1", "示例站点", "https://example.com/", "用于界面回归的示例网址", "fav", "", 0));
        ss.Sites.Add(MakeSite("site2", "文档中心", "https://docs.example.com/guide", "开发文档和接口说明", "cat-work", "", 1));
        ss.Sites.Add(MakeSite("site3", "代码仓库", "https://code.example.com/team/project", "团队项目代码仓库", "cat-work", "", 2));
        ss.Sites.Add(MakeSite("site4", "个人博客", "https://blog.example.com/", "记录日常学习和生活", "cat-personal", "sub-daily", 3));
        ss.Sites.Add(MakeSite("site5", "邮箱入口", "https://mail.example.com/", "工作邮箱网页版", "fav", "", 4));
        return ss;
    }

    static SiteItem MakeSite(string id, string title, string url, string desc, string cat, string sub, int order)
    {
        SiteItem it = new SiteItem();
        it.Id = id;
        it.Title = title;
        it.Url = url;
        it.Description = desc;
        it.CategoryId = cat;
        it.SubCategoryId = sub;
        it.SortOrder = order;
        return it;
    }

    static void SeedClipboard()
    {
        ClipStore.Loaded = true;
        ClipStore.Items.Clear();
        string[] texts = new string[]
        {
            "您好，这是从剪贴板复制的第一段示例文本。",
            "SELECT id, name FROM users WHERE status = 1;\r\nORDER BY created_at DESC;",
            "https://example.com/docs/getting-started",
            "会议纪要：下周一上午十点评审接口方案。",
            "这是一条已收藏的常用文本，用于检查收藏标记和按钮布局。"
        };
        for (int i = 0; i < texts.Length; i++)
        {
            ClipItem it = new ClipItem();
            it.Kind = ClipItem.KindText;
            it.Text = texts[i];
            it.Hash = "visual" + i;
            it.Pinned = i == 4;
            it.Time = new DateTime(2026, 1, 5, 9, 30, 0).AddMinutes(i * 7);
            ClipStore.Items.Add(it);
        }
        ClipStore.Version++;
    }

    static Bitmap ClipRounded(Bitmap raw)
    {
        int w = raw.Width, h = raw.Height;
        Bitmap outp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(outp))
        using (GraphicsPath path = ThemeRound(new Rectangle(0, 0, w, h), ThemeWindowRadius()))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.SetClip(path);
            g.DrawImage(raw, 0, 0, w, h);
        }
        return outp;
    }

    static void ShowOffscreen(Form f)
    {
        f.ShowInTaskbar = false;
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(0, 0);
        f.Show();
        Application.DoEvents();
        System.Threading.Thread.Sleep(30);
        Application.DoEvents();
        Application.DoEvents();
    }

    static Bitmap CaptureForm(Form f)
    {
        f.Refresh();
        Application.DoEvents();
        // 等 DWM 合成一帧：HintBox 的占位文字是在 WM_PAINT 里用窗口 DC 自绘的，
        // 刚 Refresh 完立刻 PrintWindow 偶尔抓到尚未合成的旧画面（占位文字缺失），等一帧再抓。
        System.Threading.Thread.Sleep(80);
        Application.DoEvents();
        int w = Math.Max(1, f.Width), h = Math.Max(1, f.Height);
        using (Bitmap raw = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            bool ok = false;
            // 偶尔窗口刚显示还没合成会返回纯黑（或整块空白），多等一会重试，仍失败再用 DrawToBitmap 兜底。
            for (int attempt = 0; attempt < 10 && !ok; attempt++)
            {
                if (attempt > 0)
                {
                    System.Threading.Thread.Sleep(80);
                    f.Refresh();
                    Application.DoEvents();
                }
                try
                {
                    using (Graphics g = Graphics.FromImage(raw))
                    {
                        g.Clear(Color.Transparent);
                        IntPtr hdc = g.GetHdc();
                        bool printed;
                        try { printed = PrintWindow(f.Handle, hdc, 2 /* PW_RENDERFULLCONTENT */); }
                        finally { g.ReleaseHdc(hdc); }
                        ok = printed && !IsBlankBitmap(raw) && !HasUnpaintedBlack(raw);
                    }
                }
                catch { ok = false; }
            }
            if (!ok)
            {
                raw.Dispose();
                Bitmap fallback = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                f.DrawToBitmap(fallback, new Rectangle(0, 0, w, h));
                Bitmap clippedFallback = ClipRounded(fallback);
                fallback.Dispose();
                return clippedFallback;
            }
            return ClipRounded(raw);
        }
    }

    static bool IsBlankBitmap(Bitmap bmp)
    {
        // 抽 5×5 网格采样：整张图只有一个颜色（全透明/全黑/全白）说明这次抓取没拿到内容
        int first = 0;
        for (int gy = 0; gy < 5; gy++)
        {
            for (int gx = 0; gx < 5; gx++)
            {
                int x = Math.Min(bmp.Width - 1, Math.Max(0, gx * (bmp.Width - 1) / 4));
                int y = Math.Min(bmp.Height - 1, Math.Max(0, gy * (bmp.Height - 1) / 4));
                int argb = bmp.GetPixel(x, y).ToArgb();
                if (gx == 0 && gy == 0) first = argb;
                else if (argb != first) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// PrintWindow 偶尔只画了标题/边框，内部列表整块仍是纯黑 (0,0,0)；浅色/深色主题都没有纯黑底色，
    /// 抽样发现超过 15% 的非透明像素是纯黑，就判为未绘制完成并重抓。
    /// </summary>
    static bool HasUnpaintedBlack(Bitmap bmp)
    {
        int total = 0, black = 0;
        for (int y = 4; y < bmp.Height; y += 10)
        {
            for (int x = 4; x < bmp.Width; x += 10)
            {
                Color c = bmp.GetPixel(x, y);
                if (c.A == 0) continue;
                total++;
                if (c.R == 0 && c.G == 0 && c.B == 0) black++;
            }
        }
        return total > 0 && black * 100 > total * 15;
    }

    static void DisposeForm(Form f)
    {
        if (f == null) return;
        try { f.Hide(); } catch { }
        Application.DoEvents();
        try { f.Dispose(); } catch { }
    }

    static List<Shot> CaptureAll(string theme, int scale)
    {
        SetTheme(theme, scale);
        SitesStore.I = BuildSitesStore();
        SeedClipboard();
        List<Shot> list = new List<Shot>();
        Store store = BuildStore(theme);

        // 1. 主界面（文本快贴页）
        ManagerForm mf = new ManagerForm();
        try
        {
            mf.Store = store;
            ShowOffscreen(mf);
            list.Add(new Shot("manager", "主界面 · 文本快贴", CaptureForm(mf)));
        }
        finally { DisposeForm(mf); }

        // 2. 设置 · 数据页
        SettingsForm sd = new SettingsForm();
        try
        {
            sd.Store = store;
            ShowOffscreen(sd);
            CallPrivate(sd, "SetSection", 3);
            Application.DoEvents();
            list.Add(new Shot("settings-data", "设置 · 数据", CaptureForm(sd)));
        }
        finally { DisposeForm(sd); }

        // 3. 设置 · 快捷键页（热键状态/推荐替代键）
        SettingsForm sk = new SettingsForm();
        try
        {
            sk.Store = store;
            ShowOffscreen(sk);
            CallPrivate(sk, "SetSection", 0);
            Application.DoEvents();
            list.Add(new Shot("settings-hotkey", "设置 · 快捷键", CaptureForm(sk)));
        }
        finally { DisposeForm(sk); }

        // 4. 文本快贴弹层
        PopupForm pf = new PopupForm();
        try
        {
            pf.Store = store;
            pf.ClientSize = new Size(ThemePx(660), ThemePx(124 + 54 * 4));
            CallPrivate(pf, "Refresh2");
            ShowOffscreen(pf);
            list.Add(new Shot("popup", "文本快贴弹层", CaptureForm(pf)));
        }
        finally { DisposeForm(pf); }

        // 5. 超级剪切板弹层
        ClipForm cf = new ClipForm();
        try
        {
            ShowOffscreen(cf);
            list.Add(new Shot("clip", "超级剪切板弹层", CaptureForm(cf)));
        }
        finally { DisposeForm(cf); }

        // 6. 网址快贴主页面
        Form host = new Form();
        SitesPage sp = new SitesPage();
        try
        {
            host.FormBorderStyle = FormBorderStyle.None;
            host.AutoScaleMode = AutoScaleMode.None;
            host.BackColor = ThemeBg();
            host.ClientSize = new Size(ThemePx(1120), ThemePx(720));
            sp.Dock = DockStyle.Fill;
            host.Controls.Add(sp);
            ShowOffscreen(host);
            sp.Activate();
            Application.DoEvents();
            list.Add(new Shot("sites-page", "网址快贴主页", CaptureForm(host)));
        }
        finally { DisposeForm(host); }

        // 7. 网址快贴 · 分类管理弹层
        Assembly asm = typeof(SitesPage).Assembly;
        Form cat = null;
        try
        {
            Type t = asm.GetType("QuickSnip.SitesCategoryDialog");
            cat = (Form)Activator.CreateInstance(t, true);
            ShowOffscreen(cat);
            list.Add(new Shot("sites-category", "分类管理弹层", CaptureForm(cat)));
        }
        finally { DisposeForm(cat); }

        // 8. 网址快贴 · 添加网址弹层
        Form edit = null;
        try
        {
            Type t = asm.GetType("QuickSnip.SitesEditDialog");
            edit = (Form)Activator.CreateInstance(t, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new object[] { null, "cat-work", "" }, null);
            ShowOffscreen(edit);
            list.Add(new Shot("sites-edit", "添加网址弹层", CaptureForm(edit)));
        }
        finally { DisposeForm(edit); }

        // 9. 帮助 · 备份与恢复页
        InfoForm help = new InfoForm("帮助", "从零开始用起来",
            new string[] { InfoForm.HelpLib, InfoForm.HelpClip, InfoForm.HelpSites, InfoForm.HelpJson, InfoForm.HelpSm4, InfoForm.HelpBackup },
            false, "备份与恢复", "arrows-down-up");
        try
        {
            ShowOffscreen(help);
            CallPrivate(help, "SetSection", 5);
            Application.DoEvents();
            list.Add(new Shot("help-backup", "帮助 · 备份与恢复", CaptureForm(help)));
        }
        finally { DisposeForm(help); }

        // 10. Ctrl+K 全局搜索弹层
        GlobalSearchForm gf = new GlobalSearchForm(store);
        try
        {
            ShowOffscreen(gf);
            FieldInfo inputField = typeof(GlobalSearchForm).GetField("input", BindingFlags.Instance | BindingFlags.NonPublic);
            InputBox ib = inputField == null ? null : inputField.GetValue(gf) as InputBox;
            if (ib != null)
            {
                ib.Box.Text = "example";
                // 与真实打开弹层时一致：输入框保持焦点（否则是否显示蓝色聚焦边框会受桌面前台窗口影响）
                ib.Box.Focus();
            }
            CallPrivate(gf, "RefreshResults");
            Application.DoEvents();
            // 全局搜索是首个抓取的“带输入后立刻刷新列表”的弹层，首次 JIT/排版较慢；
            // 立刻 PrintWindow 偶尔拿到结果列表刷新前的旧画面（基线会变成空结果）。
            // 给子列表留出一帧绘制时间再截图。
            System.Threading.Thread.Sleep(100);
            Application.DoEvents();
            list.Add(new Shot("global-search", "Ctrl+K 全局搜索", CaptureForm(gf)));
        }
        finally { DisposeForm(gf); }

        return list;
    }

    static string ShotFile(string theme, int scale, string key)
    {
        return theme + "-" + scale + "-" + key + ".png";
    }

    static Bitmap BuildContactSheet(string theme, int scale, List<Shot> shots)
    {
        const int cols = 3;
        const int tileW = 500;
        const int pad = 18;
        const int labelH = 26;
        int sheetW = pad * 2 + cols * tileW + (cols - 1) * pad;
        int rows = (shots.Count + cols - 1) / cols;
        int[] rowH = new int[rows];
        int[] tileWArr = new int[shots.Count];
        int[] tileHArr = new int[shots.Count];
        for (int i = 0; i < shots.Count; i++)
        {
            int tw = Math.Min(tileW, shots[i].Image.Width);
            int th = (int)Math.Round(shots[i].Image.Height * (tw / (double)shots[i].Image.Width));
            if (th > 420)
            {
                th = 420;
                tw = (int)Math.Round(shots[i].Image.Width * (th / (double)shots[i].Image.Height));
            }
            tileWArr[i] = tw;
            tileHArr[i] = th;
            int row = i / cols;
            if (rowH[row] < th) rowH[row] = th;
        }
        int top = 58;
        int[] rowY = new int[rows];
        int curY = top;
        for (int r = 0; r < rows; r++) { rowY[r] = curY; curY += rowH[r] + labelH + pad; }
        int sheetH = curY + pad;
        Bitmap sheet = new Bitmap(sheetW, sheetH, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(sheet))
        using (Font titleFont = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold))
        using (Font labelFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular))
        using (SolidBrush labelBrush = new SolidBrush(Color.White))
        using (SolidBrush titleBrush = new SolidBrush(Color.FromArgb(245, 247, 250)))
        {
            g.Clear(Color.FromArgb(92, 98, 108));
            // 底色画成浅棋盘格，透明圆角外和浅/深色弹窗边缘都能看清
            using (SolidBrush a = new SolidBrush(Color.FromArgb(104, 110, 120)))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(90, 96, 106)))
            {
                const int cell = 16;
                for (int yy = 0; yy < sheetH; yy += cell)
                    for (int xx = 0; xx < sheetW; xx += cell)
                        g.FillRectangle(((xx / cell + yy / cell) % 2 == 0) ? a : b, xx, yy, cell, cell);
            }
            string title = "快贴 · 视觉回归总览   " + (theme == "light" ? "浅色模式" : "深色模式") + "   " + scale + "% 缩放";
            g.DrawString(title, titleFont, titleBrush, pad, 14);
            for (int i = 0; i < shots.Count; i++)
            {
                int col = i % cols, row = i / cols;
                int tw = tileWArr[i], th = tileHArr[i];
                int tx = pad + col * (tileW + pad) + (tileW - tw) / 2;
                int ty = rowY[row] + labelH;
                Rectangle dr = new Rectangle(tx, ty, tw, th);
                string cap = shots[i].Title + "  " + shots[i].Image.Width + "×" + shots[i].Image.Height;
                g.DrawString(cap, labelFont, labelBrush, pad + col * (tileW + pad), rowY[row] + 2);
                using (SolidBrush shadow = new SolidBrush(Color.FromArgb(55, 0, 0, 0)))
                    g.FillRectangle(shadow, dr.X + 3, dr.Y + 3, dr.Width, dr.Height);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(shots[i].Image, dr);
            }
        }
        return sheet;
    }

    static bool ComparePixels(Bitmap expected, Bitmap actual, out int changed, out string note)
    {
        changed = 0;
        note = "";
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            note = "尺寸不同 " + expected.Width + "×" + expected.Height + " -> " + actual.Width + "×" + actual.Height;
            return false;
        }
        int w = expected.Width, h = expected.Height;
        Rectangle rect = new Rectangle(0, 0, w, h);
        BitmapData bd1 = expected.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData bd2 = actual.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(bd1.Stride) * h;
            byte[] a = new byte[bytes], b = new byte[bytes];
            Marshal.Copy(bd1.Scan0, a, 0, bytes);
            Marshal.Copy(bd2.Scan0, b, 0, bytes);
            for (int y = 0; y < h; y++)
            {
                int row = y * bd1.Stride;
                for (int x = 0; x < w; x++)
                {
                    int p = row + x * 4;
                    int db = Math.Abs(a[p] - b[p]);
                    int dg = Math.Abs(a[p + 1] - b[p + 1]);
                    int dr = Math.Abs(a[p + 2] - b[p + 2]);
                    int da = Math.Abs(a[p + 3] - b[p + 3]);
                    if (db > 8 || dg > 8 || dr > 8 || da > 8) changed++;
                }
            }
        }
        finally
        {
            expected.UnlockBits(bd1);
            actual.UnlockBits(bd2);
        }
        int allowed = Math.Max(60, (w * h) / 10000);
        if (changed > allowed)
        {
            note = "差异像素 " + changed + " > 阈值 " + allowed;
            return false;
        }
        return true;
    }

    static Bitmap BuildDiff(Bitmap expected, Bitmap actual)
    {
        int w = expected.Width, h = expected.Height;
        Bitmap diff = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                Color a = expected.GetPixel(x, y);
                Color b = actual.GetPixel(x, y);
                int d = Math.Max(Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.G - b.G)), Math.Max(Math.Abs(a.B - b.B), Math.Abs(a.A - b.A)));
                if (d > 8) diff.SetPixel(x, y, Color.FromArgb(255, 230, 60, 60));
                else
                {
                    int gray = (b.R + b.G + b.B) / 3;
                    diff.SetPixel(x, y, Color.FromArgb(255, gray / 2 + 60, gray / 2 + 60, gray / 2 + 60));
                }
            }
        }
        return diff;
    }

    static void SavePng(Bitmap bmp, string path)
    {
        using (Bitmap copy = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(copy)) g.DrawImageUnscaled(bmp, 0, 0);
            copy.Save(path, ImageFormat.Png);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: VisualCheck <outDir> <baselineDir> <updateBaseline 0|1>");
            return 2;
        }
        outDir = args[0];
        baseDir = args[1];
        bool update = args[2] == "1";
        Directory.CreateDirectory(outDir);
        if (update) Directory.CreateDirectory(baseDir);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 截屏窗口会短暂显示在屏幕左上角，先把鼠标挪到屏幕右下角外面，避免真实光标停在按钮/列表上
        // 触发 hover 状态导致每次截图颜色不一样；全部截完再恢复原位置。
        Point oldCursor = Cursor.Position;
        try
        {
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            Cursor.Position = new Point(screen.Right - 1, screen.Bottom - 1);
            int combos = 0;
            for (int ti = 0; ti < Themes.Length; ti++)
            {
                for (int si = 0; si < Scales.Length; si++)
                {
                    string theme = Themes[ti];
                    int scale = Scales[si];
                    string combo = theme + "-" + scale;
                    List<Shot> shots;
                    try
                    {
                        shots = CaptureAll(theme, scale);
                    }
                    catch (Exception ex)
                    {
                        Check(false, combo + " capture without exception: " + ex.Message);
                        continue;
                    }
                    Check(shots.Count == 10, combo + " captured 10 key screens");

                    using (Bitmap sheet = BuildContactSheet(theme, scale, shots))
                        SavePng(sheet, Path.Combine(outDir, "sheet-" + combo + ".png"));

                    for (int i = 0; i < shots.Count; i++)
                    {
                        string file = ShotFile(theme, scale, shots[i].Key);
                        string actualPath = Path.Combine(outDir, file);
                        string basePath = Path.Combine(baseDir, file);
                        SavePng(shots[i].Image, actualPath);
                        if (update)
                        {
                            File.Copy(actualPath, basePath, true);
                        }
                        else if (!File.Exists(basePath))
                        {
                            Check(false, combo + "/" + shots[i].Key + " baseline exists (run with -UpdateVisual to create)");
                        }
                        else
                        {
                            using (Bitmap expected = new Bitmap(basePath))
                            using (Bitmap actual = new Bitmap(actualPath))
                            {
                                int changed = 0;
                                string note = "";
                                bool ok = ComparePixels(expected, actual, out changed, out note);
                                if (!ok)
                                {
                                    using (Bitmap diff = BuildDiff(expected, actual))
                                        SavePng(diff, Path.Combine(outDir, "diff-" + file));
                                    Check(false, combo + "/" + shots[i].Key + " visual baseline match (" + note + ")");
                                }
                                else
                                {
                                    Check(true, combo + "/" + shots[i].Key + " visual baseline match" + (changed > 0 ? " (" + changed + "px within tolerance)" : ""));
                                }
                            }
                        }
                        shots[i].Image.Dispose();
                    }
                    combos++;
                }
            }
            Console.WriteLine("VISUAL " + (fail == 0 ? "OK" : "FAILED " + fail) + " (" + combos + " combos)");
        }
        finally
        {
            try { Cursor.Position = oldCursor; } catch { }
        }
        return fail == 0 ? 0 : 1;
    }
}