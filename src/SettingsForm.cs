using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuickSnip
{
    /// <summary>
    /// 设置窗：左侧竖排分类（快捷键 / 选项卡 / 通用 / 数据），右侧卡片式内容。
    /// 四页控件一次性建好，切页只改 Visible —— 这样在任何页改的东西都能一起保存。
    /// </summary>
    public class SettingsForm : Form
    {
        public Store Store;

        // 快捷键
        RButton btnKeyJson, btnKeyClip, btnKeyLib, btnKeySm4, btnKeySites;
        Label[] keyStatusLabels = new Label[5];
        RButton[] keyRecommendButtons = new RButton[5];
        string hkJson = "", hkClip = "", hkLib = "", hkSm4 = "", hkSites = "";
        int capturing = 0;   // 0=无 1=JSON 2=剪贴板 3=文本快贴 4=SM4 5=网址快贴
        RButton captureBtn;   // 正在录制热键的按钮；焦点离开它或点保存时要结束录制
        string hotkey;
        // 快捷键页 5 行从左到右/从上到下的顺序：文本快贴 / 剪贴板 / 网址快贴 / JSON / SM4
        static readonly string[] hkPageKeys = new string[] { "lib", "clip", "sites", "json", "sm4" };
        static readonly int[] hkCaptureIds = new int[] { 3, 2, 5, 1, 4 };
        static readonly string[] hkNames = new string[] { "文本快贴页", "剪贴板页", "网址快贴", "JSON 页", "加解密页" };

        // 选项卡
        Label[] tabLabels = new Label[5];
        RButton[] tabIcons = new RButton[5];
        RToggle[] tabToggles = new RToggle[5];
        string[] tabRowKey = new string[5];
        RButton[] tabUp = new RButton[5], tabDn = new RButton[5];
        Label tabCaption;                  // 「已停用」分区小标题
        Label tabHint;                     // 分区说明（随行数移动）
        RButton tabEnableAll;              // 全部启用
        Panel tabDivider;                  // 「已停用」上方分隔线
        Timer tabFlash;
        int tabFlashRow = -1;
        int tabFlashStep;

        // 通用
        RToggle tgAuto, tgClip, tgTrayAll;
        InputBox clipExcludeBox;
        int autoState;          // 1=已开启 0=未开启 -1=读不到（权限/异常）
        PickBox cbTheme;
        PickBox cbKeep;
        readonly List<int> keepDaysValues = new List<int>(new int[] { 0, 7, 30, 90 });

        // 数据
        Label lblPath, lblDir, dataMsg, lblBackupDir, lblUsage;
        PickBox cbAutoMode, cbAutoKeep;
        string backupDirValue = "";
        readonly List<int> autoModeValues = new List<int>(new int[] { 0, 1, 2 });
        readonly List<int> autoKeepValues = new List<int>(new int[] { 3, 5, 10 });

        // 成就
        AchView achView;

        // 框架
        RButton navKey, navTab, navGen, navData, navAch, btnClose;
        Panel body, pgKey, pgTab, pgGen, pgData, pgAch;
        readonly System.Collections.Generic.List<Control> cardHosts = new System.Collections.Generic.List<Control>();
        int section = 0;
        bool loading = false;
        string tabOrderBackup = "";
        bool tabJsonBackup, tabClipBackup, tabLibBackup, tabSm4Backup, tabSitesBackup;
        ToolTip tips = new ToolTip();

        const int DW = 760, DH = 560;

        public SettingsForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.Px(DW), Theme.Px(DH));
            KeyPreview = true;

            PassLabel t = new PassLabel();
            t.Text = "设置";
            t.Font = Theme.F(12f, FontStyle.Bold);
            t.ForeColor = Theme.Text;
            t.BackColor = Color.Transparent;
            t.SetBounds(Theme.Px(26), Theme.Px(20), Theme.Px(240), Theme.Px(30));
            Controls.Add(t);

            btnClose = new RButton();
            btnClose.Kind = BtnKind.Subtle;
            btnClose.Borderless = true;
            btnClose.Icon = "Clear";
            btnClose.IconScale = 0.52f;
            btnClose.SetBounds(Theme.Px(DW - 46), Theme.Px(16), Theme.Px(28), Theme.Px(28));
            btnClose.Click += delegate { CancelOut(); };
            Controls.Add(btnClose);
            tips.SetToolTip(btnClose, "关闭");

            body = new BuffPanel();
            body.SetBounds(Theme.Px(186), Theme.Px(80), Theme.Px(548), Theme.Px(402));
            Controls.Add(body);
            CardBack(body);

            pgKey = MkPage(body);
            pgTab = MkPage(body);
            pgGen = MkPage(body);
            pgData = MkPage(body);
            pgAch = MkPage(body);

            BuildHotkeyPage(pgKey);
            BuildTabPage(pgTab);
            BuildGeneralPage(pgGen);
            BuildDataPage(pgData);
            BuildAchievementsPage(pgAch);

            navKey = MkNav("快捷键", "key-return", 84);
            navTab = MkNav("选项卡", "tabs", 128);
            navGen = MkNav("通用", "Settings", 172);
            navData = MkNav("数据", "file", 216);
            navAch = MkNav("成就", "trophy", 260);
            navKey.Click += delegate { SetSection(0); };
            navTab.Click += delegate { SetSection(1); };
            navGen.Click += delegate { SetSection(2); };
            navData.Click += delegate { SetSection(3); };
            navAch.Click += delegate { SetSection(4); };

            RButton ok = new RButton(); ok.Text = "保存"; ok.Kind = BtnKind.Primary;
            ok.SetBounds(Theme.Px(520), Theme.Px(498), Theme.Px(110), Theme.Px(38));
            ok.Click += delegate { Apply(); };
            Controls.Add(ok);

            RButton cancel = new RButton(); cancel.Text = "取消";
            cancel.SetBounds(Theme.Px(642), Theme.Px(498), Theme.Px(110), Theme.Px(38));
            cancel.Click += delegate { CancelOut(); };
            Controls.Add(cancel);

            Label ver = new Label();
            ver.Text = "快贴  v" + App.Version;
            ver.Font = Theme.F(8.6f);
            ver.ForeColor = Theme.Dim2;
            ver.BackColor = Color.Transparent;
            ver.SetBounds(Theme.Px(26), Theme.Px(506), Theme.Px(300), Theme.Px(22));
            Controls.Add(ver);

            KeyDown += SettingsKeyDown;
            Deactivate += delegate { if (capturing != 0) StopCapture(); };
            Shown += delegate { LoadFromStore(); SetSection(0); };
            cbTheme.SelectedIndexChanged += delegate
            {
                if (loading || !Visible) return;
                Theme.Switch(ThemeName(cbTheme.SelectedIndex));
                SyncCardColors();
            };
            body.Resize += delegate { Theme.RoundControl(body, Theme.Px(12)); };
        }

        // ---------- 框架 ----------

        Panel MkPage(Control parent)
        {
            BuffPanel p = new BuffPanel();
            p.AutoScroll = true;
            Theme.DarkScroll(p);
            p.SetBounds(Theme.Px(1), Theme.Px(1), Theme.Px(546), Theme.Px(400));
            p.Visible = false;
            parent.Controls.Add(p);
            CardBack(p);
            return p;
        }

        /// <summary>
        /// 卡片容器统一底色：BackColor 必须是 Theme.Card，否则子控件（RButton / PickBox）
        /// 同步父容器底色时会拿到系统灰，在圆角外面露出一圈灰色矩形。
        /// 切主题时面板 BackColor 不会被自动重映射，所以 Paint 里再按当前主题填一遍。
        /// </summary>
        void CardBack(Control c)
        {
            cardHosts.Add(c);
            c.BackColor = Theme.Card;
            c.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Card);
            };
        }

        /// <summary>换主题后把卡片底色和子控件底色重新对一遍。</summary>
        void SyncCardColors()
        {
            for (int i = 0; i < cardHosts.Count; i++)
            {
                Control c = cardHosts[i];
                if (c == null || c.IsDisposed) continue;
                try { c.BackColor = Theme.Card; }
                catch { }
            }
            ApplyChildColors(this);
        }

        static void ApplyChildColors(Control parent)
        {
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                Control c = parent.Controls[i];
                if (c == null) continue;
                RButton rb = c as RButton;
                if (rb != null) { try { rb.BackColor = parent.BackColor; rb.Invalidate(); } catch { } }
                if (c.HasChildren) ApplyChildColors(c);
            }
        }

        RButton MkNav(string text, string icon, int y)
        {
            RButton b = new RButton();
            b.Text = text;
            b.Icon = icon;
            b.IconLeftOfText = true;
            b.IconScale = 0.55f;
            b.LeftAlign = true;
            b.Font = Theme.F(9.5f);
            b.Kind = BtnKind.Subtle;
            b.SetBounds(Theme.Px(20), Theme.Px(y), Theme.Px(150), Theme.Px(38));
            Controls.Add(b);
            return b;
        }

        void SetSection(int i)
        {
            if (capturing != 0) StopCapture();
            section = i;
            pgKey.Visible = (i == 0);
            pgTab.Visible = (i == 1);
            pgGen.Visible = (i == 2);
            pgData.Visible = (i == 3);
            pgAch.Visible = (i == 4);
            if (pgKey.Visible) pgKey.BringToFront();
            if (pgTab.Visible) pgTab.BringToFront();
            if (pgGen.Visible) pgGen.BringToFront();
            if (pgData.Visible) pgData.BringToFront();
            if (pgAch.Visible) pgAch.BringToFront();
            if (pgAch.Visible && achView != null) achView.Invalidate();
            navKey.Kind = i == 0 ? BtnKind.Pill : BtnKind.Subtle;
            navTab.Kind = i == 1 ? BtnKind.Pill : BtnKind.Subtle;
            navGen.Kind = i == 2 ? BtnKind.Pill : BtnKind.Subtle;
            navData.Kind = i == 3 ? BtnKind.Pill : BtnKind.Subtle;
            navAch.Kind = i == 4 ? BtnKind.Pill : BtnKind.Subtle;
            navKey.Invalidate(); navTab.Invalidate(); navGen.Invalidate(); navData.Invalidate(); navAch.Invalidate();
        }

        Label MkLabel(Control parent, string text, float size, Color c, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.F(size);
            l.ForeColor = c;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.SetBounds(Theme.Px(x), Theme.Px(y), Theme.Px(w), Theme.Px(h));
            parent.Controls.Add(l);
            return l;
        }

        RButton MkKeyButton(Control parent, int x, int y, int w, int id)
        {
            RButton b = new RButton();
            b.Kind = BtnKind.Ghost;
            b.SetBounds(Theme.Px(x), Theme.Px(y), Theme.Px(w), Theme.Px(34));
            b.Click += delegate { BeginCapture(id, b); };
            parent.Controls.Add(b);
            return b;
        }

        void BeginCapture(int id, RButton b)
        {
            // 录制中又点另一个热键按钮：先把上一个按钮的提示和热键状态收干净
            if (capturing != 0) StopCapture();
            capturing = id;
            captureBtn = b;
            // 录制期间必须真正注销全局热键：注册过的组合键会被系统吞掉，窗口收不到按键
            App.HotkeyRecording = true;
            App.SuspendHotkeys();
            // 录制时焦点被鼠标切走（点别的输入框/页签/按钮、打开文件对话框）也要立刻恢复全局热键；
            // 只靠 KeyDown 里检查 ActiveControl 的话，切走后热键会一直保持注销，直到关窗或再敲一次键。
            b.Leave -= CaptureButtonLeft;
            b.Leave += CaptureButtonLeft;
            b.Text = "请按下组合键…";
            RefreshHotkeyStatuses();
            b.Focus();
        }

        void CaptureButtonLeft(object sender, EventArgs e)
        {
            if (capturing != 0 && ReferenceEquals(sender, captureBtn)) StopCapture();
        }

        // ---------- 页 1：快捷键 ----------

        void BuildHotkeyPage(Panel p)
        {
            MkLabel(p, "全局快捷键", 9.2f, Theme.Dim, 20, 12, 300, 22);

            string[] names = new string[] { "文本快贴", "超级剪切板", "网址快贴", "JSON 格式化", "SM4 加解密" };
            string[] iconNames = new string[] { "file-txt", "notepad", "globe", "json", "lock-o" };
            int[] ys = new int[] { 36, 100, 164, 228, 292 };
            for (int i = 0; i < names.Length; i++)
            {
                RButton icon = new RButton();
                icon.Text = ""; icon.Icon = iconNames[i]; icon.IconScale = 0.56f;
                icon.Kind = BtnKind.Ghost; icon.TabStop = false;
                icon.SetBounds(Theme.Px(20), Theme.Px(ys[i] + 3), Theme.Px(22), Theme.Px(26));
                p.Controls.Add(icon);
                MkLabel(p, names[i], 9.5f, Theme.Dim, 48, ys[i] + 2, 142, 26);

                Label st = MkLabel(p, "", 8.0f, Theme.Dim2, 196, ys[i] + 35, 334, 27);
                st.Name = "hkStatus";
                st.TextAlign = ContentAlignment.TopLeft;
                keyStatusLabels[i] = st;

                RButton rec = new RButton();
                rec.Name = "hkRecommend";
                rec.Kind = BtnKind.Ghost;
                rec.Font = Theme.F(8.2f);
                rec.TabStop = false;
                rec.SetBounds(Theme.Px(384), Theme.Px(ys[i]), Theme.Px(140), Theme.Px(34));
                rec.Visible = false;
                int slot = i;
                rec.Click += delegate { ApplyKeyRecommendation(slot); };
                p.Controls.Add(rec);
                keyRecommendButtons[i] = rec;
            }

            btnKeyLib = MkKeyButton(p, 196, ys[0], 180, 3);
            btnKeyClip = MkKeyButton(p, 196, ys[1], 180, 2);
            btnKeySites = MkKeyButton(p, 196, ys[2], 180, 5);
            btnKeyJson = MkKeyButton(p, 196, ys[3], 180, 1);
            btnKeySm4 = MkKeyButton(p, 196, ys[4], 180, 4);

            Label hint = MkLabel(p, "点按钮再按组合键；Esc 取消。每行下方显示当前状态，被占用时可点右侧推荐键一键填入，再点「保存」生效。",
                                 8.4f, Theme.Dim2, 20, 362, 506, 30);
            hint.TextAlign = ContentAlignment.TopLeft;
        }

        string PendingHotkey(int slot)
        {
            switch (slot)
            {
                case 0: return hkLib == null ? "" : hkLib.Trim();
                case 1: return hkClip == null ? "" : hkClip.Trim();
                case 2: return hkSites == null ? "" : hkSites.Trim();
                case 3: return hkJson == null ? "" : hkJson.Trim();
                case 4: return hkSm4 == null ? "" : hkSm4.Trim();
                default: return "";
            }
        }

        string StoredHotkey(int slot)
        {
            if (Store == null) return "";
            string v;
            switch (slot)
            {
                case 0: v = Store.LibHotkey; break;
                case 1: v = Store.ClipHotkey; break;
                case 2: v = Store.SitesHotkey; break;
                case 3: v = Store.JsonHotkey; break;
                case 4: v = Store.Sm4Hotkey; break;
                default: v = ""; break;
            }
            return v == null ? "" : v.Trim();
        }

        void SetPendingHotkey(int slot, string value)
        {
            value = value == null ? "" : value.Trim();
            switch (slot)
            {
                case 0: hkLib = value; break;
                case 1: hkClip = value; break;
                case 2: hkSites = value; break;
                case 3: hkJson = value; break;
                case 4: hkSm4 = value; break;
            }
        }

        /// <summary>待保存的热键是否与本页其它行或片段热键重复；返回占用者名称，无冲突返回 null。</summary>
        string PendingHotkeyConflictName(int slot, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (Hotkeys.IsBuiltinSearchKey(key)) return "内置搜索快捷键";
            for (int j = 0; j < 5; j++)
            {
                if (j == slot) continue;
                if (Hotkeys.Same(key, PendingHotkey(j))) return hkNames[j];
            }
            if (Store != null && Store.Snippets != null)
            {
                for (int k = 0; k < Store.Snippets.Count; k++)
                {
                    Snippet sn = Store.Snippets[k];
                    if (sn != null && !string.IsNullOrEmpty(sn.Hotkey) && Hotkeys.Same(key, sn.Hotkey))
                        return "片段「" + sn.Title + "」";
                }
            }
            return null;
        }

        List<string> PendingTakenHotkeys()
        {
            List<string> taken = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                string k = PendingHotkey(i);
                if (k.Length > 0) taken.Add(k);
            }
            if (Store != null && Store.Snippets != null)
            {
                for (int i = 0; i < Store.Snippets.Count; i++)
                {
                    Snippet sn = Store.Snippets[i];
                    if (sn != null && !string.IsNullOrEmpty(sn.Hotkey)) taken.Add(sn.Hotkey);
                }
            }
            return taken;
        }

        void ApplyKeyRecommendation(int slot)
        {
            if (slot < 0 || slot >= keyRecommendButtons.Length) return;
            string alt = keyRecommendButtons[slot] == null ? null : keyRecommendButtons[slot].Tag as string;
            if (string.IsNullOrEmpty(alt)) return;
            if (capturing != 0) StopCapture();
            SetPendingHotkey(slot, alt);
            ShowKeys();
        }

        void HideKeyRecommendation(int slot)
        {
            if (keyRecommendButtons[slot] == null) return;
            keyRecommendButtons[slot].Visible = false;
            keyRecommendButtons[slot].Tag = null;
        }

        void ShowKeyRecommendation(int slot, List<string> suggestions)
        {
            RButton rec = keyRecommendButtons[slot];
            if (rec == null) return;
            if (suggestions == null || suggestions.Count == 0)
            {
                HideKeyRecommendation(slot);
                return;
            }
            rec.Tag = suggestions[0];
            rec.Text = "改用 " + suggestions[0];
            rec.Visible = true;
            rec.Invalidate();
        }

        /// <summary>刷新快捷键页每行的状态：已注册 / 被占用 / 自动降级 / 未启用 / 未保存，以及可点击的推荐替代键。</summary>
        void RefreshHotkeyStatuses()
        {
            if (keyStatusLabels == null || keyStatusLabels[0] == null) return;
            List<string> pendingTaken = PendingTakenHotkeys();
            for (int slot = 0; slot < 5; slot++)
            {
                Label lb = keyStatusLabels[slot];
                if (lb == null) continue;
                string pending = PendingHotkey(slot);
                if (capturing == hkCaptureIds[slot])
                {
                    lb.Text = "录制中…请按下组合键";
                    lb.ForeColor = Theme.Accent;
                    HideKeyRecommendation(slot);
                    continue;
                }
                if (!Hotkeys.Same(pending, StoredHotkey(slot)))
                {
                    if (pending.Length == 0)
                    {
                        lb.Text = "未设置热键，点「保存」后生效";
                        lb.ForeColor = Theme.Dim2;
                        HideKeyRecommendation(slot);
                        continue;
                    }
                    uint pm, pv;
                    if (!Hotkeys.Parse(pending, out pm, out pv))
                    {
                        lb.Text = "格式无法识别，请重新录制";
                        lb.ForeColor = Theme.Danger;
                        HideKeyRecommendation(slot);
                        continue;
                    }
                    string owner = PendingHotkeyConflictName(slot, pending);
                    if (owner != null)
                    {
                        lb.Text = "与" + owner + "重复，请换一个";
                        lb.ForeColor = Theme.Danger;
                        ShowKeyRecommendation(slot, HotkeyAdvisor.Recommend(pending, pendingTaken, App.ProbeHotkeyFree, 3));
                        continue;
                    }
                    lb.Text = "未保存，点「保存」后生效";
                    lb.ForeColor = Theme.Dim;
                    HideKeyRecommendation(slot);
                    continue;
                }
                PageHotkeyStatus sts = App.GetPageHotkeyStatus(hkPageKeys[slot]);
                if (sts == null)
                {
                    lb.Text = "保存后显示注册状态";
                    lb.ForeColor = Theme.Dim2;
                    HideKeyRecommendation(slot);
                    continue;
                }
                lb.Text = sts.Message;
                if (sts.HasProblem)
                {
                    lb.ForeColor = Theme.Danger;
                    string probeKey = sts.RequestedKey == null || sts.RequestedKey.Length == 0 ? pending : sts.RequestedKey;
                    // 按当前所有页面热键重新筛一遍，避免状态表里较早生成的推荐键与后来 SM4 自动降级选中的键撞车
                    List<string> sug = HotkeyAdvisor.Recommend(probeKey, pendingTaken, App.ProbeHotkeyFree, 3);
                    if (sug.Count == 0 && sts.Suggestions != null) sug = sts.Suggestions;
                    ShowKeyRecommendation(slot, sug);
                }
                else
                {
                    lb.ForeColor = sts.State == HotkeyState.Registered ? Theme.Accent
                                 : sts.State == HotkeyState.Fallback ? Theme.Dim : Theme.Dim2;
                    HideKeyRecommendation(slot);
                }
            }
        }

        // ---------- 页 2：选项卡 ----------

        // ---------- 页 2：选项卡 ----------

        void BuildTabPage(Panel p)
        {
            // 三列共用一个行高，所有控件的垂直中心都落在 ys[i] + ROW / 2 上；
            // 表头也按各自控件的中心线对齐，别让「启用 / 停用」「排序」飘在列外面。
            const int ROW = 26;
            const int tgX = 266, tgW = 38;
            const int upX = 340, dnX = 376, arrowW = 32, arrowH = 26;
            int tgCenter = tgX + tgW / 2;                          // 285
            int sortCenter = (upX + dnX + arrowW) / 2;             // 374

            MkLabel(p, "选项卡", 8.6f, Theme.Dim2, 20, 14, 180, 24);
            MkLabel(p, "启用 / 停用", 8.6f, Theme.Dim2, tgCenter - 45, 14, 90, 24).TextAlign = ContentAlignment.MiddleCenter;
            MkLabel(p, "排序", 8.6f, Theme.Dim2, sortCenter - 45, 14, 90, 24).TextAlign = ContentAlignment.MiddleCenter;

            // 「已停用」分区小标题：具体位置由 RefreshTabRows 按启用行数动态摆放
            tabCaption = MkLabel(p, "已停用", 8.6f, Theme.Dim2, 20, 50, 160, 24);
            tabCaption.Visible = false;
            tabDivider = new Panel();
            tabDivider.BackColor = Theme.Border;
            tabDivider.SetBounds(Theme.Px(20), Theme.Px(40), Theme.Px(500), Theme.Px(1));
            tabDivider.Visible = false;
            p.Controls.Add(tabDivider);

            int[] ys = new int[] { 50, 90, 130, 170, 210 };
            for (int i = 0; i < 5; i++)
            {
                int slot = i;
                tabIcons[i] = new RButton();
                tabIcons[i].Text = ""; tabIcons[i].Icon = "json"; tabIcons[i].IconScale = 0.56f;
                tabIcons[i].Kind = BtnKind.Ghost; tabIcons[i].TabStop = false;
                tabIcons[i].SetBounds(Theme.Px(20), Theme.Px(ys[i]), Theme.Px(22), Theme.Px(ROW));
                p.Controls.Add(tabIcons[i]);
                tabLabels[i] = MkLabel(p, "", 9.2f, Theme.Dim, 48, ys[i], 172, ROW);
                tabToggles[i] = MkToggle(p, tgX, ys[i] + 2, "J", 22);
                // 开关一拨就重排：停用的立刻沉到「已停用」区，不用等保存。
                // 但不许把最后一个启用的也关掉——全关掉主界面会只剩一片空白且没有页签可点。
                tabToggles[i].CheckedChanged += delegate { OnTabToggle(slot); };

                RButton up = new RButton();
                up.Text = ""; up.Icon = "arrow-up"; up.IconScale = 0.55f;
                up.Kind = BtnKind.Ghost; up.TabStop = false;
                up.SetBounds(Theme.Px(upX), Theme.Px(ys[i] + 1), Theme.Px(arrowW), Theme.Px(arrowH));
                up.Click += delegate { MoveTabAt(slot, -1); };
                p.Controls.Add(up);
                tabUp[i] = up;

                RButton dn = new RButton();
                dn.Text = ""; dn.Icon = "arrow-down"; dn.IconScale = 0.55f;
                dn.Kind = BtnKind.Ghost; dn.TabStop = false;
                dn.SetBounds(Theme.Px(dnX), Theme.Px(ys[i] + 1), Theme.Px(arrowW), Theme.Px(arrowH));
                dn.Click += delegate { MoveTabAt(slot, 1); };
                p.Controls.Add(dn);
                tabDn[i] = dn;
            }

            tabHint = MkLabel(p, "启用的选项卡按上面的顺序显示在主界面顶部；停用的会放进「已停用」区，不参与排序。重新启用后回到它原来的位置，点「保存」生效。",
                              8.6f, Theme.Dim2, 20, 252, 500, 44);
            tabHint.TextAlign = ContentAlignment.TopLeft;

            tabEnableAll = new RButton();
            tabEnableAll.Text = "全部启用";
            tabEnableAll.Kind = BtnKind.Ghost;
            tabEnableAll.SetBounds(Theme.Px(20), Theme.Px(306), Theme.Px(96), Theme.Px(30));
            tabEnableAll.Click += delegate { EnableAllTabs(); };
            p.Controls.Add(tabEnableAll);

            RefreshTabRows();
        }

        RToggle MkToggle(Control parent, int x, int y, string text, int h)
        {
            RToggle g = new RToggle();
            g.Text = text;
            g.SetBounds(Theme.Px(x), Theme.Px(y), Theme.Px(38), Theme.Px(h));
            parent.Controls.Add(g);
            return g;
        }

        // ---------- 页 3：通用 ----------

        void BuildGeneralPage(Panel p)
        {

            MkLabel(p, "界面主题", 9.2f, Theme.Dim, 20, 16, 300, 22);
            cbTheme = new PickBox();
            cbTheme.Items.Add("跟随系统");
            cbTheme.Items.Add("浅色");
            cbTheme.Items.Add("深色");
            cbTheme.SetBounds(Theme.Px(20), Theme.Px(40), Theme.Px(320), Theme.Px(38));
            p.Controls.Add(cbTheme);

            MkLabel(p, "开机自动启动", 9.5f, Theme.Dim, 20, 96, 420, 21);
            tgAuto = new RToggle();
            tgAuto.SetBounds(Theme.Px(470), Theme.Px(96), Theme.Px(38), Theme.Px(21));
            p.Controls.Add(tgAuto);


            MkLabel(p, "插入后恢复原来的剪贴板内容", 9.5f, Theme.Dim, 20, 132, 430, 21);
            tgClip = new RToggle();
            tgClip.SetBounds(Theme.Px(470), Theme.Px(132), Theme.Px(38), Theme.Px(21));
            p.Controls.Add(tgClip);

            MkLabel(p, "始终显示所有托盘图标", 9.5f, Theme.Dim, 20, 168, 430, 21);
            tgTrayAll = new RToggle();
            tgTrayAll.SetBounds(Theme.Px(470), Theme.Px(168), Theme.Px(38), Theme.Px(21));
            p.Controls.Add(tgTrayAll);

            MkLabel(p, "维护", 8.6f, Theme.Dim2, 20, 212, 200, 20);
            RButton btnReplay = new RButton();
            btnReplay.Text = "重挂托盘图标";
            btnReplay.Kind = BtnKind.Ghost;
            btnReplay.Font = Theme.F(9f);
            btnReplay.SetBounds(Theme.Px(20), Theme.Px(236), Theme.Px(160), Theme.Px(38));
            btnReplay.Click += delegate { if (App.Instance != null) App.Instance.ReplayTray(); };
            p.Controls.Add(btnReplay);
            tips.SetToolTip(btnReplay, "如果托盘区看不到图标，点这里重新挂载");

            MkLabel(p, "剪贴板不记录的程序 / 窗口（每行一个关键字）", 9.2f, Theme.Dim, 20, 294, 496, 22);
            clipExcludeBox = new InputBox(true);
            clipExcludeBox.Padding = new Padding(Theme.Px(10), Theme.Px(6), Theme.Px(8), Theme.Px(6));
            clipExcludeBox.Placeholder = "例如：工商银行、网银、公司内网；程序名或窗口标题包含关键字就不记录";
            clipExcludeBox.Box.Font = Theme.F(9f);
            clipExcludeBox.Box.WordWrap = true;
            clipExcludeBox.SetBounds(Theme.Px(20), Theme.Px(320), Theme.Px(496), Theme.Px(76));
            p.Controls.Add(clipExcludeBox);
            Label clipHint = MkLabel(p, "密码管理器（KeePass、1Password、Bitwarden、LastPass 等）默认已排除。\n托盘右键「剪贴板记录」可临时暂停 5 分钟 / 15 分钟 / 直到重启。", 8.4f, Theme.Dim2, 20, 402, 496, 44);
            clipHint.TextAlign = ContentAlignment.TopLeft;

        }

        // ---------- 页 4：数据 ----------

        void BuildDataPage(Panel p)
        {
            MkLabel(p, "数据文件", 9.2f, Theme.Dim, 20, 16, 300, 22);
            lblPath = MkLabel(p, "", 9f, Theme.Text, 20, 40, 500, 22);
            lblDir = MkLabel(p, "", 8.6f, Theme.Dim2, 20, 62, 500, 22);

            RButton btnOpen = new RButton();
            btnOpen.Text = "打开所在文件夹";
            btnOpen.Kind = BtnKind.Ghost;
            btnOpen.Font = Theme.F(9f);
            btnOpen.SetBounds(Theme.Px(20), Theme.Px(96), Theme.Px(150), Theme.Px(38));
            btnOpen.Click += delegate { OpenDataFolder(); };
            p.Controls.Add(btnOpen);

            RButton btnExportBackup = new RButton();
            btnExportBackup.Text = "导出完整备份";
            btnExportBackup.Kind = BtnKind.Ghost;
            btnExportBackup.Font = Theme.F(9f);
            btnExportBackup.SetBounds(Theme.Px(180), Theme.Px(96), Theme.Px(150), Theme.Px(38));
            btnExportBackup.Click += delegate { ExportBackup(); };
            p.Controls.Add(btnExportBackup);
            tips.SetToolTip(btnExportBackup, "导出文本快贴、剪贴板收藏文本、网址快贴（含图标）、成就到一个 JSON 文件");

            RButton btnImportBackup = new RButton();
            btnImportBackup.Text = "导入完整备份";
            btnImportBackup.Kind = BtnKind.Ghost;
            btnImportBackup.Font = Theme.F(9f);
            btnImportBackup.SetBounds(Theme.Px(340), Theme.Px(96), Theme.Px(150), Theme.Px(38));
            btnImportBackup.Click += delegate { ImportBackup(btnImportBackup); };
            p.Controls.Add(btnImportBackup);
            tips.SetToolTip(btnImportBackup, "从完整备份文件合并导入或替换恢复");

            // 剪贴板历史默认永久保留；这里可以按天数自动清。收藏的条目不受影响。
            MkLabel(p, "剪贴板历史保留", 9.2f, Theme.Dim, 20, 146, 300, 22);
            cbKeep = new PickBox();
            cbKeep.Items.AddRange(new string[] { "永久", "7 天", "30 天", "90 天" });
            cbKeep.Placeholder = "剪贴板保留";
            cbKeep.Font = Theme.F(9f);
            cbKeep.SetBounds(Theme.Px(20), Theme.Px(172), Theme.Px(200), Theme.Px(38));
            p.Controls.Add(cbKeep);
            tips.SetToolTip(cbKeep, "只保留最近多少天的剪贴板记录，收藏的条目永远保留。改小后会立即清理一次。");

            dataMsg = MkLabel(p, "", 8.8f, Theme.Accent, 20, 228, 500, 40);
            dataMsg.TextAlign = ContentAlignment.TopLeft;

            Label hint = MkLabel(p, "「导出完整备份」生成一个单行 JSON 文件，包含：文本快贴（片段和分组）、剪贴板收藏的文本、网址快贴（含图标）、成就。\n全局设置、剪贴板收藏的图片/文件、未收藏的剪贴板历史、JSON 历史、SM4 历史不包含在内。\n导入时可选「合并导入」或「替换恢复」；替换恢复前会自动先备份当前数据。",
                                 8.4f, Theme.Dim2, 20, 274, 500, 92);
            hint.TextAlign = ContentAlignment.TopLeft;

            // 自动完整备份
            MkLabel(p, "自动完整备份", 9.2f, Theme.Dim, 20, 388, 300, 22);
            cbAutoMode = new PickBox();
            cbAutoMode.Items.AddRange(new string[] { "关闭", "每次退出", "每周一次" });
            cbAutoMode.Placeholder = "自动备份";
            cbAutoMode.Font = Theme.F(9f);
            cbAutoMode.SetBounds(Theme.Px(20), Theme.Px(412), Theme.Px(150), Theme.Px(38));
            p.Controls.Add(cbAutoMode);
            tips.SetToolTip(cbAutoMode, "关闭 / 每次退出自动备份 / 每周首次启动或退出时备份一次");

            RButton btnBackupDir = new RButton();
            btnBackupDir.Text = "选择目录";
            btnBackupDir.Kind = BtnKind.Ghost;
            btnBackupDir.Font = Theme.F(9f);
            btnBackupDir.SetBounds(Theme.Px(182), Theme.Px(412), Theme.Px(130), Theme.Px(38));
            btnBackupDir.Click += delegate { PickBackupDir(); };
            p.Controls.Add(btnBackupDir);
            tips.SetToolTip(btnBackupDir, "自动备份保存的目录；不选则使用数据目录下的 backups 文件夹");

            cbAutoKeep = new PickBox();
            cbAutoKeep.Items.AddRange(new string[] { "保留 3 份", "保留 5 份", "保留 10 份" });
            cbAutoKeep.Placeholder = "保留份数";
            cbAutoKeep.Font = Theme.F(9f);
            cbAutoKeep.SetBounds(Theme.Px(324), Theme.Px(412), Theme.Px(140), Theme.Px(38));
            p.Controls.Add(cbAutoKeep);
            tips.SetToolTip(cbAutoKeep, "只保留最近 N 份自动备份，更早的自动删除");

            lblBackupDir = MkLabel(p, "", 8.5f, Theme.Dim2, 20, 454, 500, 22);
            Label autoHint = MkLabel(p, "开启后按所选频率自动生成完整备份文件（内容与「导出完整备份」一致），并只保留最近 N 份。", 8.4f, Theme.Dim2, 20, 478, 500, 34);
            autoHint.TextAlign = ContentAlignment.TopLeft;

            // 占用与清理 + 排障
            MkLabel(p, "数据占用与清理", 9.2f, Theme.Dim, 20, 528, 300, 22);
            lblUsage = MkLabel(p, "", 8.6f, Theme.Dim2, 20, 552, 500, 40);
            lblUsage.TextAlign = ContentAlignment.TopLeft;
            RButton btnCleanup = new RButton();
            btnCleanup.Text = "清理旧备份与残留";
            btnCleanup.Kind = BtnKind.Ghost;
            btnCleanup.Font = Theme.F(9f);
            btnCleanup.SetBounds(Theme.Px(20), Theme.Px(596), Theme.Px(180), Theme.Px(38));
            btnCleanup.Click += delegate { CleanupData(); };
            p.Controls.Add(btnCleanup);
            tips.SetToolTip(btnCleanup, "清理旧备份副本、损坏文件、无主剪贴板图片和 favicon；当前数据不受影响");

            RButton btnLog = new RButton();
            btnLog.Text = "打开日志";
            btnLog.Kind = BtnKind.Ghost;
            btnLog.Font = Theme.F(9f);
            btnLog.SetBounds(Theme.Px(210), Theme.Px(596), Theme.Px(110), Theme.Px(38));
            btnLog.Click += delegate { OpenLogFile(); };
            p.Controls.Add(btnLog);
            tips.SetToolTip(btnLog, "用记事本打开程序目录下的 quicksnip.log");

            RButton btnDiag = new RButton();
            btnDiag.Text = "导出诊断信息";
            btnDiag.Kind = BtnKind.Ghost;
            btnDiag.Font = Theme.F(9f);
            btnDiag.SetBounds(Theme.Px(330), Theme.Px(596), Theme.Px(150), Theme.Px(38));
            btnDiag.Click += delegate { ExportDiagnostics(); };
            p.Controls.Add(btnDiag);
            tips.SetToolTip(btnDiag, "导出版本、系统、热键状态和数据占用，不包含正文/密钥/用户名路径");
        }

        void BuildAchievementsPage(Panel p)
        {
            achView = new AchView();
            achView.SetBounds(Theme.Px(0), Theme.Px(0), Theme.Px(520), achView.ContentHeight);
            p.Controls.Add(achView);
        }
        static string KeepDaysLabel(int days)
        {
            return days <= 0 ? "永久" : days + " 天";
        }

        /// <summary>把配置里的保留天数同步到下拉框；非预设值（如旧版本或手改配置的 15 天）
        /// 临时插入一个对应选项，避免打开设置再保存时被悄悄改成相邻的 7/30 天而被提前清理。</summary>
        void SyncKeepBox()
        {
            if (cbKeep == null || Store == null) return;
            int days = Store.ClipKeepDays;
            if (days < 0) days = 0;
            if (days > Store.MaxClipKeepDays) days = Store.MaxClipKeepDays;
            int idx = keepDaysValues.IndexOf(days);
            if (idx < 0)
            {
                idx = 0;
                while (idx < keepDaysValues.Count && keepDaysValues[idx] < days) idx++;
                keepDaysValues.Insert(idx, days);
                cbKeep.Items.Insert(idx, KeepDaysLabel(days));
            }
            cbKeep.SelectedIndex = idx;
        }

        void RefreshDataPage()
        {
            if (lblPath == null) return;
            string path = Store != null ? Store.DataPath : "";
            if (string.IsNullOrEmpty(path)) { lblPath.Text = "未知路径"; lblDir.Text = ""; return; }
            lblPath.Text = Path.GetFileName(path);
            lblDir.Text = Path.GetDirectoryName(path);
            if (Store != null)
            {
                backupDirValue = Store.AutoBackupDir ?? "";
                if (cbAutoMode != null)
                {
                    int mode = Store.AutoBackupMode;
                    if (mode < 0 || mode > 2) mode = 0;
                    cbAutoMode.SelectedIndex = autoModeValues.IndexOf(mode);
                }
                if (cbAutoKeep != null)
                {
                    int keep = AutoBackupService.NormalizeKeep(Store.AutoBackupKeep);
                    int idx = autoKeepValues.IndexOf(keep);
                    if (idx < 0)
                    {
                        // 非预设值（旧版本或手改配置）插到对应位置，不能覆盖 3/5/10 预设项，否则“10 份”选项会消失
                        idx = 0;
                        while (idx < autoKeepValues.Count && autoKeepValues[idx] < keep) idx++;
                        autoKeepValues.Insert(idx, keep);
                        cbAutoKeep.Items.Insert(idx, "保留 " + keep + " 份");
                    }
                    cbAutoKeep.SelectedIndex = idx;
                }
                if (lblBackupDir != null)
                    lblBackupDir.Text = "自动备份目录：" + (backupDirValue.Length > 0 ? backupDirValue : AutoBackupService.ResolveDir(Store) + "（默认）");
                RefreshUsage();
            }
        }

        void RefreshUsage()
        {
            if (lblUsage == null || Store == null) return;
            try
            {
                DataStats st = DataMaintenanceService.GetStats(Store);
                string text = "当前数据约 " + DataMaintenanceService.FormatBytes(st.TotalBytes)
                    + "（主数据 " + DataMaintenanceService.FormatBytes(st.MainBytes)
                    + "，剪贴板 " + DataMaintenanceService.FormatBytes(st.ClipBytes + st.ClipsBytes)
                    + "，网址与图标 " + DataMaintenanceService.FormatBytes(st.SitesBytes + st.FaviconsBytes)
                    + "，自动备份 " + DataMaintenanceService.FormatBytes(st.BackupBytes) + "）";
                if (st.CleanableFiles > 0)
                    text += "\r\n可清理旧备份/残留文件 " + st.CleanableFiles + " 个，约 " + DataMaintenanceService.FormatBytes(st.CleanableBytes);
                else text += "\r\n没有需要清理的旧备份或残留文件";
                lblUsage.Text = text;
            }
            catch (Exception ex) { lblUsage.Text = "统计失败：" + ex.Message; }
        }

        void PickBackupDir()
        {
            try
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "选择自动完整备份保存目录";
                    dlg.ShowNewFolderButton = true;
                    string cur = backupDirValue;
                    if (string.IsNullOrEmpty(cur) && Store != null) cur = AutoBackupService.ResolveDir(Store);
                    if (!string.IsNullOrEmpty(cur) && Directory.Exists(cur)) dlg.SelectedPath = cur;
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    backupDirValue = dlg.SelectedPath ?? "";
                    if (lblBackupDir != null)
                        lblBackupDir.Text = "自动备份目录：" + (backupDirValue.Length > 0 ? backupDirValue : AutoBackupService.ResolveDir(Store) + "（默认）");
                }
            }
            catch (Exception ex)
            {
                dataMsg.ForeColor = Theme.Danger;
                dataMsg.Text = "选择备份目录失败：" + ex.Message;
            }
        }

        void CleanupData()
        {
            try
            {
                DataStats st = DataMaintenanceService.GetStats(Store);
                if (st.CleanableFiles <= 0)
                {
                    dataMsg.ForeColor = Theme.Accent;
                    dataMsg.Text = "没有需要清理的旧备份或残留文件";
                    return;
                }
                string ask = "将清理旧备份副本、损坏文件、无主剪贴板图片和未引用图标，共 " + st.CleanableFiles + " 个文件，约 "
                    + DataMaintenanceService.FormatBytes(st.CleanableBytes) + "。\r\n当前片段、收藏和网址数据不受影响，继续吗？";
                if (!ConfirmForm.Ask(this, "清理数据", ask, "清理")) return;
                CleanupResult r = DataMaintenanceService.Cleanup(Store);
                dataMsg.ForeColor = Theme.Accent;
                dataMsg.Text = "已清理 " + r.DeletedFiles + " 个文件，释放 " + DataMaintenanceService.FormatBytes(r.FreedBytes);
                RefreshUsage();
            }
            catch (Exception ex)
            {
                dataMsg.ForeColor = Theme.Danger;
                dataMsg.Text = "清理失败：" + ex.Message;
            }
        }

        void OpenLogFile()
        {
            try
            {
                string p = Log.Path;
                if (!File.Exists(p)) File.WriteAllText(p, "", new UTF8Encoding(false));
                Process.Start("notepad.exe", "\"" + p + "\"");
            }
            catch (Exception ex)
            {
                dataMsg.ForeColor = Theme.Danger;
                dataMsg.Text = "打开日志失败：" + ex.Message;
            }
        }

        void ExportDiagnostics()
        {
            try
            {
                using (SaveFileDialog dlg = new SaveFileDialog())
                {
                    dlg.Title = "导出诊断信息";
                    dlg.Filter = "文本文件|*.txt";
                    dlg.FileName = "QuickSnip-诊断-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    File.WriteAllText(dlg.FileName, DiagnosticsService.BuildReport(Store), new UTF8Encoding(false));
                    dataMsg.ForeColor = Theme.Accent;
                    dataMsg.Text = "已导出诊断信息：" + Path.GetFileName(dlg.FileName);
                }
            }
            catch (Exception ex)
            {
                dataMsg.ForeColor = Theme.Danger;
                dataMsg.Text = "导出诊断信息失败：" + ex.Message;
            }
        }

        void OpenDataFolder()
        {
            try
            {
                string path = Store != null ? Store.DataPath : "";
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    dataMsg.ForeColor = Theme.Danger;
                    dataMsg.Text = "找不到数据文件";
                    return;
                }
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex)
            {
                dataMsg.ForeColor = Theme.Danger;
                dataMsg.Text = "打开失败：" + ex.Message;
            }
        }

        void ExportBackup()
        {
            if (Store == null) { dataMsg.ForeColor = Theme.Danger; dataMsg.Text = "数据还没初始化"; return; }
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = "导出完整备份";
                d.Filter = "QuickSnip 完整备份 (*.json)|*.json|所有文件 (*.*)|*.*";
                d.FileName = "QuickSnip-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    BackupService.WriteBackupFile(d.FileName, Store, App.Version);
                    dataMsg.ForeColor = Theme.Accent;
                    dataMsg.Text = "完整备份已导出：" + Path.GetFileName(d.FileName);
                }
                catch (Exception ex)
                {
                    dataMsg.ForeColor = Theme.Danger;
                    dataMsg.Text = "导出失败：" + ex.Message;
                }
            }
        }

        void ImportBackup(RButton anchor)
        {
            if (Store == null) { dataMsg.ForeColor = Theme.Danger; dataMsg.Text = "数据还没初始化"; return; }
            string path;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "导入完整备份";
                d.Filter = "QuickSnip 完整备份 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.FileName;
            }
            BackupFile file;
            try { file = BackupService.ReadFile(path); }
            catch (Exception ex)
            {
                dataMsg.ForeColor = Theme.Danger;
                dataMsg.Text = "导入失败：" + ex.Message;
                return;
            }
            BackupSummary sum = file.Summary;
            dataMsg.ForeColor = Theme.Accent;
            dataMsg.Text = "备份：文本快贴 " + sum.SnippetCount + " 条 / 收藏文本 " + sum.PinnedTextCount
                + " 条 / 网址 " + sum.SiteCount + " 个（图标 " + sum.IconCount + " 个） / 成就 " + sum.AchievementTotal + " 次，请选择导入方式";

            ThemedMenu cm = new ThemedMenu();
            DeferDisposeMenu(cm);
            cm.AddItem("合并导入（保留当前数据）", delegate { ApplyBackup(file, false); });
            cm.AddItem("替换恢复（先自动备份当前数据）", delegate
            {
                if (!ConfirmForm.Ask(this, "替换恢复", "将用这份备份替换当前的文本快贴、剪贴板收藏文本、网址快贴和成就。\n替换前会先自动备份当前数据，继续？", "替换恢复")) return;
                ApplyBackup(file, true);
            });
            cm.Show(anchor, new Point(0, anchor.Height + Theme.Px(4)));
        }

        void DeferDisposeMenu(ThemedMenu cm)
        {
            cm.Closed += delegate
            {
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke((MethodInvoker)delegate { if (cm != null && !cm.IsDisposed) cm.Dispose(); });
                }
                catch { }
            };
        }

        void ApplyBackup(BackupFile file, bool replace)
        {
            string autoBak = "";
            try
            {
                if (replace)
                {
                    string dataFile = Store.DataPath;
                    if (string.IsNullOrEmpty(dataFile)) dataFile = Store.ResolveDataPath();
                    string dir = Path.GetDirectoryName(dataFile);
                    if (string.IsNullOrEmpty(dir)) dir = ".";
                    string baseName = "QuickSnip.before-restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    autoBak = Path.Combine(dir, baseName + ".json");
                    int n = 1;
                    while (File.Exists(autoBak)) { autoBak = Path.Combine(dir, baseName + "-" + (++n) + ".json"); }
                    BackupService.WriteBackupFile(autoBak, Store, App.Version);
                }
                BackupApplyResult r = file.Apply(Store, replace);
                dataMsg.ForeColor = Theme.Accent;
                string msg = (replace ? "已替换恢复" : "已合并导入") + "：文本快贴 " + r.SnippetsApplied + " 条、剪贴板收藏文本 " + r.PinnedTextApplied + " 条";
                if (r.PinnedTextSkipped > 0) msg += "（" + r.PinnedTextSkipped + " 条超出上限跳过）";
                msg += "、网址 " + r.SitesApplied + " 个";
                if (r.IconsApplied > 0) msg += "（图标 " + r.IconsApplied + " 个）";
                if (!string.IsNullOrEmpty(autoBak)) msg += "；原数据已备份为 " + Path.GetFileName(autoBak);
                dataMsg.Text = msg;
                if (achView != null) achView.Invalidate();
                RefreshUsage();
                if (App.Instance != null) App.Instance.ReloadAfterDataRestore();
            }
            catch (Exception ex)
            {
                dataMsg.ForeColor = Theme.Danger;
                dataMsg.Text = (replace ? "替换恢复失败：" : "合并导入失败：") + ex.Message;
            }
        }

        // ---------- 状态 ----------

        static int ThemeIndex(string name)
        {
            if (string.Equals(name, "light", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(name, "dark", StringComparison.OrdinalIgnoreCase)) return 2;
            return 0;
        }

        static string ThemeName(int idx)
        {
            if (idx == 1) return "light";
            if (idx == 2) return "dark";
            return "system";
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            try
            {
                Theme.ApplyWindowRegion(this);
                if (body != null) Theme.RoundControl(body, Theme.Px(12));
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (Store != null)
            {
                // 还原到最近一次成功保存的状态：没保存过时就是打开窗口前的快照；
                // 保存过但因热键/剪贴板/自启动问题留在窗口里时，快照已刷新为那次保存的值，
                // 之后改了一半再取消/关窗也能撤掉未保存的选项卡排序和主题预览。
                try { RestoreTabState(); } catch { }
                try { if (!string.IsNullOrEmpty(Store.ThemeMode)) Theme.Switch(Store.ThemeMode); } catch { }
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (App.HotkeyRecording)
            {
                App.HotkeyRecording = false;
                App.ResumeHotkeys();   // 录制中直接关窗也要把全局热键注册回来
            }
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            // tabFlash 是 55ms 的循环定时器，关窗后若还跑着会去碰已经销毁的 tabLabels。
            if (disposing && tabFlash != null)
            {
                try { tabFlash.Stop(); tabFlash.Dispose(); } catch { }
                tabFlash = null;
            }
            // tips 是窗口自带的 ToolTip，每开一次设置窗就新建一个，不释放会一直挂在
            // 原生窗口消息链上（每次泄漏一个 GDI 对象）。
            if (disposing && tips != null)
            {
                try { tips.Dispose(); } catch { }
                tips = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }

        void SettingsKeyDown(object sender, KeyEventArgs e)
        {
            if (capturing == 0) return;
            // 焦点已经离开录制按钮（比如点了搜索框/其它输入框）：自动结束录制，把接下来的按键还给输入框
            if (captureBtn != null && ActiveControl != null && ActiveControl != captureBtn && ActiveControl != this)
            {
                StopCapture();
                return;
            }
            e.SuppressKeyPress = true;
            e.Handled = true;
            Keys k = e.KeyCode;
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin)
                return;
            if (k == Keys.Escape) { StopCapture(); return; }
            string s = Hotkeys.Format(e.Modifiers, k);
            if (s == null) return;
            if (capturing == 1) { hkJson = s; }
            else if (capturing == 2) { hkClip = s; }
            else if (capturing == 3) { hkLib = s; }
            else if (capturing == 4) { hkSm4 = s; }
            else if (capturing == 5) { hkSites = s; }
            bool capturedSm4 = capturing == 4;
            capturing = 0;
            App.HotkeyRecording = false;
            // ApplyPageHotkeys 遇到加解密热键被占用会自动改键并写回 Store；这里同步回界面，
            // 否则再点保存会把旧热键原样写回去，下次启动又触发一遍自动改键。
            // 用户刚录的正是加解密热键时保留用户输入，不用旧键的回退结果覆盖它。
            string beforeSm4 = Store == null ? "" : Store.Sm4Hotkey;
            App.ResumeHotkeys();
            if (!capturedSm4 && Store != null && Store.Sm4Hotkey != beforeSm4) hkSm4 = Store.Sm4Hotkey;
            ShowKeys();
        }

        public void LoadFromStore()
        {
            loading = true;
            tabOrderBackup = Store.TabOrder ?? "";
            tabJsonBackup = Store.TabJson; tabClipBackup = Store.TabClip; tabLibBackup = Store.TabLib;
            tabSm4Backup = Store.TabSm4; tabSitesBackup = Store.TabSites;
            hotkey = Store.Hotkey;
            hkJson = Store.JsonHotkey;
            hkClip = Store.ClipHotkey;
            hkLib = Store.LibHotkey;
            hkSm4 = Store.Sm4Hotkey;
            hkSites = Store.SitesHotkey;
            ShowKeys();
            autoState = ReadAutoStartState();
            tgAuto.Checked = autoState < 0 ? Store.AutoStart : autoState == 1;
            if (autoState < 0) tgAuto.Text = "开机自启动（状态未知，保存时不会改动）";
            tgClip.Checked = Store.RestoreClipboard;
            if (clipExcludeBox != null) clipExcludeBox.Box.Text = Store.ClipExcludeRules ?? "";
            cbTheme.SelectedIndex = ThemeIndex(Store.ThemeMode);
            SyncKeepBox();
            try { tgTrayAll.Checked = ReadAutoTrayOff(); } catch { }
            RefreshDataPage();
            loading = false;
            if (IsHandleCreated) Invalidate();
        }

        /// <summary>保存失败回滚 Store 后，把界面控件全部同步回真实的 Store 值（不重读备份快照）。</summary>
        void SyncInputsFromStoreAfterRollback()
        {
            loading = true;
            try
            {
                hotkey = Store.Hotkey;
                hkJson = Store.JsonHotkey;
                hkClip = Store.ClipHotkey;
                hkLib = Store.LibHotkey;
                hkSm4 = Store.Sm4Hotkey;
                hkSites = Store.SitesHotkey;
                // RefreshTabRows 优先保留界面开关的 pending 值；清掉行键后才会按 Store 的旧开关重建
                for (int i = 0; i < tabRowKey.Length; i++) tabRowKey[i] = null;
                ShowKeys();
                tgAuto.Checked = autoState < 0 ? Store.AutoStart : autoState == 1;
                tgClip.Checked = Store.RestoreClipboard;
                if (clipExcludeBox != null) clipExcludeBox.Box.Text = Store.ClipExcludeRules ?? "";
                cbTheme.SelectedIndex = ThemeIndex(Store.ThemeMode);
                SyncKeepBox();
                if (lblPath != null) RefreshDataPage();
                try { tgTrayAll.Checked = ReadAutoTrayOff(); } catch { }
            }
            finally { loading = false; }
            try { Theme.Switch(Store.ThemeMode); SyncCardColors(); } catch { }
            if (IsHandleCreated) Invalidate();
        }


        /// <summary>取消 / 关闭：只恢复内存里的选项卡状态，不写回配置（排序和启用也要等点「保存」才落盘）。</summary>
        void RestoreTabState()
        {
            if (Store == null) return;
            Store.TabOrder = tabOrderBackup;
            Store.TabJson = tabJsonBackup; Store.TabClip = tabClipBackup; Store.TabLib = tabLibBackup;
            Store.TabSm4 = tabSm4Backup; Store.TabSites = tabSitesBackup;
            if (App.Instance != null) App.Instance.RefreshTabs();
        }

        void CancelOut()
        {
            // 恢复“最近一次成功保存”的选项卡顺序/启用状态和主题；tab*Backup 在每次 Apply 成功后刷新，
            // 所以保存过（包括因热键没生效而留在设置页）之后继续改了又点取消，也只撤掉未保存的改动。
            try { RestoreTabState(); } catch { }
            try
            {
                if (Store != null && !string.IsNullOrEmpty(Store.ThemeMode)) Theme.Switch(Store.ThemeMode);
            }
            catch { }
            Close();
        }

        void StopCapture()
        {
            capturing = 0;
            captureBtn = null;
            App.HotkeyRecording = false;
            // ApplyPageHotkeys 遇到加解密热键被占用会自动改键并写回 Store；这里同步回界面，
            // 否则再点保存会把旧热键原样写回去，下次启动又触发一遍自动改键
            string beforeSm4 = Store == null ? "" : Store.Sm4Hotkey;
            App.ResumeHotkeys();
            if (Store != null && Store.Sm4Hotkey != beforeSm4) hkSm4 = Store.Sm4Hotkey;
            ShowKeys();
        }

        void ShowKeys()
        {
            btnKeyJson.Text = (hkJson.Length == 0 ? "未设置" : hkJson);
            btnKeyClip.Text = (hkClip.Length == 0 ? "未设置" : hkClip);
            btnKeyLib.Text = (hkLib.Length == 0 ? "未设置" : hkLib);
            btnKeySm4.Text = (hkSm4.Length == 0 ? "未设置" : hkSm4);
            btnKeySites.Text = (hkSites.Length == 0 ? "未设置" : hkSites);
            RefreshHotkeyStatuses();
            RefreshTabRows();
        }

        static readonly string[] tabKeys = new string[] { "lib", "clip", "sites", "json", "sm4" };
        static readonly string[] tabNames = new string[] { "文本快贴", "超级剪切板", "网址快贴", "JSON 格式化", "SM4 加解密" };
        static readonly string[] tabMarks = new string[] { "L", "C", "G", "J", "S" };

        static int TabIndexOf(string key)
        {
            for (int i = 0; i < tabKeys.Length; i++) if (tabKeys[i] == key) return i;
            return -1;
        }

        /// <summary>当前选项卡顺序（去重、补齐缺失项），供五行行号与 Store.TabOrder 对应。</summary>
        string[] OrderKeys()
        {
            string[] parts = ((Store == null ? "" : Store.TabOrder) ?? "").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> list = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string k = parts[i].Trim();
                if (TabIndexOf(k) >= 0 && !list.Contains(k)) list.Add(k);
            }
            for (int i = 0; i < tabKeys.Length; i++) if (!list.Contains(tabKeys[i])) list.Add(tabKeys[i]);
            return list.ToArray();
        }

        bool TabEnabled(int keyIndex)
        {
            if (Store == null) return true;
            switch (keyIndex)
            {
                case 0: return Store.TabLib;
                case 1: return Store.TabClip;
                case 2: return Store.TabSites;
                case 3: return Store.TabJson;
                case 4: return Store.TabSm4;
                default: return false;
            }
        }

        bool TabChecked(string key)
        {
            for (int i = 0; i < tabRowKey.Length; i++)
                if (tabRowKey[i] == key && tabToggles[i] != null) return tabToggles[i].Checked;
            int ki = TabIndexOf(key);
            return ki < 0 ? false : TabEnabled(ki);
        }

        /// <summary>开关变化：重排；但至少保留一个启用项，否则主界面没有页签可点。</summary>
        void OnTabToggle(int slot)
        {
            if (refreshingTabRows) return;
            if (tabToggles[slot] != null && !tabToggles[slot].Checked)
            {
                int on = 0;
                for (int i = 0; i < tabToggles.Length; i++) if (tabToggles[i] != null && tabToggles[i].Checked) on++;
                if (on == 0)
                {
                    refreshingTabRows = true;
                    tabToggles[slot].Checked = true;
                    refreshingTabRows = false;
                    tabHint.Text = "至少要保留一个选项卡：全关掉主界面就没有页签可点了。";
                    tabHint.ForeColor = Theme.Accent;
                    return;
                }
            }
            tabHint.Text = "启用的选项卡按上面的顺序显示在主界面顶部；停用的会放进「已停用」区，不参与排序。重新启用后回到它原来的位置，点「保存」生效。";
            tabHint.ForeColor = Theme.Dim2;
            RefreshTabRows();
        }

        bool refreshingTabRows;

        /// <summary>把五行重排：启用的在上（按 Store.TabOrder，可上下移动），停用的沉到「已停用」区且不参与排序。
        /// 重新启用时 TabOrder 里原来的位置还在，所以会回到原来的位置。</summary>
        void RefreshTabRows()
        {
            if (refreshingTabRows) return;
            if (Store == null || tabLabels[0] == null) return;
            refreshingTabRows = true;
            try
            {
                // 先把界面上当前的勾选状态按 key 记住：排序、点快捷键录制都会重建这些行，
                // 如果直接按 Store 写回，用户刚改、还没点保存的开关会被静默弹回旧值。
                Dictionary<string, bool> pending = new Dictionary<string, bool>();
                for (int i = 0; i < tabRowKey.Length; i++)
                    if (tabRowKey[i] != null && tabToggles[i] != null)
                        pending[tabRowKey[i]] = tabToggles[i].Checked;

                string[] order = OrderKeys();
                List<string> on = new List<string>();
                List<string> off = new List<string>();
                for (int i = 0; i < order.Length; i++)
                {
                    string k = order[i];
                    bool en;
                    if (!pending.TryGetValue(k, out en))
                    {
                        int ki = TabIndexOf(k);
                        en = ki >= 0 && TabEnabled(ki);
                    }
                    if (en) on.Add(k); else off.Add(k);
                }
                List<string> disp = new List<string>(on);
                disp.AddRange(off);

                int y = 50;
                bool captionShown = false;
                for (int i = 0; i < tabLabels.Length; i++)
                {
                    if (i >= disp.Count)
                    {
                        tabLabels[i].Visible = false; tabIcons[i].Visible = false; tabToggles[i].Visible = false;
                        tabUp[i].Visible = false; tabDn[i].Visible = false;
                        continue;
                    }
                    string key = disp[i];
                    int ki = TabIndexOf(key);
                    bool isOn = on.Contains(key);

                    if (!isOn && !captionShown)
                    {
                        captionShown = true;
                        tabDivider.Top = Theme.Px(y - 10);
                        tabDivider.Visible = true;
                        tabCaption.Visible = true;
                        tabCaption.Top = Theme.Px(y + 2);
                        y += 30;
                    }

                    int top = Theme.Px(y);
                    tabRowKey[i] = key;
                    string[] tabIconNames = new string[] { "file-txt", "notepad", "globe", "json", "lock-o" };
                    tabIcons[i].Visible = true;
                    tabIcons[i].Icon = tabIconNames[Math.Max(0, Math.Min(tabIconNames.Length - 1, ki))];
                    tabIcons[i].Top = top;
                    tabLabels[i].Visible = true;
                    tabLabels[i].Text = tabNames[Math.Max(0, Math.Min(tabNames.Length - 1, ki))];
                    tabLabels[i].ForeColor = isOn ? Theme.Dim : Theme.Dim2;
                    tabLabels[i].Top = top;

                    tabToggles[i].Visible = true;
                    tabToggles[i].Text = tabMarks[ki];
                    tabToggles[i].Checked = isOn;
                    tabToggles[i].Top = top + Theme.Px(2);

                    // 启用区保持原来的排序交互：每行都有 ↑↓，首行 ↑ / 末行 ↓ 置灰；
                    // 停用区不给箭头（它们不显示，排序没有意义）
                    int pos = on.IndexOf(key);
                    tabUp[i].Visible = isOn;
                    tabDn[i].Visible = isOn;
                    tabUp[i].Top = top + Theme.Px(1);
                    tabDn[i].Top = top + Theme.Px(1);
                    tabUp[i].Enabled = isOn && pos > 0;
                    tabDn[i].Enabled = isOn && pos >= 0 && pos < on.Count - 1;
                    y += 40;
                }
                if (!captionShown) { tabCaption.Visible = false; tabDivider.Visible = false; }

                tabHint.Top = Theme.Px(y + 2);
                tabEnableAll.Top = Theme.Px(y + 2 + 48);
                // 没有停用项时「全部启用」无事可做：RButton 自带 Enabled=false 的置灰绘制，一行就够
                tabEnableAll.Enabled = off.Count > 0;
            }
            finally { refreshingTabRows = false; }
            Invalidate();
        }

        /// <summary>在“启用区”内部上下移动；跨过停用项也不改变停用项原来的位置。</summary>
        void MoveTabAt(int slot, int dir)
        {
            if (Store == null || slot < 0 || slot >= tabRowKey.Length) return;
            string key = tabRowKey[slot];
            if (string.IsNullOrEmpty(key)) return;
            if (!TabChecked(key)) return;                  // 停用行本来就不给箭头
            string[] order = OrderKeys();
            List<string> on = new List<string>();
            for (int i = 0; i < order.Length; i++)
                if (TabChecked(order[i])) on.Add(order[i]);
            int pos = on.IndexOf(key);
            int j = pos + dir;
            if (pos < 0 || j < 0 || j >= on.Count) return;
            string other = on[j];

            // 在完整 TabOrder 里交换这两个 key：中间的停用项索引不动，重新启用时还在原位置
            int i1 = Array.IndexOf(order, key);
            int i2 = Array.IndexOf(order, other);
            if (i1 < 0 || i2 < 0) return;
            string tmp = order[i1]; order[i1] = order[i2]; order[i2] = tmp;
            // 只改内存供界面重排预览；磁盘要等点「保存」才写，取消或关闭不会留下改动
            Store.TabOrder = string.Join(",", order);

            RefreshTabRows();
            for (int r = 0; r < tabRowKey.Length; r++)
                if (tabRowKey[r] == key) { FlashTabRow(r); break; }
        }

        /// <summary>一键把所有选项卡恢复为启用状态。</summary>
        void EnableAllTabs()
        {
            if (Store == null) return;
            // 只把界面开关全部打开，Store 字段和磁盘都等点「保存」时统一生效
            for (int i = 0; i < tabToggles.Length; i++)
                if (tabToggles[i] != null) tabToggles[i].Checked = true;
            tabHint.Text = "启用的选项卡按上面的顺序显示在主界面顶部；停用的会放进「已停用」区，不参与排序。重新启用后回到它原来的位置，点「保存」生效。";
            tabHint.ForeColor = Theme.Dim2;
            RefreshTabRows();
        }

        void FlashTabRow(int row)
        {
            if (row < 0 || row >= tabLabels.Length || tabLabels[row] == null) return;
            if (tabFlash == null)
            {
                tabFlash = new Timer();
                tabFlash.Interval = 55;
                tabFlash.Tick += delegate { TabFlashTick(); };
            }
            tabFlashRow = row;
            tabFlashStep = 0;
            tabFlash.Start();
        }

        void TabFlashTick()
        {
            if (tabFlashRow < 0 || tabFlashRow >= tabLabels.Length) { tabFlash.Stop(); return; }
            Label lb = tabLabels[tabFlashRow];
            // 窗口可能已经关掉：定时器回调里再碰已释放的控件会抛 ObjectDisposedException
            if (lb == null || lb.IsDisposed || IsDisposed) { tabFlash.Stop(); tabFlashRow = -1; return; }
            tabFlashStep++;
            if (tabFlashStep == 1)
            {
                // 亮一次 + 文字右移一小段，复位时像"滑进来"，比反复闪烁稳
                lb.BackColor = Theme.Sel;
                lb.Padding = new Padding(Theme.Px(12), 0, 0, 0);
            }
            else if (tabFlashStep == 2)
            {
                lb.Padding = new Padding(0);
            }
            else if (tabFlashStep >= 6)
            {
                lb.BackColor = Theme.Card;
                lb.Padding = new Padding(0);
                tabFlash.Stop();
                tabFlashRow = -1;
            }
        }

        /// <summary>保存前检查四个页面热键彼此、以及与片段热键是否重复；返回提示文案，无冲突返回 null。</summary>
        string HotkeyConflict()
        {
            string[] names = new string[] { "JSON 页", "剪贴板页", "文本快贴页", "加解密页", "网址快贴热键" };
            string[] vals = new string[] { hkJson, hkClip, hkLib, hkSm4, hkSites };
            for (int i = 0; i < vals.Length; i++)
            {
                string a = vals[i] == null ? "" : vals[i].Trim();
                if (a.Length == 0) continue;
                if (Hotkeys.IsBuiltinSearchKey(a))
                    return "「" + a + "」是内置搜索快捷键（Ctrl+K 全局搜索 / Ctrl+F 当前页搜索），不能用作全局热键，请换一个。";
                for (int j = i + 1; j < vals.Length; j++)
                {
                    string b = vals[j] == null ? "" : vals[j].Trim();
                    if (b.Length == 0) continue;
                    if (Hotkeys.Same(a, b))
                        return "「" + a + "」同时给了" + names[i] + "和" + names[j] + "，请换一个。";
                }
                for (int k = 0; k < Store.Snippets.Count; k++)
                {
                    Snippet sn = Store.Snippets[k];
                    if (sn == null || string.IsNullOrEmpty(sn.Hotkey)) continue;
                    if (Hotkeys.Same(a, sn.Hotkey))
                        return "「" + a + "」已经被片段「" + sn.Title + "」用了，请换一个。";
                }
            }
            return null;
        }

        void Apply()
        {
            // 录制中直接点「保存」：先结束录制并恢复热键，不能带着“请按下组合键…”和挂起的热键去保存
            if (capturing != 0) StopCapture();
            // 四个页面热键以前互不查重：重复时 RegisterHotKey 的第二个会失败，
            // 但界面照样关掉、用户以为都保存好了。这里先拦一道。
            string conflict = HotkeyConflict();
            if (conflict != null)
            {
                ConfirmForm.Tell(this, "热键冲突", conflict);
                return;
            }
            // 保留天数的确认要放在任何字段落内存之前：用户点「取消」时不能留下半套已改的内存状态。
            int newKeep = 0;
            if (cbKeep != null && cbKeep.SelectedIndex >= 0 && cbKeep.SelectedIndex < keepDaysValues.Count)
                newKeep = keepDaysValues[cbKeep.SelectedIndex];
            int oldKeep = Store.ClipKeepDays;
            if (newKeep > 0 && (oldKeep == 0 || newKeep < oldKeep))
            {
                int would = ClipStore.CountOlderThan(newKeep);
                if (would > 0 && !ConfirmForm.Ask(this, "清理剪贴板", "按新设置会立即删除 " + would + " 条 " + newKeep + " 天前的记录（收藏的会保留）。继续吗？", "清理"))
                    return;
            }
            // 先记下旧值：写盘失败时往回滚，否则界面虽提示“保存失败”，内存里却已经是半套新设置
            string oldHotkey = Store.Hotkey;
            bool oldAutoStart = Store.AutoStart, oldRestore = Store.RestoreClipboard;
            string oldTheme = Store.ThemeMode;
            string oldClipExclude = Store.ClipExcludeRules ?? "";
            int oldAutoMode = Store.AutoBackupMode, oldAutoKeep = Store.AutoBackupKeep;
            string oldAutoDir = Store.AutoBackupDir ?? "";
            string oldJsonHk = Store.JsonHotkey, oldClipHk = Store.ClipHotkey, oldLibHk = Store.LibHotkey, oldSm4Hk = Store.Sm4Hotkey, oldSitesHk = Store.SitesHotkey;
            bool oldTabJson = Store.TabJson, oldTabClip = Store.TabClip, oldTabLib = Store.TabLib, oldTabSm4 = Store.TabSm4, oldTabSites = Store.TabSites;

            Store.Hotkey = hotkey;
            bool autoChanged = tgAuto.Checked != Store.AutoStart;
            if (autoState >= 0 || autoChanged) Store.AutoStart = tgAuto.Checked;
            Store.RestoreClipboard = tgClip.Checked;
            Store.ClipExcludeRules = clipExcludeBox != null ? (clipExcludeBox.Box.Text ?? "").Trim() : (Store.ClipExcludeRules ?? "");
            if (cbAutoMode != null && cbAutoMode.SelectedIndex >= 0 && cbAutoMode.SelectedIndex < autoModeValues.Count)
                Store.AutoBackupMode = autoModeValues[cbAutoMode.SelectedIndex];
            if (cbAutoKeep != null && cbAutoKeep.SelectedIndex >= 0 && cbAutoKeep.SelectedIndex < autoKeepValues.Count)
                Store.AutoBackupKeep = AutoBackupService.NormalizeKeep(autoKeepValues[cbAutoKeep.SelectedIndex]);
            Store.AutoBackupDir = (backupDirValue ?? "").Trim();
            Store.ThemeMode = ThemeName(cbTheme.SelectedIndex);
            Store.JsonHotkey = hkJson; Store.ClipHotkey = hkClip; Store.LibHotkey = hkLib; Store.Sm4Hotkey = hkSm4; Store.SitesHotkey = hkSites;
            Store.TabJson = TabChecked("json"); Store.TabClip = TabChecked("clip"); Store.TabLib = TabChecked("lib");
            Store.TabSm4 = TabChecked("sm4"); Store.TabSites = TabChecked("sites");
            Store.ClipKeepDays = newKeep;
            if (!Store.Save())
            {
                Store.Hotkey = oldHotkey; Store.AutoStart = oldAutoStart; Store.RestoreClipboard = oldRestore; Store.ThemeMode = oldTheme;
                Store.ClipExcludeRules = oldClipExclude;
                Store.AutoBackupMode = oldAutoMode; Store.AutoBackupKeep = oldAutoKeep; Store.AutoBackupDir = oldAutoDir;
                Store.JsonHotkey = oldJsonHk; Store.ClipHotkey = oldClipHk; Store.LibHotkey = oldLibHk; Store.Sm4Hotkey = oldSm4Hk; Store.SitesHotkey = oldSitesHk;
                Store.TabJson = oldTabJson; Store.TabClip = oldTabClip; Store.TabLib = oldTabLib; Store.TabSm4 = oldTabSm4; Store.TabSites = oldTabSites;
                Store.TabOrder = tabOrderBackup;
                Store.ClipKeepDays = oldKeep;
                try { SyncInputsFromStoreAfterRollback(); }
                catch { try { Theme.Switch(Store.ThemeMode); SyncCardColors(); } catch { } }
                ConfirmForm.Tell(this, "保存失败", "设置没有保存成功：数据目录不可写或被其他程序占用。请检查后重试。");
                return;
            }
            // 从落盘成功这一刻起，选项卡与其它设置都已生效并写入磁盘。
            // 快照刷新为这次落盘的值：后续若因热键/剪贴板/自启动问题留在设置页，用户继续改了未保存的部分
            // 再取消或关窗，也只能撤回“这次保存之后”的改动，不能撤销已经落盘的值，或用旧快照回滚。
            tabOrderBackup = Store.TabOrder ?? "";
            tabJsonBackup = Store.TabJson; tabClipBackup = Store.TabClip; tabLibBackup = Store.TabLib;
            tabSm4Backup = Store.TabSm4; tabSitesBackup = Store.TabSites;
            // 托盘的「全部显示」不属于 Store，落盘成功后就要立即生效；
            // 否则后面自启动写入失败提前 return 时会把它一起跳过，界面勾着却没有写入注册表。
            WriteAutoTrayOff(tgTrayAll.Checked);
            ClipStore.KeepDays = Store.ClipKeepDays;
            ClipStore.Trim();
            bool clipSaved = ClipStore.SaveNow();
            // SaveNow 失败不会自动留下重试任务；挂回延迟写盘，保证退出前 Flush 还能补写清理后的状态
            if (!clipSaved) ClipStore.SaveDeferred();
            if (App.Instance != null) App.Instance.RefreshTabs();
            App.ApplyPageHotkeys();
            // 注册被占用时 Program 会把原因记进 PageHotkeyError（含 SM4 自动改键的说明），
            // 同时把每个热键的注册状态写进状态表；这里同步 SM4 可能被自动改掉的键并刷新状态行，
            // 有问题时不关窗，让用户直接点右侧推荐替代键再保存，而不是只弹一次提示。
            bool hotkeyProblem = App.PageHotkeyError != null;
            if (hotkeyProblem)
            {
                if (Store != null) hkSm4 = Store.Sm4Hotkey;
                ShowKeys();
                ConfirmForm.Tell(this, "热键可能没生效", App.PageHotkeyError);
            }
            if (autoState >= 0 || autoChanged)
            {
                if (!App.SetAutoStart(Store.AutoStart))
                {
                    // 回滚到保存前的真实设置；不能用取反，否则“没改自启动但重写注册表失败”时会把状态翻成相反值
                    Store.AutoStart = oldAutoStart;
                    bool rolledBack = Store.Save();     // 回滚也要落盘，否则内存与文件不一致
                    // 界面勾选回到注册表里的真实状态（读不到时退回旧配置值）
                    tgAuto.Checked = autoState < 0 ? oldAutoStart : autoState == 1;
                    if (!rolledBack)
                    {
                        ConfirmForm.Tell(this, "保存失败", "开机自启动未能设置成功，而且回滚后的设置也没能写入磁盘（数据目录不可写或被占用）。请检查后重新点「保存」。");
                        return;
                    }
                    ConfirmForm.Tell(this, "设置自启动失败", "写入注册表失败（可能被安全软件拦截，或没有权限）。自启动状态保持不变。");
                }
                else
                {
                    // 保存成功后注册表真实状态已变化，刷新它，供同一次设置会话里后续再次保存使用
                    autoState = Store.AutoStart ? 1 : 0;
                }
            }
            if (!clipSaved)
            {
                ConfirmForm.Tell(this, "剪贴板历史未保存", "其他设置已经保存，但清理后的剪贴板历史没能写入磁盘（数据目录可能被占用或不可写）。请检查后重新点「保存」。");
                return;
            }
            if (!hotkeyProblem) Close();
        }

        /// <summary>读 HKCU\...\Explorer\EnableAutoTray：0 表示"总是显示所有托盘图标"。</summary>
        /// <summary>读 HKCU\...\Run\QuickSnip：1=已开启，0=未开启，-1=读不到（权限或异常）。</summary>
        static int ReadAutoStartState()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return -1;
                    object v = k.GetValue("QuickSnip");
                    if (v == null) return 0;
                    string s = v as string;
                    return string.IsNullOrEmpty(s) ? 0 : 1;
                }
            }
            catch { return -1; }
        }
        static bool ReadAutoTrayOff()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("EnableAutoTray");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        static void WriteAutoTrayOff(bool off)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer"))
                {
                    if (k == null) return;
                    if (off) k.SetValue("EnableAutoTray", 0, RegistryValueKind.DWord);
                    else k.DeleteValue("EnableAutoTray", false);
                }
            }
            catch (Exception ex) { Log.W("tray registry fail: " + ex.Message); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084)   // WM_NCHITTEST：顶部条交给系统拖动
            {
                base.WndProc(ref m);
                if ((int)m.Result == 1)
                {
                    long lp = m.LParam.ToInt64();
                    int sx = (short)(lp & 0xFFFF), sy = (short)((lp >> 16) & 0xFFFF);
                    Point p = PointToClient(new Point(sx, sy));
                    if (p.Y >= 0 && p.Y < Theme.Px(56) && p.X < Width - Theme.Px(70))
                        m.Result = (IntPtr)2;   // HTCAPTION
                }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
