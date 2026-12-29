using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>密钥 / IV 历史的小弹层：单击载入、点右侧垃圾桶删除（和 PickBox 的下拉同一套手感）。</summary>
    public class Sm4HistoryDrop : Form
    {
        public string Picked;
        public bool Changed;
        /// <summary>关闭后是否把前台还给主窗。点弹层外面（切到别的程序）时为 false。</summary>
        public bool FocusBack = true;
        /// <summary>宿主“历史”按钮的屏幕矩形：点它时交给点击事件做展开/收起切换，不在失活时抢先关闭。</summary>
        public Rectangle AnchorScreenRect;
        /// <summary>面板关闭时触发（选中载入后也会触发，此时 Picked 有值）。</summary>
        public event EventHandler Done;

        readonly bool ivMode;
        int shownAt;
        // 弹确认框期间不要因为失活把自己关掉（否则确认框一关就跟着关，删除永远不生效）
        bool busy;
        // 正在自己 Close：这期间失活不算“用户点了别处”
        bool closing;
        readonly List<HistoryItem> items = new List<HistoryItem>();
        readonly int rowH = Theme.Px(30);
        readonly int headH = Theme.Px(34);
        readonly int footH = Theme.Px(42);
        readonly int pad = Theme.Px(6);

        RButton btnClear, btnClose;
        Label foot;
        int sel = -1, hover = -1;
        // 备注就地编辑：点「备注」格出现一个小输入框，回车/点别处保存，Esc 取消
        Panel noteFrame;
        TextBox noteBox;
        int noteEdit = -1;

        public Sm4HistoryDrop(bool iv, string current)
        {
            shownAt = Environment.TickCount;
            ivMode = iv;
            items.AddRange(iv ? Sm4History.Ivs : Sm4History.Keys);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Card;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            // 点别处（或切走窗口）就自动收起，非模态弹出不会再把主窗卡住
            Deactivate += delegate
            {
                // 自己 Close() 的过程中也会掉激活，这时不能当成“用户点了别处”
                if (closing || busy) return;
                // 鼠标点在宿主历史按钮上时先别自动关：等按钮 Click 进 ShowHistory，
                // 让同一按钮的再次点击走“收起弹层”分支；否则这里先关掉会把点击误判成重新打开。
                if (Win.IsLeftMouseDown() && AnchorScreenRect.Contains(Cursor.Position)) return;
                // 只有“用鼠标点在自己这边”才把前台还回去；Alt+Tab 时鼠标键没按下，
                // 不能把前台抢回来，否则弹层开着时 Alt+Tab 会失效。
                FocusBack = Control.MouseButtons != MouseButtons.None && CursorOnMeOrOwner();
                // 先让点击完成激活，再关自己，避免“下层窗口闪一下”。
                // 不再像以前那样把 250ms 内的失活整段忽略，否则快速点走会留下残留弹层。
                int wait = unchecked(Environment.TickCount - shownAt);
                Timer t = new Timer();
                t.Interval = wait >= 250 ? 1 : 260 - wait;
                t.Tick += delegate
                {
                    t.Stop();
                    t.Dispose();
                    if (IsDisposed || closing || busy) return;
                    try { Close(); }
                    catch (ObjectDisposedException) { }
                };
                t.Start();
            };

            int rows = Math.Max(1, Math.Min(items.Count, Sm4History.MaxItems));
            int w = Theme.Px(520);
            ClientSize = new Size(w, headH + rows * rowH + pad * 2 + footH);

            btnClose = new RButton();
            btnClose.Icon = "Clear";
            btnClose.IconScale = 0.5f;
            btnClose.Kind = BtnKind.Subtle;
            btnClose.Borderless = true;
            btnClose.Radius = 6;
            btnClose.TabStop = false;
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            btnClear = new RButton();
            btnClear.Text = "清空";
            btnClear.Kind = BtnKind.DangerOutline;
            btnClear.Font = Theme.F(8.8f);
            btnClear.TabStop = false;
            btnClear.Click += delegate { DoClear(); };
            Controls.Add(btnClear);

            foot = new Label();
            foot.AutoSize = false;
            foot.BackColor = Color.Transparent;
            foot.ForeColor = Theme.Dim2;
            foot.Font = Theme.F(8.6f);
            foot.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(foot);

            LayoutButtons();
            UpdateFoot();
            SelectCurrent(current);
        }

        void LayoutButtons()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            btnClear.SetBounds(w - Theme.Px(74), h - Theme.Px(34), Theme.Px(62), Theme.Px(26));
            btnClose.SetBounds(w - Theme.Px(30), Theme.Px(5), Theme.Px(24), Theme.Px(24));
            foot.SetBounds(Theme.Px(12), h - Theme.Px(34), w - Theme.Px(96), Theme.Px(26));
        }

        void UpdateFoot()
        {
            foot.Text = items.Count == 0
                ? (ivMode ? "还没有 IV 记录" : "还没有密钥记录")
                : "共 " + items.Count + " 条 · 最多保留 " + Sm4History.MaxItems + " 条";
            btnClear.Enabled = items.Count > 0;
        }

        void SelectCurrent(string current)
        {
            if (string.IsNullOrEmpty(current)) return;
            for (int i = 0; i < items.Count; i++)
                if (string.Equals(items[i].Text, current, StringComparison.Ordinal)) { sel = i; break; }
        }

        Rectangle RowRect(int i)
        {
            return new Rectangle(pad, headH + pad + i * rowH, ClientSize.Width - pad * 2, rowH);
        }

        /// <summary>备注那一格：时间后面、密钥前面。</summary>
        Rectangle NoteRect(int i)
        {
            Rectangle r = RowRect(i);
            return new Rectangle(r.X + Theme.Px(80), r.Y + Theme.Px(3), Theme.Px(100), r.Height - Theme.Px(6));
        }

        Rectangle DelRect(int i)
        {
            Rectangle r = RowRect(i);
            return new Rectangle(r.Right - Theme.Px(26), r.Y + Theme.Px(4), Theme.Px(22), r.Height - Theme.Px(8));
        }

        int IndexAt(Point p)
        {
            if (p.X < pad || p.X >= ClientSize.Width - pad) return -1;
            if (p.Y < headH + pad) return -1;
            int i = (p.Y - headH - pad) / rowH;
            if (i < 0 || i >= items.Count) return -1;
            return i;
        }

        /// <summary>按当前条目数重算弹层高度：删除任意一条后都立即收缩，不留底部空白行。</summary>
        void FitToItems()
        {
            int rows = Math.Max(1, Math.Min(items.Count, Sm4History.MaxItems));
            int wantH = headH + rows * rowH + pad * 2 + footH;
            if (ClientSize.Height != wantH)
                ClientSize = new Size(ClientSize.Width, wantH);
            LayoutButtons();
            UpdateFoot();
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Theme.ApplyWindowRegion(this); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.ApplyWindowRegion(this); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexAt(e.Location);
            if (i != hover) { hover = i; Invalidate(); }
            if (i >= 0 && NoteRect(i).Contains(e.X, e.Y)) Cursor = Cursors.IBeam;
            else Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = -1;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            // 只认左键：右键点掉面板不该把那一行载入密钥/IV 输入框。
            if (e.Button != MouseButtons.Left) { Close(); return; }
            int i = IndexAt(e.Location);
            if (i < 0) return;
            // 点备注格：就地编辑，不载入、也不关窗
            if (NoteRect(i).Contains(e.X, e.Y))
            {
                // 已经在这个格子里就别重开；在别的格子上先提交上一个，再切过来
                if (noteEdit == i) return;
                if (noteEdit >= 0) CommitNote(false);
                BeginNoteEdit(i);
                return;
            }
            if (DelRect(i).Contains(e.X, e.Y))
            {
                Delete(i);
                return;
            }
            // 只有点在密钥正文上才载入；点时间/空白不误触（备注格上面已经处理）
            if (e.X >= NoteRect(i).Right && e.X < DelRect(i).X) Pick(i);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (noteEdit >= 0) return;
            int i = IndexAt(e.Location);
            if (i < 0 || i >= items.Count) return;
            if (DelRect(i).Contains(e.X, e.Y)) return;
            // 双击任意位置也载入，符合习惯
            Pick(i);
        }

        void Pick(int i)
        {
            if (i < 0 || i >= items.Count) return;
            Picked = items[i].Text;
            Close();
        }

        /// <summary>点「备注」格：在那一格上浮出一个小输入框。</summary>
        void BeginNoteEdit(int i)
        {
            if (i < 0 || i >= items.Count) return;
            if (noteFrame == null)
            {
                // 外框 1px 主题色 + 内嵌无边框输入框：跟页面其它输入框一致，
                // 不用 FixedSingle 那种系统白边（深色主题下很扎眼）。
                noteFrame = new Panel();
                noteFrame.BackColor = Theme.Accent;
                Controls.Add(noteFrame);

                noteBox = new TextBox();
                noteBox.BorderStyle = BorderStyle.None;
                noteBox.Font = Theme.F(8.8f);
                noteBox.MaxLength = 40;   // 备注只用来分辨条目，40 字够用；太长会把 JSON 撑大
                noteBox.BackColor = Theme.Field;
                noteBox.ForeColor = Theme.Text;
                noteBox.KeyDown += NoteBoxKeyDown;
                noteBox.LostFocus += delegate { CommitNote(false); };
                noteFrame.Controls.Add(noteBox);
            }
            noteEdit = i;
            noteBox.Text = items[i].Note == null ? "" : items[i].Note;
            Rectangle nr = NoteRect(i);
            // 单行 TextBox 的高度由字体决定：外框只比它高 2px，蓝色就只是一圈 1px 边，
            // 再把整块在备注格里垂直居中，不会出现上下两条蓝带。
            int bh = noteBox.PreferredHeight;
            int fh = bh + Theme.Px(2);
            int ftop = nr.Y + Math.Max(0, (nr.Height - fh) / 2);
            noteFrame.SetBounds(nr.X - Theme.Px(2), ftop, nr.Width + Theme.Px(4), fh);
            noteBox.SetBounds(Theme.Px(1), Theme.Px(1),
                Math.Max(Theme.Px(20), noteFrame.Width - Theme.Px(2)), bh);
            noteFrame.Visible = true;
            noteFrame.BringToFront();
            noteBox.Focus();
            noteBox.SelectionStart = noteBox.Text.Length;
            noteBox.SelectionLength = 0;
            Invalidate();
        }

        /// <summary>保存 / 取消备注；空了就清掉，不写进文件。</summary>
        void CommitNote(bool cancel)
        {
            if (noteEdit < 0) return;
            int idx = noteEdit;
            noteEdit = -1;
            string v = noteBox == null ? "" : (noteBox.Text ?? "");
            if (noteFrame != null) noteFrame.Visible = false;
            if (!cancel && idx >= 0 && idx < items.Count)
            {
                v = v.Trim();
                // 弹层是非模态的，期间新的密钥可能被防抖保存插到第 0 位，快照下标已经不
                // 是全局下标；和 Delete() 一样按内容重新定位，否则备注会写到别的密钥上。
                // 注意不能先改 items[idx].Note：它和全局列表共用同一个 HistoryItem 引用，
                // 先改会让 SetNote 误以为备注没变而直接 return，结果不写盘，重启后备注丢失。
                List<HistoryItem> src = ivMode ? Sm4History.Ivs : Sm4History.Keys;
                int real = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (string.Equals(src[i].Text, items[idx].Text, StringComparison.Ordinal)) real = i;
                }
                if (real >= 0)
                {
                    if (!Sm4History.SetNote(ivMode, real, v))
                    {
                        foot.Text = !string.IsNullOrEmpty(Sm4History.LastError)
                            ? Sm4History.LastError
                            : "备注保存失败：历史记录未能写入磁盘。";
                        Invalidate();
                        if (!IsDisposed) Focus();
                        return;
                    }
                }
                items[idx].Note = v;
                Changed = true;
            }
            Invalidate();
            // 把焦点还给列表，免得编辑完方向键/回车失效
            if (!IsDisposed) Focus();
        }

        void NoteBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                // 单行框：回车就是保存，不能让它跑去触发「载入并关窗」
                e.SuppressKeyPress = true;
                CommitNote(false);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CommitNote(true);
            }
        }

        void Delete(int i)
        {
            if (i < 0 || i >= items.Count) return;
            HistoryItem target = items[i];
            HistoryItem keepSel = (sel >= 0 && sel < items.Count) ? items[sel] : null;
            string body = target.Text;
            busy = true;
            bool ok;
            try { ok = ConfirmForm.Ask(this, ivMode ? "删除这条 IV" : "删除这条密钥", "删除后无法恢复：\r\n" + body, "删除"); }
            finally { busy = false; }
            if (!ok || IsDisposed) return;
            // 确认框是模态的，这期间历史可能被别的操作改了顺序，不能直接拿旧下标去删：
            // 优先用快照里的对象引用在真实列表里定位（重复正文时不会删错另一条），
            // 极端情况下对象被整体替换再退回按正文查找。
            List<HistoryItem> src = ivMode ? Sm4History.Ivs : Sm4History.Keys;
            int idx = src.IndexOf(target);
            if (idx < 0)
            {
                for (int k = 0; k < src.Count; k++)
                {
                    if (string.Equals(src[k].Text, body, StringComparison.Ordinal)) { idx = k; break; }
                }
            }
            if (idx < 0) { items.Clear(); items.AddRange(src); RestoreSelectionAfterDelete(keepSel); FitToItems(); return; }
            if (!Sm4History.Delete(ivMode, idx))
            {
                foot.Text = !string.IsNullOrEmpty(Sm4History.LastError)
                    ? Sm4History.LastError
                    : "删除失败：历史记录未能写入磁盘。";
                return;
            }
            items.Clear();
            items.AddRange(src);
            Changed = true;
            RestoreSelectionAfterDelete(keepSel);
            FitToItems();
        }

        // 删除后高亮跟随原选中对象（而不是沿用旧下标顺移到下一条），原选中被删才顺延到原位置
        void RestoreSelectionAfterDelete(HistoryItem keepSel)
        {
            int found = -1;
            if (keepSel != null)
            {
                for (int k = 0; k < items.Count; k++)
                    if (object.ReferenceEquals(items[k], keepSel)) { found = k; break; }
                if (found < 0)
                {
                    for (int k = 0; k < items.Count; k++)
                        if (string.Equals(items[k].Text, keepSel.Text, StringComparison.Ordinal)) { found = k; break; }
                }
            }
            if (found >= 0) sel = found;
            else if (sel >= items.Count) sel = items.Count - 1;
            if (sel < -1) sel = -1;
        }

        void DoClear()
        {
            if (items.Count == 0) return;
            busy = true;
            bool ok;
            try
            {
                ok = ConfirmForm.Ask(this, ivMode ? "清空 IV 历史" : "清空密钥历史",
                    "确定清空全部 " + items.Count + " 条记录？清空后无法恢复。", "清空");
            }
            finally { busy = false; }
            if (!ok || IsDisposed) return;
            if (!Sm4History.Clear(ivMode))
            {
                foot.Text = !string.IsNullOrEmpty(Sm4History.LastError)
                    ? Sm4History.LastError
                    : "清空失败：历史记录未能写入磁盘。";
                return;
            }
            items.Clear();
            sel = -1;
            Changed = true;
            FitToItems();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // 备注框编辑中：Enter/Esc/Delete/上下键都交给备注框自己处理。
            // KeyPreview=true 时窗体会先收到按键，不先挡掉的话备注根本没法正常编辑。
            if (noteEdit >= 0) return;
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; return; }
            if (items.Count == 0) return;
            if (e.KeyCode == Keys.Down) { sel = Math.Min(items.Count - 1, sel + 1); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { sel = Math.Max(0, sel - 1); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { if (sel >= 0 && sel < items.Count) Pick(sel); else Close(); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete) { Delete(sel); e.Handled = true; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closing = true;
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (Done != null) Done(this, EventArgs.Empty);
            // 和 PickBox 下拉同因：弹层销毁时前台可能落到鼠标下面的别的程序，
            // 主窗就沉到最底层、看起来像最小化。不能立刻抢（会被系统随后的
            // 激活覆盖），等 120ms 再抢回来。
            Form o = Owner;
            if (FocusBack && o != null && !o.IsDisposed && Win.GetForegroundWindow() != o.Handle)
            {
                Timer t = new Timer();
                t.Interval = 120;
                t.Tick += delegate
                {
                    t.Stop();
                    t.Dispose();
                    if (o.IsDisposed || !o.Visible) return;
                    if (App.Inserting) return;                 // 正在插入，别抢目标窗口
                    if (Win.GetForegroundWindow() == o.Handle) return;
                    try { Win.RestoreAppWindow(o); }
                    catch { }
                };
                t.Start();
            }
        }

        /// <summary>鼠标是不是落在这个弹层或它的 owner 上（用来判断“点的是自己这边”）。</summary>
        bool CursorOnMeOrOwner()
        {
            IntPtr u = Win.WindowUnderCursor();
            if (u == IntPtr.Zero) return false;
            IntPtr root = Win.GetAncestor(u, 2 /*GA_ROOT*/);
            if (root == Handle) return true;
            Form o = Owner;
            return o != null && root == o.Handle;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            shownAt = Environment.TickCount;
            Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, ClientRectangle);

            Color title = Theme.Dim2;
            Theme.Txt(g, ivMode ? "IV 历史" : "密钥历史", Theme.F(9.2f, FontStyle.Bold), title,
                new Rectangle(pad + Theme.Px(8), 0, ClientSize.Width - Theme.Px(40), headH), Theme.LeftMid);
            if (items.Count > 0)
                Theme.Txt(g, ivMode ? "单击 IV 载入" : "单击密钥载入", Theme.F(8.4f), Theme.Dim2,
                    new Rectangle(0, 0, ClientSize.Width - Theme.Px(34), headH),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (items.Count == 0)
            {
                Theme.Txt(g, ivMode ? "用过的 IV 会自动记在这里（最多 10 条）。" : "用过的密钥会自动记在这里（最多 10 条）。",
                    Theme.F(8.8f), Theme.Dim2,
                    new Rectangle(pad + Theme.Px(8), headH + pad, ClientSize.Width - Theme.Px(28), rowH), Theme.LeftMid);
            }

            for (int i = 0; i < items.Count; i++)
            {
                Rectangle r = RowRect(i);
                Rectangle inner = new Rectangle(r.X + Theme.Px(2), r.Y + Theme.Px(2), r.Width - Theme.Px(4), r.Height - Theme.Px(4));
                bool on = i == sel;
                bool hv = i == hover;
                if (on || hv) Theme.FillRound(g, inner, Theme.Px(6), on ? Theme.Sel : Theme.Hover);

                Color main = on ? Theme.OnSel : Theme.Text;
                Color sub = on ? Theme.OnSel : Theme.Dim2;

                Theme.Txt(g, items[i].Time.ToString("MM-dd HH:mm"), Theme.F(8.2f), sub,
                    new Rectangle(inner.X + Theme.Px(8), inner.Y, Theme.Px(70), inner.Height), Theme.LeftMid);

                // 备注：时间后面、密钥前面；空的显示灰色「备注」，点一下就能改
                Rectangle nr = NoteRect(i);
                string note = items[i].Note == null ? "" : items[i].Note;
                if (note.Length == 0)
                    Theme.Txt(g, "备注", Theme.F(8.4f), Theme.Dim2, nr, Theme.LeftMid);
                else
                    Theme.Txt(g, note, Theme.F(8.6f), on ? Theme.OnSel : Theme.Dim, nr, Theme.LeftMid);

                Theme.Txt(g, items[i].Text, Theme.F(9.4f), main,
                    new Rectangle(nr.Right + Theme.Px(6), inner.Y, Math.Max(Theme.Px(40), inner.Right - nr.Right - Theme.Px(36)), inner.Height), Theme.LeftMid);

                Color ic = hv ? Theme.Danger : sub;
                if (hv) Theme.FillRound(g, DelRect(i), Theme.Px(5), on ? Theme.Sel : Theme.Hover);
                Icons.Draw(g, "trash", new Rectangle(DelRect(i).X + Theme.Px(4), DelRect(i).Y + Theme.Px(4), Theme.Px(14), Theme.Px(14)), ic, 0.9f, 0);
            }

            using (Pen p = new Pen(Theme.Border)) g.DrawLine(p, pad, ClientSize.Height - Theme.Px(40), ClientSize.Width - pad, ClientSize.Height - Theme.Px(40));
            Theme.DrawWindowFrame(g, ClientSize.Width, ClientSize.Height);
        }
    }
}
