using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>片段编辑弹层（说明 / 分组 / 关键字标签 / 文本片段 / 占位符面板 / 粘贴方式 / 后置动作 / 指令类型 / 快捷键）。</summary>
    public class SnippetDialog : Form
    {
        public Snippet Result;
        public const int MaxTitleLen = 20;
        const int MaxKeyCount = 20;
        // 关键字输入框可以一次粘贴/输入多个关键字（逗号、空格等分隔），
        // 不能再按单个关键字长度设置 MaxLength，否则会把后面的关键字直接截断。
        const int MaxKeyInputChars = 1024;
        static readonly char[] KeySeparators = new char[] { ',', '，', ';', '；', '|', ' ' };
        bool syncingKeys;

        InputBox tiTitle, tiKeys, tiContent;
        PickBox cbGroup, cbPaste, cbClip, cbCmd;
        RToggle tgEnabled, tgEnter;
        ChipList chips;
        PlaceholderPicker picker;
        InputBox tiHotkey;
        RButton btnRec;
        bool recording = false;
        string hotkeyBeforeRecord = "";
        bool isNew;

        public SnippetDialog(Snippet s, bool isNew, List<string> groups)
        {
            this.isNew = isNew;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.Px(720), Theme.Px(700));
            KeyPreview = true;
            ShowInTaskbar = false;
            Text = isNew ? "新建片段" : "编辑片段";
            if (App.AppIcon != null) Icon = App.AppIcon;

            PassLabel t = new PassLabel();
            t.Text = Text;
            t.Font = Theme.F(12f, FontStyle.Bold);
            t.ForeColor = Theme.Text;
            t.BackColor = Color.Transparent;
            t.SetBounds(Theme.Px(26), Theme.Px(16), Theme.Px(300), Theme.Px(30));
            Controls.Add(t);

            RButton bx = new RButton();
            bx.Text = "✕";
            bx.Kind = BtnKind.Subtle;
            bx.Borderless = true;
            bx.SetBounds(Theme.Px(666), Theme.Px(14), Theme.Px(30), Theme.Px(28));
            bx.Click += delegate { Close(); };
            Controls.Add(bx);

            Label l1 = Mk("说明");
            l1.SetBounds(Theme.Px(26), Theme.Px(56), Theme.Px(120), Theme.Px(22));
            Controls.Add(l1);

            tiTitle = new InputBox(false);
            tiTitle.Placeholder = "例如：查询mail";
            tiTitle.SetBounds(Theme.Px(26), Theme.Px(78), Theme.Px(450), Theme.Px(38));
            tiTitle.ShowClear = true;
            tiTitle.Box.MaxLength = MaxTitleLen;
            Controls.Add(tiTitle);
            tiTitle.CounterText = "0/" + MaxTitleLen;
            tiTitle.Box.TextChanged += delegate { tiTitle.CounterText = tiTitle.Box.TextLength + "/" + MaxTitleLen; };

            Label l2 = Mk("所在分组");
            l2.SetBounds(Theme.Px(486), Theme.Px(56), Theme.Px(120), Theme.Px(22));
            Controls.Add(l2);

            cbGroup = new PickBox();
            cbGroup.SetBounds(Theme.Px(486), Theme.Px(78), Theme.Px(208), Theme.Px(38));
            cbGroup.Items.Add("未分组");
            for (int i = 0; i < groups.Count; i++) cbGroup.Items.Add(groups[i]);
            Controls.Add(cbGroup);

            Label l3 = Mk("关键字");
            l3.SetBounds(Theme.Px(26), Theme.Px(124), Theme.Px(400), Theme.Px(22));
            Controls.Add(l3);

            chips = new ChipList();
            chips.SetBounds(Theme.Px(26), Theme.Px(146), Theme.Px(668), Theme.Px(56));
            Controls.Add(chips);

            tiKeys = new InputBox(false);
            tiKeys.Placeholder = "输入关键字后按回车添加，例如 mail";
            tiKeys.SetBounds(Theme.Px(26), Theme.Px(208), Theme.Px(570), Theme.Px(38));
            tiKeys.ShowClear = true;
            tiKeys.Box.MaxLength = MaxKeyInputChars;
            tiKeys.CounterText = "0/" + Snippet.MaxKeywordLength;
            tiKeys.Box.TextChanged += delegate
            {
                tiKeys.CounterText = tiKeys.Box.TextLength + "/" + Snippet.MaxKeywordLength;
                if (syncingKeys) return;
                // 一次粘贴/输入了多个关键字（如 "mail, youxiang"）：遇到分隔符就立刻拆成标签，
                // 避免整个输入框被单个关键字的 20 字上限截断，也省得再按回车。
                if (tiKeys.Box.Text.IndexOfAny(KeySeparators) >= 0) CommitKeyBoxText(false);
            };
            // Enter 会被 HintBox 吞掉（只发 SpecialKey），所以加关键字走这里
            tiKeys.Box.SpecialKey += delegate (Keys k)
            {
                if (k != Keys.Enter) return;
                CommitKeyBoxText(true);
            };
            Controls.Add(tiKeys);

            RButton bAdd = new RButton();
            bAdd.Text = "＋ 添加";
            bAdd.Kind = BtnKind.Ghost;
            bAdd.SetBounds(Theme.Px(606), Theme.Px(208), Theme.Px(88), Theme.Px(38));
            bAdd.Click += delegate { CommitKeyBoxText(true); };
            Controls.Add(bAdd);

            Label l4 = Mk("文本片段");
            l4.SetBounds(Theme.Px(26), Theme.Px(246), Theme.Px(120), Theme.Px(22));
            Controls.Add(l4);

            RButton bPh = new RButton();
            bPh.Text = "＋ 插入占位符";
            bPh.Kind = BtnKind.Ghost;
            bPh.Font = Theme.F(9.5f);
            bPh.SetBounds(Theme.Px(562), Theme.Px(250), Theme.Px(132), Theme.Px(26));
            bPh.Click += delegate { picker.ShowPicker(""); };
            Controls.Add(bPh);

            tiContent = new InputBox(true);
            tiContent.Placeholder = "片段内容…";
            tiContent.SquareInner = true;                     // 去掉内层 Box 的圆角 Region，否则会把原生的竖向滚动条裁掉
            tiContent.Box.ScrollBars = ScrollBars.Vertical;     // 常显竖向滚动条
            tiContent.SetBounds(Theme.Px(26), Theme.Px(278), Theme.Px(668), Theme.Px(188));
            Controls.Add(tiContent);

            Label l5 = Mk("粘贴方式");
            l5.SetBounds(Theme.Px(26), Theme.Px(472), Theme.Px(200), Theme.Px(22));
            Controls.Add(l5);

            cbPaste = new PickBox();
            cbPaste.Items.Add("Ctrl+V 粘贴");
            cbPaste.Items.Add("键盘输入（适合终端/XShell）");
            cbPaste.SetBounds(Theme.Px(26), Theme.Px(494), Theme.Px(318), Theme.Px(38));
            Controls.Add(cbPaste);

            Label l6 = Mk("后置动作");
            l6.SetBounds(Theme.Px(366), Theme.Px(472), Theme.Px(200), Theme.Px(22));
            Controls.Add(l6);

            cbClip = new PickBox();
            cbClip.Items.Add("还原剪贴板内容");
            cbClip.Items.Add("保留剪贴板内容");
            cbClip.Items.Add("仅复制到剪贴板");
            cbClip.SetBounds(Theme.Px(366), Theme.Px(494), Theme.Px(328), Theme.Px(38));
            Controls.Add(cbClip);

            Label l7 = Mk("指令类型");
            l7.SetBounds(Theme.Px(26), Theme.Px(536), Theme.Px(200), Theme.Px(22));
            Controls.Add(l7);

            cbCmd = new PickBox();
            cbCmd.Items.Add("默认");
            cbCmd.Items.Add("终端命令");
            cbCmd.Items.Add("仅复制到剪贴板");
            cbCmd.SetBounds(Theme.Px(26), Theme.Px(558), Theme.Px(318), Theme.Px(38));
            cbCmd.SelectedIndexChanged += delegate (object o, EventArgs e)
            {
                if (cbCmd.SelectedIndex == 0)
                {
                    tgEnter.Checked = false;
                    if (cbClip.SelectedIndex == 2) cbClip.SelectedIndex = 0;
                }
                else if (cbCmd.SelectedIndex == 1)
                {
                    tgEnter.Checked = true;
                    if (cbClip.SelectedIndex == 2) cbClip.SelectedIndex = 0;
                }
                else if (cbCmd.SelectedIndex == 2)
                {
                    cbClip.SelectedIndex = 2;
                    tgEnter.Checked = false;
                }
            };
            cbClip.SelectedIndexChanged += delegate (object o, EventArgs e)
            {
                if (cbClip.SelectedIndex == 2)
                {
                    if (cbCmd.SelectedIndex != 2) cbCmd.SelectedIndex = 2;
                    tgEnter.Checked = false;
                }
                else if (cbCmd.SelectedIndex == 2)
                {
                    cbCmd.SelectedIndex = 0;
                }
            };
            Controls.Add(cbCmd);

            Label l8 = Mk("全局快捷键（录制时 Delete 清除）");
            l8.SetBounds(Theme.Px(366), Theme.Px(536), Theme.Px(260), Theme.Px(22));
            Controls.Add(l8);

            tiHotkey = new InputBox(false);
            tiHotkey.Placeholder = "不设置";
            tiHotkey.SetBounds(Theme.Px(366), Theme.Px(558), Theme.Px(238), Theme.Px(38));
            tiHotkey.Box.ReadOnly = true;
            tiHotkey.Box.TabStop = false;
            Controls.Add(tiHotkey);

            btnRec = new RButton();
            btnRec.Text = "录制";
            btnRec.Kind = BtnKind.Ghost;
            btnRec.SetBounds(Theme.Px(610), Theme.Px(558), Theme.Px(84), Theme.Px(38));
            btnRec.Click += delegate { StartRecord(!recording); };
            Controls.Add(btnRec);

            tgEnabled = new RToggle();
            tgEnabled.Checked = true;
            tgEnabled.SetBounds(Theme.Px(26), Theme.Px(608), Theme.Px(38), Theme.Px(21));
            Controls.Add(tgEnabled);
            Label le = Mk("启用");
            le.SetBounds(Theme.Px(72), Theme.Px(606), Theme.Px(60), Theme.Px(24));
            le.ForeColor = Theme.Text;
            Controls.Add(le);

            tgEnter = new RToggle();
            tgEnter.SetBounds(Theme.Px(150), Theme.Px(608), Theme.Px(38), Theme.Px(21));
            Controls.Add(tgEnter);
            Label lr = Mk("插入后回车");
            lr.SetBounds(Theme.Px(196), Theme.Px(606), Theme.Px(140), Theme.Px(24));
            lr.ForeColor = Theme.Text;
            Controls.Add(lr);

            RButton cancel = new RButton();
            cancel.Text = "取消";
            cancel.SetBounds(Theme.Px(482), Theme.Px(640), Theme.Px(96), Theme.Px(38));
            cancel.Click += delegate { Close(); };
            Controls.Add(cancel);

            RButton ok = new RButton();
            ok.Text = "保存";
            ok.Kind = BtnKind.Primary;
            ok.SetBounds(Theme.Px(598), Theme.Px(640), Theme.Px(96), Theme.Px(38));
            ok.Click += delegate { DoSave(); };
            Controls.Add(ok);

            picker = new PlaceholderPicker();
            picker.SetBounds(Theme.Px(26), Theme.Px(248), Theme.Px(668), Theme.Px(404));
            picker.Visible = false;
            picker.Picked += delegate (string ph) { InsertPlaceholder(ph); };
            picker.Closed += delegate { tiContent.FocusBox(); };
            Controls.Add(picker);

            Result = s;
            tiTitle.Box.Text = s.Title == null ? "" : s.Title;
            tiTitle.CounterText = tiTitle.Box.TextLength + "/" + MaxTitleLen;
            chips.SetAll(s.Keywords);
            tiContent.Box.Text = (s.Content == null ? "" : s.Content).Replace("\r\n", "\n").Replace("\n", "\r\n");
            tiContent.Box.SelectionStart = tiContent.Box.Text.Length;
            tgEnabled.Checked = s.Enabled;
            tgEnter.Checked = s.EnterAfter;
            cbPaste.SelectedIndex = s.PasteMode == 1 ? 1 : 0;
            cbClip.SelectedIndex = s.ClipAction < 0 || s.ClipAction > 2 ? 0 : s.ClipAction;
            cbCmd.SelectedIndex = 0;
            if (!string.IsNullOrEmpty(s.Hotkey)) tiHotkey.Box.Text = s.Hotkey;
            if (s.ClipAction == 2) cbCmd.SelectedIndex = 2;
            else if (s.EnterAfter) cbCmd.SelectedIndex = 1;
            // 手动拨动“插入后回车”时同步“指令类型”预设，避免界面显示终端命令却实际不回车（或反之）
            tgEnter.CheckedChanged += delegate
            {
                if (tgEnter.Checked)
                {
                    if (cbCmd.SelectedIndex != 1) cbCmd.SelectedIndex = 1;
                }
                else if (cbCmd.SelectedIndex == 1)
                {
                    cbCmd.SelectedIndex = 0;
                }
            };
            int gi = 0;
            if (!string.IsNullOrEmpty(s.Group))
            {
                for (int i = 1; i < cbGroup.Items.Count; i++)
                    if (Convert.ToString(cbGroup.Items[i]) == s.Group) { gi = i; break; }
                if (gi == 0) { cbGroup.Items.Add(s.Group); gi = cbGroup.Items.Count - 1; }
            }

            cbGroup.SelectedIndex = gi;

            KeyDown += delegate (object o, KeyEventArgs e)
            {
                if (recording)
                {
                    e.SuppressKeyPress = true;
                    // 录制中按 Ctrl+S：和直接点保存一样，先结束录制恢复原热键再走保存，不能把 Ctrl+S 录成片段热键
                    if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.S)
                    {
                        DoSave();
                        return;
                    }
                    if (e.KeyCode == Keys.Escape) { StartRecord(false); return; }   // 放弃录制，恢复原值
                    if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
                    {
                        hotkeyBeforeRecord = "";
                        StartRecord(false);                                         // 明确清除
                        tiHotkey.Box.Text = "";
                        return;
                    }
                    if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey ||
                        e.KeyCode == Keys.Menu || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin) return;
                    string formatted = Hotkeys.Format(e.Modifiers, e.KeyCode);
                    if (formatted == null) return;   // 不支持的键/裸键：保持录制状态，继续等有效组合键
                    tiHotkey.Box.Text = formatted;
                    StartRecord(false);
                    return;
                }
                if (e.KeyCode == Keys.Escape)
                {
                    if (!ClosePickerIfOpen()) Close();
                    e.SuppressKeyPress = true;
                }
                else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.S) { DoSave(); e.SuppressKeyPress = true; }
            };
            Shown += delegate { tiTitle.FocusBox(); };
            // HintBox 会吞掉 Esc（只发 SpecialKey），窗体 KeyPreview=true 时 Form.KeyDown 也收不到
            AttachEsc(tiTitle.Box);
            AttachEsc(tiKeys.Box);
            AttachEsc(tiContent.Box);
            AttachEsc(tiHotkey.Box);
            HookStopRecordOnFocusChange(this);
            MakeRegion();
        }

        // 录制快捷键期间点到其它输入框/按钮时先结束录制并恢复原热键；否则录制状态会挂在那里，
        // 后续在别的输入框敲字会被当成热键捕获或吞掉。
        void HookStopRecordOnFocusChange(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c != btnRec && c != tiHotkey.Box)
                {
                    c.Enter += delegate { if (recording) StartRecord(false); };
                }
                HookStopRecordOnFocusChange(c);
            }
        }

        // 占位符面板打开时 Esc 先关面板，不能直接把整个编辑弹层关掉导致未保存内容丢失。
        bool ClosePickerIfOpen()
        {
            if (picker == null || !picker.Visible) return false;
            picker.ClosePicker();
            return true;
        }

        void AttachEsc(HintBox b)
        {
            if (b == null) return;
            b.SpecialKey += delegate (Keys k)
            {
                if (k != Keys.Escape) return;
                if (recording) StartRecord(false);
                else if (!ClosePickerIfOpen()) Close();
            };
        }

        void StartRecord(bool on)
        {
            if (on && !recording)
            {
                hotkeyBeforeRecord = tiHotkey.Box.Text == "请按组合键…" ? "" : tiHotkey.Box.Text.Trim();
            }
            recording = on;
            // 录制期间真正把全局热键注销：RegisterHotKey 注册过的组合键会被系统吞掉，
            // 前台窗口收不到 WM_KEYDOWN，只屏蔽 WM_HOTKEY 是不够的（重录同一个组合键就没反应）。
            App.HotkeyRecording = on;
            if (on) App.SuspendHotkeys(); else App.ResumeHotkeys();
            btnRec.Text = on ? "按键…" : "录制";
            btnRec.Kind = on ? BtnKind.Primary : BtnKind.Ghost;
            if (on) { tiHotkey.Box.Text = ""; tiHotkey.Box.Text = "请按组合键…"; Focus(); }
            else if (tiHotkey.Box.Text.Length == 0 || tiHotkey.Box.Text == "请按组合键…")
            {
                // 录制失败（Esc、没按修饰键）时保留原热键，不要静默清空
                tiHotkey.Box.Text = hotkeyBeforeRecord;
            }
        }

        void MakeRegion()
        {
            try { Theme.ApplyWindowRegion(this); }
            catch { }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // 不用 CS_DROPSHADOW，保持四边一致的细边框
                return cp;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            MakeRegion();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 弹窗是在深色主题下现建的，但原生滚动条得靠 uxtheme 换皮；
            // Restyle 会把内部 TextBox / ScrollBar 都套一遍 DarkScroll。
            try { Theme.Restyle(this); } catch { }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            // Alt+Tab 切到别的程序时也要结束录制并恢复全局热键，不能把热键一直挂起
            if (recording) StartRecord(false);
            base.OnDeactivate(e);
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

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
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
                    if (p.Y >= 0 && p.Y < Theme.Px(52) && p.X < Width - Theme.Px(110))
                        m.Result = (IntPtr)2;   // HTCAPTION
                }
                return;
            }
            base.WndProc(ref m);
        }

        Label Mk(string s)
        {
            Label l = new Label();
            l.Text = s;
            l.Font = Theme.F(9f);
            l.ForeColor = Theme.Dim;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        void InsertPlaceholder(string ph)
        {
            if (string.IsNullOrEmpty(ph)) return;
            TextBox b = tiContent.Box;
            int pos = b.SelectionStart;
            b.Text = b.Text.Substring(0, pos) + ph + b.Text.Substring(pos + b.SelectionLength);
            b.SelectionStart = pos + ph.Length;
            b.Focus();
        }

        static string FirstOverlongKey(string text)
        {
            string[] parts = Snippet.KeyList(text);
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].Length > Snippet.MaxKeywordLength) return parts[i];
            return null;
        }

        void WarnKeyTooLong()
        {
            ConfirmForm.Tell(this, "关键字太长了", "每个关键字最多 " + Snippet.MaxKeywordLength + " 个字符，试试更短的关键词。");
        }

        /// <summary>把输入框里的关键字（可含多个分隔符）提交到标签列表；有超长关键字时保留原文并提示。</summary>
        void CommitKeyBoxText(bool focusBox)
        {
            string v = tiKeys.Box.Text.Trim();
            if (v.Length == 0) return;
            if (FirstOverlongKey(v) != null)
            {
                if (focusBox) { WarnKeyTooLong(); tiKeys.FocusBox(); }
                return;
            }
            int before = chips.Values.Count;
            chips.Add(v);
            if (chips.Values.Count == before)
            {
                // 全部都是重复关键字：不能静默清空输入框，否则看起来像添加成功却什么都没多
                if (focusBox)
                {
                    ConfirmForm.Tell(this, "关键字重复了", "这些关键字已经在列表里了，不用重复添加。");
                    tiKeys.FocusBox();
                }
                return;
            }
            syncingKeys = true;
            try
            {
                tiKeys.Box.Text = "";
                tiKeys.CounterText = "0/" + Snippet.MaxKeywordLength;
            }
            finally { syncingKeys = false; }
            if (focusBox) tiKeys.FocusBox();
        }

        void DoSave()
        {
            // 录制中直接点保存/按 Ctrl+S：先结束录制并恢复原热键，不要把占位文案当空热键写回去
            if (recording) StartRecord(false);
            string title = tiTitle.Box.Text.Trim();
            string body = tiContent.Box.Text.Replace("\r\n", "\n").Replace((char)13, (char)10);
            // 输入框里已经敲好但还没按回车/点“＋ 添加”的关键字，保存时一并提交，
            // 不要出现“明明填了关键字却提示为空”或静默丢掉最后一条
            string pendingKey = tiKeys.Box.Text.Trim();
            if (pendingKey.Length > 0)
            {
                if (FirstOverlongKey(pendingKey) != null)
                {
                    WarnKeyTooLong();
                    tiKeys.FocusBox();
                    return;
                }
                string beforeKeys = chips.ToCsv();
                chips.Add(pendingKey);
                if (chips.ToCsv() != beforeKeys) tiKeys.Box.Text = "";
            }
            string keys = chips.ToCsv();

            // 三个必填项分开提示，别让用户猜是哪一项空的
            if (title.Length == 0)
            {
                ConfirmForm.Tell(this, "说明不能为空", "给这个片段起个说明，方便以后搜到它。");
                tiTitle.FocusBox();
                return;
            }
            // 说明与关键字都写进 data.json、也参与搜索，太长会拖慢列表刷新与保存
            if (title.Length > MaxTitleLen)
            {
                ConfirmForm.Tell(this, "说明太长了", "说明最多 " + MaxTitleLen + " 个字符，概括一下关键点就行。");
                tiTitle.FocusBox();
                return;
            }
            if (keys.Length == 0)
            {
                ConfirmForm.Tell(this, "关键字不能为空", "至少加一个关键字，否则快捷搜索找不到这个片段。");
                tiKeys.FocusBox();
                return;
            }
            string[] keyArr = Snippet.KeyList(keys);
            for (int i = 0; i < keyArr.Length; i++)
            {
                if ((keyArr[i] ?? "").Length > Snippet.MaxKeywordLength)
                {
                    ConfirmForm.Tell(this, "关键字太长了", "每个关键字最多 " + Snippet.MaxKeywordLength + " 个字符，试试更短的关键词。");
                    tiKeys.FocusBox();
                    return;
                }
            }
            if (keyArr.Length > MaxKeyCount)
            {
                ConfirmForm.Tell(this, "关键字太多了", "关键字最多 " + MaxKeyCount + " 个，挑最关键的几个就行。");
                tiKeys.FocusBox();
                return;
            }
            if (body.Trim().Length == 0)
            {
                ConfirmForm.Tell(this, "文本片段不能为空", "把要粘贴的内容填进「文本片段」。");
                tiContent.FocusBox();
                return;
            }
            // 片段会整份写进 data.json，太长既没有实际用途，也会让每次保存都变慢
            const int MaxBodyChars = 3000;
            if (body.Length > MaxBodyChars)
            {
                ConfirmForm.Tell(this, "文本片段太长了",
                    "一个片段最多 3000 个字符，现在有 " + body.Length + " 个。片段适合放短文本，长内容建议拆成几条。");
                tiContent.FocusBox();
                return;
            }

            // 关键字不能与库里其它片段重复：重复了搜索时无法确定插哪一条
            if (App.Instance != null && App.Instance.Store != null)
            {
                string dup = App.Instance.Store.FindKeywordOwner(keys, Result.Id);
                if (dup != null)
                {
                    ConfirmForm.Tell(this, "关键字重复了", "关键字「" + dup + "」已经被别的片段用了，换一个吧。");
                    tiKeys.FocusBox();
                    return;
                }
            }

            string hk = tiHotkey.Box.Text.Trim();
            if (hk == "请按组合键…") hk = "";

            if (hk.Length > 0 && Hotkeys.IsBuiltinSearchKey(hk))
            {
                ConfirmForm.Tell(this, "这个热键不能用", "「" + hk + "」是软件内置的搜索快捷键（Ctrl+K 全局搜索 / Ctrl+F 当前页搜索），不能用作全局热键，换一个组合键吧。");
                tiHotkey.FocusBox();
                return;
            }

            // 热键不能和别的片段 / 页面热键重复：重复注册会失败，表现为“录了但按了没反应”
            if (hk.Length > 0 && App.Instance != null && App.Instance.Store != null)
            {
                Store st = App.Instance.Store;
                string owner = null;
                for (int i = 0; i < st.Snippets.Count; i++)
                {
                    Snippet o = st.Snippets[i];
                    if (o == null || o.Id == Result.Id) continue;
                    if (Hotkeys.Same(o.Hotkey, hk)) { owner = "片段「" + o.Title + "」"; break; }
                }
                if (owner == null)
                {
                    if (Hotkeys.Same(st.ClipHotkey, hk)) owner = "剪贴板页";
                    else if (Hotkeys.Same(st.JsonHotkey, hk)) owner = "JSON 页";
                    else if (Hotkeys.Same(st.LibHotkey, hk)) owner = "文本快贴页";
                    else if (Hotkeys.Same(st.Sm4Hotkey, hk)) owner = "加解密页";
                    else if (Hotkeys.Same(st.SitesHotkey, hk)) owner = "网址快贴热键";
                }
                if (owner != null)
                {
                    ConfirmForm.Tell(this, "这个热键已被占用", "「" + hk + "」已经被" + owner + "用了，换一个组合键吧。");
                    tiHotkey.FocusBox();
                    return;
                }
            }

            Result.Title = title;
            Result.Keywords = keys;
            Result.Content = body;
            Result.Group = cbGroup.SelectedIndex <= 0 ? "" : Convert.ToString(cbGroup.SelectedItem);
            Result.Enabled = tgEnabled.Checked;
            Result.EnterAfter = tgEnter.Checked;
            Result.PasteMode = cbPaste.SelectedIndex;
            Result.ClipAction = cbClip.SelectedIndex;
            Result.Hotkey = hk;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
