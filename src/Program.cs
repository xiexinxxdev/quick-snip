using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuickSnip
{
    public class HotkeyWindow : NativeWindow
    {
        App app;
        public HotkeyWindow(App a)
        {
            app = a;
            CreateHandle(new CreateParams());
        }
        protected override void WndProc(ref Message m)
        {
            try
            {
                if (m.Msg == Win.WM_HOTKEY)
                {
                    int hid = m.WParam.ToInt32();
                    Log.D("hk id=" + hid);
                    // 录制新热键时全局热键先到：若继续插入片段会抢走前台焦点，
                    // 对话框就收不到这次按键，表现成“重新录制没反应”。
                    if (App.HotkeyRecording) { Log.D("hk ignored while recording id=" + hid); return; }
                    if (hid == 2) app.ShowClipboard();
                    else if (hid == 3) app.OpenPage(1);
                    else if (hid == 4) app.OnHotkey();
                    else if (hid == 5) app.OpenPage(3);
                    else if (hid == 6) app.OpenPage(4);
                    else app.OnSnippetHotkey(hid);
                    return;
                }
                if (App.ShowManagerMsg != 0 && (uint)m.Msg == App.ShowManagerMsg) { app.ShowManager(); return; }
                if (App.TaskbarCreatedMsg != 0 && (uint)m.Msg == App.TaskbarCreatedMsg) { app.RecreateTray(); return; }
                if ((uint)m.Msg == App.TrayMsg) { app.OnTrayMessage((int)(m.LParam.ToInt64() & 0xFFFF)); return; }
                if (m.Msg == 0x031D) { app.OnClipboardUpdate(); return; }   // WM_CLIPBOARDUPDATE
            }
            catch (Exception ex) { Log.W("WndProc " + m.Msg + " failed: " + ex.Message); }
            base.WndProc(ref m);
        }
    }

    public class App : ApplicationContext
    {
        public static App Instance;
        public static uint ShowManagerMsg;
        bool cleanupDone;   // 退出收尾只做一次
        public static uint TaskbarCreatedMsg;
        public static string StartupMode = "";
        /// <summary>构建标识：显示在底栏，用来确认用户是否真的换到了新版本。</summary>
        public static string Version = "1.2.2";
        public static string BuildTag = "v" + Version;
        public static int StartupTick;
        static int StartupMs() { return unchecked(Environment.TickCount - StartupTick); }
        /// <summary>片段编辑器正在录制热键：此时全局热键一律不响应，避免抢走焦点导致录不到按键。</summary>
        public static bool HotkeyRecording;
        /// <summary>上一次 ApplyPageHotkeys 里注册失败/被占用改键的说明；设置页保存后用它提示用户。</summary>
        public static string PageHotkeyError;
        static readonly object PageStatusLock = new object();
        static readonly Dictionary<string, PageHotkeyStatus> pageHotkeyStatuses = new Dictionary<string, PageHotkeyStatus>(StringComparer.OrdinalIgnoreCase);

        /// <summary>读取某个页面热键的最近注册状态（lib / clip / sites / json / sm4）。</summary>
        public static PageHotkeyStatus GetPageHotkeyStatus(string pageKey)
        {
            if (string.IsNullOrEmpty(pageKey)) return null;
            lock (PageStatusLock)
            {
                PageHotkeyStatus s;
                return pageHotkeyStatuses.TryGetValue(pageKey, out s) ? s : null;
            }
        }

        static PageHotkeyStatus SetPageHotkeyStatus(string pageKey, HotkeyState state, string requested, string effective, string message, List<string> suggestions)
        {
            PageHotkeyStatus s = new PageHotkeyStatus();
            s.Key = pageKey;
            s.State = state;
            s.RequestedKey = requested ?? "";
            s.EffectiveKey = effective ?? "";
            s.Message = message ?? "";
            if (suggestions != null) s.Suggestions = new List<string>(suggestions);
            lock (PageStatusLock) pageHotkeyStatuses[pageKey] = s;
            return s;
        }

        /// <summary>探测一个组合键当前是否能被系统注册（临时用独立 id 注册后立即注销，不影响已注册的页面热键）。</summary>
        public static bool ProbeHotkeyFree(string key)
        {
            if (Instance == null || Instance.hk == null) return true;
            uint mods, vk;
            if (!Hotkeys.Parse(key, out mods, out vk)) return false;
            const int probeId = 0x7F01;
            bool ok = false;
            try { ok = Win.RegisterHotKey(Instance.hk.Handle, probeId, mods, vk); }
            catch { ok = false; }
            finally
            {
                if (ok) { try { Win.UnregisterHotKey(Instance.hk.Handle, probeId); } catch { } }
            }
            return ok;
        }

        static List<string> CollectTakenHotkeys(Store st)
        {
            List<string> taken = new List<string>();
            if (st == null) return taken;
            taken.Add(st.LibHotkey); taken.Add(st.ClipHotkey); taken.Add(st.JsonHotkey);
            taken.Add(st.Sm4Hotkey); taken.Add(st.SitesHotkey);
            if (st.Snippets != null)
            {
                for (int i = 0; i < st.Snippets.Count; i++)
                {
                    Snippet sn = st.Snippets[i];
                    if (sn != null && !string.IsNullOrEmpty(sn.Hotkey)) taken.Add(sn.Hotkey);
                }
            }
            return taken;
        }
        public static Icon AppIcon;
        public static Icon TrayIcon;
        public Store Store;
        ManagerForm manager;
        PopupForm popup;
        HotkeyWindow hk;
        TrayIcon tray;
        ThemedMenu trayMenu;
        public const uint TrayMsg = 0x8000 + 21;
        System.Windows.Forms.Timer clipTimer;
        ClipForm clipForm;
        DateTime suppressClipUntil = DateTime.MinValue;
        DateTime clipPauseUntil = DateTime.MinValue;
        bool clipPauseRestart;

        public static bool IsClipPaused()
        {
            if (Instance == null) return false;
            if (Instance.clipPauseRestart) return true;
            if (Instance.clipPauseUntil > DateTime.MinValue && DateTime.Now < Instance.clipPauseUntil) return true;
            return false;
        }

        public static void PauseClipboard(int minutes)
        {
            if (Instance == null) return;
            Instance.clipPauseRestart = minutes <= 0;
            Instance.clipPauseUntil = minutes <= 0 ? DateTime.MinValue : DateTime.Now.AddMinutes(minutes);
            Log.W("clip paused minutes=" + minutes + " untilRestart=" + Instance.clipPauseRestart);
        }

        public static void ResumeClipboard()
        {
            if (Instance == null) return;
            Instance.clipPauseRestart = false;
            Instance.clipPauseUntil = DateTime.MinValue;
            Log.W("clip resumed");
        }
        IntPtr clipTarget = IntPtr.Zero;
        /// <summary>打开剪贴板面板时，如果前台是快贴自己的窗口，记下它里面真正有焦点的控件。</summary>
        IntPtr clipOwnFocus = IntPtr.Zero;
        IntPtr lastTarget = IntPtr.Zero;
        /// <summary>最近一个"不是我们自己"的前台顶层窗口，由 WinEventHook 持续记录。</summary>
        public static IntPtr LastExternal = IntPtr.Zero;
        static Win.WinEventProc fgProc;
        static IntPtr fgHook = IntPtr.Zero;
        string savedClip;                       // 插入前的剪贴板文本快照
        StringCollection savedClipFiles;        // 插入前的文件列表快照
        Image savedClipImage;                   // 插入前的图片快照（独立副本）
        bool hadClip;                           // 是否存到了可还原的快照（文本 / 文件 / 图片任一）
        /// <summary>上一次为插入写进剪贴板的文本，用来判断剪贴板是不是还被我们自己占着。</summary>
        string lastPastedText;
        /// <summary>上一次写入后的剪贴板序列号；比文本比较更能区分“自己写的”和“用户又复制了相同文本”。</summary>
        uint lastPastedSeq;
        /// <summary>正在执行一次插入（OnChosen 里要 Pump 抽消息，期间可能再次收到热键）。</summary>
        bool inserting;
        /// <summary>是否正在插入（给弹层关闭时的前台恢复用，别把目标窗口抢掉）。</summary>
        public static bool Inserting { get { return Instance != null && Instance.inserting; } }
        bool exiting;

        /// <summary>
        /// 界面线程“卡顿探测”：磁盘被占满/杀毒扫描时，同步写盘会把 UI 线程堵住，
        /// 用户看到的就是“点不动 → 以为崩了”。这里每 2 秒从后台投一个空消息，
        /// 量它多久才被处理，超过 1.5 秒就记一行 ui stall，事后能对上时间点。
        /// </summary>
        System.Threading.Timer stallTimer;
        int stallPending;
        int lastStallLog;

        void StartStallWatch()
        {
            stallTimer = new System.Threading.Timer(delegate { ProbeStall(); }, null, 2000, 2000);
        }

        void ProbeStall()
        {
            if (exiting || manager == null || manager.IsDisposed || !manager.IsHandleCreated) return;
            // 上一探针还没被处理（说明 UI 还堵着），不要继续堆
            if (Interlocked.CompareExchange(ref stallPending, 1, 0) != 0) return;
            int t0 = Environment.TickCount;
            try
            {
                manager.BeginInvoke((MethodInvoker)delegate
                {
                    Interlocked.Exchange(ref stallPending, 0);
                    int d = unchecked(Environment.TickCount - t0);
                    if (d < 1500) return;
                    int now = Environment.TickCount;
                    if (unchecked(now - lastStallLog) < 5000) return;
                    lastStallLog = now;
                    Log.W("ui stall ~" + d + " ms (disk busy?)");
                });
            }
            catch
            {
                Interlocked.Exchange(ref stallPending, 0);
            }
        }

        public App()
        {
            Instance = this;
            if (StartupTick == 0) StartupTick = Environment.TickCount;
            Log.W("App ctor start +" + StartupMs() + "ms");
            string path = Store.ResolveDataPath();
            bool first = !File.Exists(path);
            Store = Store.Load();
            // 便携 exe 常被放到 Program Files 之类没写权限的目录：Save() 只记日志，
            // 用户会以为设置生效、重启却全没了。启动时探一次，随后用气泡说明。
            Store.ProbeWritable();
            // 只在「第一次运行」时播种示例片段：数据文件存在但片段为空是用户自己删空的，不该再冒出来
            if (first)
            {
                Store.SeedIfEmpty();
                Store.Save();
            }

            Log.W("store loaded +" + StartupMs() + "ms, snippets=" + Store.Snippets.Count + " path=" + Store.DataPath);
            try { SitesStore.I = SitesStore.LoadStore(); if (string.IsNullOrEmpty(SitesStore.I.LoadError)) SitesStore.CleanupUnusedFavicons(); } catch (Exception exs) { Log.W("sites store init failed: " + exs.Message); }
            try { Achievements.LoadOnce(); } catch (Exception ex2) { Log.W("achievements init failed: " + ex2.Message); }
            if (Achievements.I != null)
                Achievements.Unlocked += delegate(string msg) { Balloon("解锁成就 · " + msg); };
            Theme.ApplyFromSetting(Store.ThemeMode);
            Log.W("theme=" + Store.ThemeMode + " light=" + Theme.IsLight);
            AppIcon = LoadIcon(32);
            int traySz = SystemInformation.SmallIconSize.Width;
            if (traySz < 16) traySz = 16;
            TrayIcon = LoadIcon(traySz);
            Log.W("app icons +" + StartupMs() + "ms");

            manager = new ManagerForm();
            manager.Store = Store;
            StartStallWatch();
            manager.Icon = AppIcon;
            Log.W("manager built +" + StartupMs() + "ms");

            hk = new HotkeyWindow(this);
            HookForeground();
            // 主热键已并入「页面快捷键」，由 ApplyPageHotkeys 统一注册

            BuildTray();
            Log.W("tray built +" + StartupMs() + "ms, hotkey=" + Store.LibHotkey);
            try
            {
                string notice = "";
                if (!string.IsNullOrEmpty(Store.RecoveryNotice)) notice += Store.RecoveryNotice;
                if (SitesStore.I != null && !string.IsNullOrEmpty(SitesStore.I.RecoveryNotice))
                    notice += (notice.Length > 0 ? "\n" : "") + SitesStore.I.RecoveryNotice;
                if (SitesStore.I != null && SitesStore.I.SaveLocked && !string.IsNullOrEmpty(SitesStore.I.LoadError))
                    notice += (notice.Length > 0 ? "\n" : "") + "网址数据读取失败，原文件已保留，本次修改不会自动保存。";
                if (!Store.DataWritable)
                    notice += (notice.Length > 0 ? "\n" : "") + "数据不可写：当前设置、片段等修改无法保存。请检查数据目录权限，或确认数据文件没有被设为只读/被其他程序占用（只读或被占用的文件见日志）。";
                if (notice.Length > 0)
                {
                    Log.W("recovery notice: " + notice.Replace("\n", " | "));
                    Balloon(notice);
                }
            }
            catch (Exception exr) { Log.W("recovery notice failed: " + exr.Message); }
            try
            {
                string vf = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Store.ResolveDataPath()), "QuickSnip.version");
                string lastVer = System.IO.File.Exists(vf) ? System.IO.File.ReadAllText(vf).Trim() : "";
                if (lastVer != Version)
                {
                    System.IO.File.WriteAllText(vf, Version);
                    Log.W("version marker " + (lastVer.Length == 0 ? "(new)" : lastVer) + " -> " + Version);
                    if (lastVer.Length > 0) Balloon("已更新到 v" + Version + "，右键托盘可看新功能。");
                    else Balloon("QuickSnip v" + Version + " 已启动。");
                }
            }
            catch { }
            if (MaybeElevateForTray()) return;
            RegisterSnippetHotkeys();
            ClipStore.Load();
            ClipStore.KeepDays = Store.ClipKeepDays;
            // 启动时先按「保留天数」清一次；没有配置天数就完全不动
            if (ClipStore.KeepDays > 0 && ClipStore.Items.Count > 0)
            {
                int before = ClipStore.Items.Count;
                ClipStore.Trim();
                if (ClipStore.Items.Count != before) ClipStore.Save();
            }
            // SM4 引擎自检：跑国标向量，异常只记日志不影响启动
            try
            {
                string sm4err = Sm4.SelfTest();
                if (sm4err.Length == 0) Log.D("sm4 selftest ok");
                else Log.W("sm4 selftest FAILED: " + sm4err);
            }
            catch (Exception ex) { Log.W("sm4 selftest crashed: " + ex.Message); }
            Win.AddClipboardFormatListener(hk.Handle);
            ApplyPageHotkeys();
            // 双击 exe 就应该看到界面；只有 --tray（开机自启）才静默进托盘
            if (StartupMode != "tray" && StartupMode != "popup") ShowManager();
            Log.W("app ready, visible=" + (manager.IsDisposed ? "disposed" : manager.Visible.ToString()));
            Log.D("startup mode=[" + StartupMode + "]");
            if (Environment.GetEnvironmentVariable("QS_DEBUG") == "1")
            {
                System.Windows.Forms.Timer hb = new System.Windows.Forms.Timer();
                hb.Interval = 1000;
                hb.Tick += delegate { Log.W("hb popupVisible=" + (popup != null && popup.Visible) + " fg=" + Win.GetForegroundWindow()); };
                hb.Start();
            }
            if (StartupMode == "tray") Log.W("started silently in tray");
            if (Store.AutoBackupMode == 2)
            {
                try
                {
                    AutoBackupResult ab = AutoBackupService.RunIfDue(Store, Version, false, DateTime.Now);
                    if (ab.Ran) Log.W("startup auto backup ok=" + ab.Ok + " pruned=" + ab.Pruned + (ab.Ok ? "" : " err=" + ab.Error));
                }
                catch (Exception exb) { Log.W("startup auto backup failed: " + exb.Message); }
            }
            if (StartupMode.Length > 0 && StartupMode != "tray")
            {
                System.Windows.Forms.Timer t2 = new System.Windows.Forms.Timer();
                t2.Interval = 150;
                t2.Tick += delegate
                {
                    t2.Stop();
                    t2.Dispose();
                    Log.D("startup tick -> " + StartupMode);
                    try
                    {
                        if (StartupMode == "popup") OnHotkey();
                        else if (StartupMode == "settings") ShowSettings(manager);
                        else ShowManager();
                    }
                    catch (Exception ex) { Log.W("startup show failed: " + ex); }
                };
                t2.Start();
            }
        }


        public static readonly System.Collections.Generic.Dictionary<int, string> SnippetHotkeys = new System.Collections.Generic.Dictionary<int, string>();
        System.Collections.Generic.List<int> snippetHotkeyIds = new System.Collections.Generic.List<int>();
        /// <summary>片段热键的下一个编号（只增不复用，避免队列里的旧 WM_HOTKEY 插错片段）。</summary>
        int nextSnippetHotkeyId = 100;

        /// <summary>注册/重注册「片段专属快捷键」——数据改动后调用一次即可。</summary>
        public static void ApplySnippetHotkeys()
        {
            if (Instance == null) return;
            try { Instance.RegisterSnippetHotkeys(); }
            catch (Exception ex) { Log.W("snippet hotkeys failed: " + ex.Message); }
        }

        /// <summary>
        /// 录制快捷键前临时注销全部全局热键。注册过的组合键会被系统吞掉、只发 WM_HOTKEY，
        /// 前台窗口根本收不到 WM_KEYDOWN，所以「重录一个已存在组合键」时对话框没有反应。
        /// </summary>
        public static void SuspendHotkeys()
        {
            if (Instance == null || Instance.hk == null) return;
            IntPtr h = Instance.hk.Handle;
            for (int i = 2; i <= 6; i++) { try { Win.UnregisterHotKey(h, i); } catch { } }
            for (int i = 0; i < Instance.snippetHotkeyIds.Count; i++)
            {
                int id = Instance.snippetHotkeyIds[i];
                try { Win.UnregisterHotKey(h, id); } catch { }
            }
        }

        /// <summary>录制结束（或取消）后把页面热键与片段热键全部注册回来。</summary>
        public static void ResumeHotkeys()
        {
            if (Instance == null) return;
            ApplyPageHotkeys();
            ApplySnippetHotkeys();
        }

        void RegisterSnippetHotkeys()
        {
            for (int i = 0; i < snippetHotkeyIds.Count; i++) Win.UnregisterHotKey(hk.Handle, snippetHotkeyIds[i]);
            snippetHotkeyIds.Clear();
            SnippetHotkeys.Clear();
            // id 只增不减：WM_HOTKEY 只带 id 不带组合键，如果重注册后把 100 又分给
            // 另一条片段，队列里那条旧消息就会插错片段。从上次用到的号继续往上发即可。
            // 但 RegisterHotKey 的 id 上限是 0xBFFF，长期反复改快捷键总有把号发完的一天；
            // 到 0xB000 就绕回 100 —— 此时队列里不可能还留着几万次注册之前的旧消息。
            if (nextSnippetHotkeyId < 100 || nextSnippetHotkeyId > 0xB000) nextSnippetHotkeyId = 100;
            int id = nextSnippetHotkeyId;
            for (int i = 0; i < Store.Snippets.Count; i++)
            {
                Snippet s = Store.Snippets[i];
                if (s == null || !s.Enabled || string.IsNullOrEmpty(s.Hotkey)) continue;
                if (Hotkeys.IsBuiltinSearchKey(s.Hotkey))
                {
                    Log.W("snippet hotkey reserved for builtin search, skipped: " + s.Hotkey);
                    continue;
                }
                uint mods, vk;
                if (!Hotkeys.Parse(s.Hotkey, out mods, out vk)) { Log.W("snippet hotkey parse fail: " + s.Hotkey); continue; }
                if (Win.RegisterHotKey(hk.Handle, id, mods, vk))
                {
                    SnippetHotkeys[id] = s.Id;
                    snippetHotkeyIds.Add(id);
                    id++;
                }
                else Log.W("snippet hotkey register fail: " + s.Hotkey + " (id=" + id + ")");
            }
            nextSnippetHotkeyId = id;
            Log.D("snippet hotkeys=" + SnippetHotkeys.Count);
        }

        public void OnSnippetHotkey(int id)
        {
            string sid;
            if (!SnippetHotkeys.TryGetValue(id, out sid)) return;
            for (int i = 0; i < Store.Snippets.Count; i++)
            {
                if (Store.Snippets[i].Id == sid)
                {
                    // 停用残留的注册（例如热键刚被停用、消息还在队列里）不插入
                    if (!Store.Snippets[i].Enabled) return;
                    InsertSnippet(Store.Snippets[i]);
                    return;
                }
            }
        }

        /// <summary>注册/重注册页面快捷键：2=剪贴板 3=JSON 4=文本快贴 5=加解密 6=网址快贴；同时记录每个热键的状态供设置页展示。</summary>
        public static void ApplyPageHotkeys()
        {
            if (Instance == null || Instance.hk == null) return;
            PageHotkeyError = null;
            lock (PageStatusLock) pageHotkeyStatuses.Clear();
            IntPtr h = Instance.hk.Handle;
            try { Win.UnregisterHotKey(h, 2); } catch { }
            try { Win.UnregisterHotKey(h, 3); } catch { }
            try { Win.UnregisterHotKey(h, 4); } catch { }
            try { Win.UnregisterHotKey(h, 5); } catch { }
            try { Win.UnregisterHotKey(h, 6); } catch { }

            Store st = Instance.Store;
            string clip = st.ClipHotkey ?? "";
            if (clip.Length == 0) clip = "Alt+V";
            string sitesKey = st.SitesHotkey ?? "";
            if (sitesKey.Length == 0) sitesKey = "Ctrl+Alt+O";

            RegisterSimplePageHotkey(h, st, "clip", "剪贴板页", st.TabClip, clip, 2);
            RegisterSimplePageHotkey(h, st, "json", "JSON 页", st.TabJson, st.JsonHotkey, 3);
            RegisterSimplePageHotkey(h, st, "lib", "文本快贴页", st.TabLib, st.LibHotkey, 4);

            // SM4 页：原键被占用时自动退到推荐备选键，并把降级原因记进状态
            string sm4Req = st.Sm4Hotkey ?? "";
            if (!st.TabSm4)
            {
                SetPageHotkeyStatus("sm4", HotkeyState.Disabled, sm4Req, "", "未启用（SM4 加解密选项卡已停用）", null);
            }
            else if (sm4Req.Length == 0)
            {
                SetPageHotkeyStatus("sm4", HotkeyState.Unset, "", "", "未设置热键", null);
            }
            else
            {
                uint mods, vk;
                if (Hotkeys.IsBuiltinSearchKey(sm4Req))
                {
                    Log.W("sm4 hotkey reserved for builtin search: " + sm4Req);
                    SetPageHotkeyStatus("sm4", HotkeyState.Reserved, sm4Req, "", "「" + sm4Req + "」是内置搜索快捷键，不能用作全局热键，未注册", null);
                    AddPageHotkeyError("加解密页的 " + sm4Req + " 是内置搜索快捷键，未注册，请换一个组合键。");
                }
                else if (!Hotkeys.Parse(sm4Req, out mods, out vk))
                {
                    Log.W("sm4 hotkey parse fail: " + sm4Req);
                    SetPageHotkeyStatus("sm4", HotkeyState.ParseError, sm4Req, "", "格式无法识别，未注册", null);
                    AddPageHotkeyError("加解密页的热键格式无法识别，未注册。");
                }
                else if (Win.RegisterHotKey(h, 5, mods, vk))
                {
                    Log.D("sm4 hotkey " + sm4Req + " ok");
                    SetPageHotkeyStatus("sm4", HotkeyState.Registered, sm4Req, sm4Req, "已注册", null);
                }
                else
                {
                    // 被别的软件占用了就自动退到备选键，免得这个功能悄悄失效；
                    // 备选键由 HotkeyAdvisor 避开页面/片段热键并实时探测系统是否可用
                    List<string> alts = HotkeyAdvisor.Recommend(sm4Req, CollectTakenHotkeys(st), ProbeHotkeyFree, 3);
                    bool ok = false;
                    string usedAlt = "";
                    for (int i = 0; i < alts.Count && !ok; i++)
                    {
                        if (!Hotkeys.Parse(alts[i], out mods, out vk)) continue;
                        if (!Win.RegisterHotKey(h, 5, mods, vk)) continue;
                        usedAlt = alts[i];
                        ok = true;
                    }
                    if (ok)
                    {
                        Log.W("sm4 hotkey " + sm4Req + " busy, fallback to " + usedAlt);
                        SetPageHotkeyStatus("sm4", HotkeyState.Fallback, sm4Req, usedAlt,
                            "原快捷键 " + sm4Req + " 被占用，已自动改用 " + usedAlt, null);
                        AddPageHotkeyError("加解密页的 " + sm4Req + " 被其他程序占用，已自动改用 " + usedAlt + "。");
                        st.Sm4Hotkey = usedAlt;
                        st.Save();
                    }
                    else
                    {
                        Log.W("sm4 hotkey fail: " + sm4Req);
                        List<string> sug = HotkeyAdvisor.Recommend(sm4Req, CollectTakenHotkeys(st), ProbeHotkeyFree, 3);
                        SetPageHotkeyStatus("sm4", HotkeyState.Failed, sm4Req, "",
                            "原快捷键 " + sm4Req + " 被占用，备选键也不可用", sug);
                        AddPageHotkeyError("加解密页的热键都被占用了，暂时没法用快捷键打开。");
                    }
                }
            }

            RegisterSimplePageHotkey(h, st, "sites", "网址快贴", st.TabSites, sitesKey, 6);
        }

        static void RegisterSimplePageHotkey(IntPtr h, Store st, string pageKey, string label, bool enabled, string key, int id)
        {
            key = key ?? "";
            if (!enabled)
            {
                SetPageHotkeyStatus(pageKey, HotkeyState.Disabled, key, "", "未启用（" + label.Replace("页", "") + "选项卡已停用）", null);
                return;
            }
            if (key.Length == 0)
            {
                SetPageHotkeyStatus(pageKey, HotkeyState.Unset, "", "", "未设置热键", null);
                return;
            }
            uint mods, vk;
            if (Hotkeys.IsBuiltinSearchKey(key))
            {
                Log.W(pageKey + " hotkey reserved for builtin search: " + key);
                SetPageHotkeyStatus(pageKey, HotkeyState.Reserved, key, "", "「" + key + "」是内置搜索快捷键，不能用作全局热键，未注册", null);
                AddPageHotkeyError(label + "的 " + key + " 是内置搜索快捷键，未注册，请换一个组合键。");
                return;
            }
            if (!Hotkeys.Parse(key, out mods, out vk))
            {
                Log.W(pageKey + " hotkey parse fail: " + key);
                SetPageHotkeyStatus(pageKey, HotkeyState.ParseError, key, "", "格式无法识别，未注册", null);
                AddPageHotkeyError(label + "的热键格式无法识别，未注册。");
                return;
            }
            if (Win.RegisterHotKey(h, id, mods, vk))
            {
                Log.D(pageKey + " hotkey " + key + " ok");
                SetPageHotkeyStatus(pageKey, HotkeyState.Registered, key, key, "已注册", null);
                return;
            }
            Log.W(pageKey + " hotkey fail: " + key);
            List<string> sug = HotkeyAdvisor.Recommend(key, CollectTakenHotkeys(st), ProbeHotkeyFree, 3);
            SetPageHotkeyStatus(pageKey, HotkeyState.Busy, key, "", "被其他程序占用，未注册", sug);
            string err = label + "的 " + key + " 被其他程序占用，可能无法使用。";
            if (sug.Count > 0) err += "建议改用 " + string.Join(" 或 ", sug.ToArray()) + "。";
            AddPageHotkeyError(err);
        }

        static void AddPageHotkeyError(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            if (string.IsNullOrEmpty(PageHotkeyError)) PageHotkeyError = msg;
            else PageHotkeyError += "；" + msg;
        }

        /// <summary>打开主页并切到指定选项卡（1=JSON，0=文本快贴）。</summary>
        public void RefreshTabs() { if (manager != null) manager.ApplyTabVisibility(); }

        public void OpenPage(int tab)
        {
            if (manager != null && !manager.TabEnabledByIndex(tab)) return;
            ShowManager();
            if (manager != null) manager.ShowTab(tab);
        }
        void BuildTray()
        {
            if (tray == null) tray = new TrayIcon(hk.Handle, 1, TrayMsg);
            tray.Remove();
            bool ok = tray.Add(TrayIcon == null ? AppIcon : TrayIcon, "快贴 " + BuildTag);
            Log.W("tray add ok=" + ok + " err=" + tray.LastError + " hwnd=" + hk.Handle + " icon=" + (TrayIcon == null ? "NULL" : TrayIcon.Width + "x" + TrayIcon.Height));
            if (!ok) ScheduleTrayRetry(1);
            else ScheduleTrayRefresh();
        }

        /// <summary>
        /// 注册成功后 2.5 秒再"删除+重加"一次。
        /// Win10 在 Explorer 还没准备好通知区时 NIM_ADD 会返回成功、图标却被静默丢弃，
        /// 这是已知时序问题；重加一次通常就出现了。
        /// </summary>
        void ScheduleTrayRefresh()
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 2500;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                if (tray == null || !tray.Added) return;
                bool ok = tray.Refresh();
                Log.W("tray refresh ok=" + ok + " err=" + tray.LastError);
            };
            t.Start();
        }

        /// <summary>手动重挂托盘图标（设置页按钮），用于"注册成功但看不到图标"的情况。</summary>
        public void ReplayTray()
        {
            bool ok = tray == null ? false : tray.Refresh();
            Log.W("tray replay ok=" + ok + " err=" + (tray == null ? -1 : tray.LastError));
            if (!ok && tray != null)
            {
                tray.Remove();
                BuildTray();
            }
        }

        /// <summary>托盘注册失败后的重试间隔：1/2/4/8/15 秒，最多重试 6 次（Explorer 偶尔启动比我们慢）。</summary>
        static int TrayRetryDelayMs(int attempt)
        {
            switch (attempt)
            {
                case 1: return 1000;
                case 2: return 2000;
                case 3: return 4000;
                case 4: return 8000;
                default: return 15000;
            }
        }

        /// <summary>托盘注册失败时按 1/2/4/8/15 秒的间隔重试，最多 6 次（Explorer 偶尔启动比我们慢）。</summary>
        void ScheduleTrayRetry(int attempt)
        {
            if (attempt > 6) { Log.W("tray give up after " + (attempt - 1) + " retries, err=" + tray.LastError); return; }
            int delay = TrayRetryDelayMs(attempt);
            System.Windows.Forms.Timer retry = new System.Windows.Forms.Timer();
            retry.Interval = delay;
            retry.Tick += delegate
            {
                retry.Stop();
                retry.Dispose();
                if (tray == null) return;
                if (tray.Added) return;
                bool ok2 = tray.Add(TrayIcon == null ? AppIcon : TrayIcon, "快贴 " + BuildTag);
                Log.W("tray add retry#" + attempt + " ok=" + ok2 + " err=" + tray.LastError);
                if (!ok2) ScheduleTrayRetry(attempt + 1);
                else ScheduleTrayRefresh();
            };
            retry.Start();
        }

        /// <summary>托盘图标注册被系统拒绝（错误 5 = 权限级别不一致）时，提示以管理员身份重启。</summary>
        /// <summary>托盘被拒时提示提权；返回 true 表示已经重启为管理员实例、本进程应立刻收工。</summary>
        bool MaybeElevateForTray()
        {
            try
            {
                if (tray == null || tray.Added) return false;
                if (tray.LastError != 5) return false;
                foreach (string a in Environment.GetCommandLineArgs())
                    if (a == "--noelevate") return false;
                if (Environment.GetEnvironmentVariable("QS_TEST") == "1") { Log.W("elevate skipped (QS_TEST)"); return false; }
                if (IsElevated()) { Log.W("elevate skipped (already elevated)"); return false; }
                if (ConfirmForm.Ask(null, "快贴",
                    "托盘图标被系统拒绝了：权限级别不一致，一般是系统里的资源管理器权限更高。\r\n\r\n" +
                    "是否以管理员身份重新启动 QuickSnip？\r\n" +
                    "选“否”本次仍可用快捷键，只是任务栏右下角没有图标。", "是") && RelaunchElevated()) { Log.W("quit: elevate relaunch"); exiting = true; CleanupForQuit(); return true; }
                return false;
            }
            catch (Exception ex) { Log.W("maybe elevate failed: " + ex.Message); }
            return false;
        }

        static bool IsElevated()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal p = new System.Security.Principal.WindowsPrincipal(id);
                return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        bool RelaunchElevated()
        {
            try
            {
                string args = Program.BuildElevatedArgs(Environment.GetCommandLineArgs());
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath, args);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                System.Diagnostics.Process.Start(psi);
                Log.W("relaunched elevated args=[" + args + "]");
                return true;
            }
            catch (Exception ex)
            {
                Log.W("relaunch elevated failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>托盘图标的鼠标消息（低 16 位是 WM_* 消息）。</summary>
        public void OnTrayMessage(int ev)
        {
            try
            {
                if (ev == 0x0203) { ShowManager(); return; }   // 双击
                if (ev == 0x0202) { ShowManager(); return; }     // 单击：只开主窗口
                if (ev == 0x0205)                              // 右键
                {
                    BuildTrayMenu();
                    trayMenu.Show(Cursor.Position);
                }
            }
            catch (Exception ex) { Log.W("tray message failed: " + ex.Message); }
        }

        void BuildTrayMenu()
        {
            if (trayMenu == null)
            {
                trayMenu = new ThemedMenu();
                // 托盘菜单位于屏幕右下角，系统的右下投影会被看成一条脏边，
                // 且与应用统一的细边框风格不协调；只关掉托盘菜单的阴影。
                trayMenu.DropShadowEnabled = false;
            }
            trayMenu.Items.Clear();
            // 托盘菜单只留通用功能；SM4 那行对非开发用户没用，去掉（页面本身仍在主窗里）。
            trayMenu.AddItem("打开管理界面", delegate { ShowManager(); });
            if (Store.TabLib) trayMenu.AddItem("搜索并插入  (" + Store.LibHotkey + ")", delegate { OnHotkey(); });
            if (Store.TabClip)
            {
                trayMenu.AddItem("剪贴板历史  (" + Store.ClipHotkey + ")", delegate { ShowClipboard(); });
                bool clipPaused = IsClipPaused();
                ToolStripMenuItem clipSub = trayMenu.AddSub(clipPaused ? "剪贴板记录（已暂停）" : "剪贴板记录");
                ToolStripMenuItem resumeItem = trayMenu.AddSubItem(clipSub, "恢复记录", delegate { ResumeClipboard(); Balloon("剪贴板记录已恢复"); });
                if (resumeItem != null) resumeItem.Enabled = clipPaused;
                trayMenu.AddSubItem(clipSub, "暂停 5 分钟", delegate { PauseClipboard(5); Balloon("剪贴板记录已暂停 5 分钟"); });
                trayMenu.AddSubItem(clipSub, "暂停 15 分钟", delegate { PauseClipboard(15); Balloon("剪贴板记录已暂停 15 分钟"); });
                trayMenu.AddSubItem(clipSub, "暂停直到重启", delegate { PauseClipboard(0); Balloon("剪贴板记录已暂停，重启软件后恢复"); });
            }
            if (Store.TabSites) trayMenu.AddItem("网址快贴  (" + (string.IsNullOrEmpty(Store.SitesHotkey) ? "Ctrl+Alt+O" : Store.SitesHotkey) + ")", delegate { OpenPage(4); });
            trayMenu.AddSep();
            trayMenu.AddItem("设置", delegate { ShowSettings(manager != null && manager.Visible ? (IWin32Window)manager : null); });
            trayMenu.AddItem("帮助", delegate { InfoForm.ShowHelp(manager != null && manager.Visible ? (IWin32Window)manager : null); });
            trayMenu.AddItem("关于软件", delegate { InfoForm.ShowAbout(manager != null && manager.Visible ? (IWin32Window)manager : null); });
            trayMenu.AddSep();
            trayMenu.AddItem("退出", delegate { Exit(); });
            // 菜单对象是第一次弹托盘时建的；主题可能在之后才被切换（浅→深），
            // 这里每次弹出前重挂一遍配色，否则会留下“白底 + 浅灰字”。
            trayMenu.ApplyTheme();
        }

        /// <summary>优先用 exe 旁边的 app.ico（按系统需要的尺寸取原始帧），其次 exe 内嵌图标和 app.ico 资源。</summary>
        public static Icon LoadIcon(int size)
        {
            try
            {
                string ico = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "app.ico");
                if (File.Exists(ico))
                {
                    Icon i = Win.LoadIconFile(ico, size);
                    if (i != null) return i;
                }
            }
            catch { }
            try
            {
                using (Icon exe = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                    if (exe != null) return (Icon)exe.Clone();
            }
            catch { }
            try
            {
                using (Stream st = typeof(App).Assembly.GetManifestResourceStream("app.ico"))
                    if (st != null) return new Icon(st, size, size);
            }
            catch { }
            return null;
        }

        /// <summary>资源管理器重启（TaskbarCreated）后重新挂托盘图标。</summary>
        public void RecreateTray()
        {
            Log.W("TaskbarCreated -> recreate tray");
            try
            {
                if (tray != null) { tray.Remove(); tray.Dispose(); tray = null; }
                BuildTray();
            }
            catch (Exception ex) { Log.W("recreate tray failed: " + ex.Message); }
        }

        /// <summary>持续记录最近一个非本程序的前台窗口（EVENT_SYSTEM_FOREGROUND，out-of-context）。</summary>
        void HookForeground()
        {
            try
            {
                fgProc = delegate(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint tid, uint time)
                {
                    if (idObject != 0 || hwnd == IntPtr.Zero) return;
                    if (Win.IsOwnWindow(hwnd)) return;
                    LastExternal = hwnd;
                };
                fgHook = Win.SetWinEventHook(3 /*EVENT_SYSTEM_FOREGROUND*/, 3, IntPtr.Zero, fgProc, 0, 0, 0 /*WINEVENT_OUTOFCONTEXT*/);
                IntPtr now = Win.GetForegroundWindow();
                if (now != IntPtr.Zero && !Win.IsOwnWindow(now)) LastExternal = now;
                Log.W("foreground hook=" + fgHook + " seed=" + LastExternal);
            }
            catch (Exception ex) { Log.W("hook fail: " + ex.Message); }
        }

        /// <summary>剪贴板变化：抓取并入库（自己写剪贴板时跳过）。</summary>
        public void OnClipboardUpdate()
        {
            try
            {
                if (exiting) return;
                if (DateTime.Now < suppressClipUntil) return;
                if (IsClipPaused()) return;
                // 隐私过滤：密码管理器、网银等窗口复制的内容不落盘。
                // 优先看剪贴板 owner 窗口（通常就是复制来源），拿不到再看前台/最近外部窗口。
                IntPtr src = Win.ClipboardOwnerWindow();
                if (src == IntPtr.Zero || Win.IsOwnWindow(src))
                {
                    IntPtr fg = Win.GetForegroundWindow();
                    src = (fg != IntPtr.Zero && !Win.IsOwnWindow(fg)) ? fg : LastExternal;
                }
                string srcProc = Win.ProcessNameOfWindow(src);
                string srcTitle = Win.WindowTitleOf(src);
                if (ClipPrivacy.IsExcluded(srcProc, srcTitle, Store != null ? Store.ClipExcludeRules : null))
                {
                    Log.W("clip skipped by privacy exclude proc=" + srcProc);
                    return;
                }
                ClipStore.Load();
                bool added = false;
                IDataObject d = null;
                try { d = Clipboard.GetDataObject(); } catch { }
                if (d != null)
                {
                    if (d.GetDataPresent(DataFormats.FileDrop))
                    {
                        string[] files = null;
                        try { StringCollection sc = Clipboard.GetFileDropList(); files = new string[sc.Count]; sc.CopyTo(files, 0); } catch { }
                        if (files != null && files.Length > 0)
                        {
                            added = ClipStore.AddFiles(files);
                            if (!added && ClipStore.LastAddError != null) Balloon(ClipStore.LastAddError);
                        }
                    }
                    else if (d.GetDataPresent(DataFormats.Bitmap) && !d.GetDataPresent(DataFormats.UnicodeText))
                    {
                        Image img = null;
                        try { img = Clipboard.GetImage(); } catch { }
                        if (img != null) { using (img) added = ClipStore.AddImage(img); }
                        if (!added && ClipStore.LastAddError != null) Balloon(ClipStore.LastAddError);
                    }
                    else if (d.GetDataPresent(DataFormats.UnicodeText) || d.GetDataPresent(DataFormats.Text))
                    {
                        string text = "";
                        try { text = Clipboard.GetText(); } catch { }
                        added = ClipStore.AddText(text);
                        // 超长内容会被直接丢弃（避免长期占内存）：明确提示一次，别让用户以为记录丢了
                        if (!added && ClipStore.LastAddError != null) Balloon(ClipStore.LastAddError);
                    }
                }
                if (added && clipForm != null && !clipForm.IsDisposed && clipForm.Visible) clipForm.Reload();
            }
            catch (Exception ex) { Log.W("clip update fail: " + ex.Message); }
        }

        /// <summary>
        /// 记录“打开剪贴板面板之前用户所在的窗口”。面板已经打开时（例如固定窗口开着又切到别的程序再按热键），
        /// 只有前台仍是我们自己的剪贴板面板本身才保留原目标；否则按当前前台重新记录，避免粘回旧窗口。
        /// </summary>
        void CaptureClipboardTarget(bool keepIfPanelActive)
        {
            IntPtr fg = Win.FocusedTopLevel();
            if (keepIfPanelActive && clipForm != null && !clipForm.IsDisposed && fg == clipForm.Handle) return;
            clipOwnFocus = IntPtr.Zero;
            if (fg != IntPtr.Zero && Win.IsOwnWindow(fg))
            {
                clipOwnFocus = Win.GetFocus();
            }
            else
            {
                if (fg == IntPtr.Zero) fg = Win.WindowUnderCursor();
                if (fg == IntPtr.Zero || Win.IsOwnWindow(fg)) fg = LastExternal;
            }
            clipTarget = fg;
            Log.W("clip show, target=" + Win.Describe(fg) + " ownFocus=" + clipOwnFocus);
        }

        /// <summary>打开剪贴板历史面板，选中后粘贴到打开面板之前的窗口。</summary>
        public void ShowClipboard()
        {
            // 前台是快贴自己的窗口时也要记下来：用户常常在 JSON 页里按 Alt+V，
            // 选完条目就希望粘回那个输入框。以前这里把“自己的窗口”直接换成了
            // 鼠标下的窗口/最近外部窗口，结果要么记成 0，要么落到别的程序里。
            if (clipForm != null && !clipForm.IsDisposed && clipForm.Visible)
            {
                CaptureClipboardTarget(true);
                try { Win.EnsureForeground(clipForm.Handle, 200); clipForm.Activate(); clipForm.FocusSearch(); }
                catch { }
                return;
            }
            CaptureClipboardTarget(false);
            if (clipForm == null || clipForm.IsDisposed) clipForm = new ClipForm();
            clipForm.Icon = AppIcon;
            try
            {
                // 目标必须是刚显示出来的面板窗口：hk 是隐藏的热键消息窗，永远不可能变成前台，
                // 拿它等 200ms 只会空转并把焦点乱切
                clipForm.Show();
                Win.EnsureForeground(clipForm.Handle, 200);
                clipForm.Activate();
                clipForm.FocusSearch();
            }
            catch (Exception ex) { Log.W("clip form fail: " + ex.Message); return; }

            clipForm.FormClosed -= ClipClosed;
            clipForm.FormClosed += ClipClosed;
        }

        void ClipClosed(object sender, FormClosedEventArgs e)
        {
            ClipForm f = sender as ClipForm;
            ClipItem it = f == null ? null : f.Picked;
            if (f != null && f.CloseWithPaste && it != null) PasteClip(it, false);
        }

        public bool PasteClipFromPage(ClipItem it)
        {
            clipTarget = LastExternal;
            return PasteClip(it, true);
        }

        bool PasteClip(ClipItem it, bool fromPage)
        {
            IntPtr target = clipTarget;
            bool ownTarget = target != IntPtr.Zero && Win.IsOwnWindow(target);
            if (!ownTarget)
            {
                if (target == IntPtr.Zero) target = LastExternal;
                // 不再退到 FocusedTopLevel()：弹窗关闭后它可能已经是我们自己的面板，
                // 也可能已经把前台让给了下面的窗口（IDEA），粘过去就完全错了。
            }
            Log.W("clip paste target=" + Win.Describe(target) + " own=" + ownTarget);
            try
            {
                if (it.Kind == ClipItem.KindFiles)
                {
                    StringCollection col = new StringCollection();
                    foreach (string p in (it.Text ?? "").Split('\n')) if (p.Trim().Length > 0) col.Add(p.Trim());
                    if (col.Count == 0)
                    {
                        Balloon("这条文件记录里没有有效路径，无法复制。");
                        return false;
                    }
                    Clipboard.SetFileDropList(col);
                }
                else if (it.Kind == ClipItem.KindImage)
                {
                    string p = System.IO.Path.Combine(ClipStore.ImageDir(), it.Image ?? "");
                    if (!File.Exists(p))
                    {
                        Balloon("这条图片的原始文件已经不在了（可能被清理过），无法复制。");
                        return false;
                    }
                    using (Image img = Image.FromFile(p)) Clipboard.SetImage(img);
                }
                else ClipboardText.Set(it.Text ?? "");
            }
            catch (Exception ex)
            {
                Log.W("clip set fail: " + ex.Message);
                Balloon("写剪贴板失败：" + ex.Message);
                return false;
            }

            // 用户主动选择了剪贴板条目并成功写入剪贴板：取消上一条片段待执行的自动还原，避免覆盖这次选择
            CancelPendingClipboardRestore();
            suppressClipUntil = DateTime.Now.AddMilliseconds(700);
            if (fromPage && manager != null && manager.Visible) manager.Hide();

            Pump(60);
            bool ok = Win.EnsureForeground(target, 900);
            Pump(200);
            bool ownFocusFailed = false;
            if (ownTarget && clipOwnFocus != IntPtr.Zero)
            {
                // 粘回自己的窗口：把焦点还给打开面板前那个控件，
                // 否则前台虽然是我们，按键却会落到窗体上（或干脆没焦点）。
                if (Win.SetFocusTo(clipOwnFocus))
                {
                    Pump(40);
                    Log.W("clip focus restored to own control");
                }
                else
                {
                    ownFocusFailed = true;
                    Log.W("clip own focus restore fail, control=" + clipOwnFocus);
                }
            }
            if (ok && target != IntPtr.Zero && !Win.FocusInTarget(target))
            {
                // 前台窗口对了不代表键盘焦点在它身上（常见于目标窗口刚激活、还在处理激活消息）
                Log.W("clip focus not in target, retry: focus=" + Win.Describe(Win.FocusWindowOf(target)));
                Win.EnsureForeground(target, 600);
                Pump(160);
            }
            if (ownFocusFailed || !ok || target == IntPtr.Zero || !Win.FocusInTarget(target))
            {
                // 焦点没到位就不按 Ctrl+V：否则粘贴会落进别的窗口
                Log.W("clip paste skipped, focus not in target");
                Balloon("没能切回原来的窗口，内容已放进剪贴板，请手动 Ctrl+V。");
                return true;
            }
            bool sent = Win.SendCtrlV();
            Log.W("clip pasted kind=" + it.Kind + " ok=" + ok + " sent=" + sent + " target=" + Win.Describe(target));
            if (!sent)
                Balloon("按键被系统拦下了，通常是权限级别不一致。内容已放进剪贴板，请手动按 Ctrl+V。");
            return true;
        }

        PopupForm EnsurePopup()
        {
            if (popup == null || popup.IsDisposed)
            {
                popup = new PopupForm();
                popup.Store = Store;
                popup.Chosen += OnChosen;
                popup.Icon = AppIcon;
            }
            return popup;
        }

        public void OnHotkey()
        {
            PopupForm p = EnsurePopup();
            if (p.Visible) { p.Hide(); return; }
            // 1) 优先"真正有键盘焦点"的顶层窗口；2) 焦点在我们自己界面时，退回鼠标下的窗口；3) 再退回 hook 记下的最近外部窗口
            IntPtr target = Win.FocusedTopLevel();
            if (Win.IsOwnWindow(target)) target = Win.WindowUnderCursor();
            if (target == IntPtr.Zero || Win.IsOwnWindow(target)) target = LastExternal;
            if (target == IntPtr.Zero || Win.IsOwnWindow(target)) target = lastTarget;
            if (target != IntPtr.Zero && !Win.IsOwnWindow(target)) lastTarget = target;
            Log.W("hotkey target=" + lastTarget + " own=" + Win.IsOwnWindow(lastTarget));
            p.ShowPopup();
        }

        bool minHintShown;

        public void NotifyMinimized()
        {
            if (minHintShown) return;
            minHintShown = true;
            Balloon("已收到托盘，双击右下角的小图标可重新打开。");
        }

        public void ShowManager()
        {
            Log.D("ShowManager");
            if (exiting || manager == null || manager.IsDisposed) return;
            bool remax = manager.TakeMinimizedFromMax();
            if (manager.WindowState == FormWindowState.Minimized) manager.WindowState = FormWindowState.Normal;
            minHintShown = false;   // 重新打开后，下次最小化再提示一次
            if (!manager.Visible)
            {
                Theme.Restyle(manager);   // 主题可能在窗口隐藏期间被改过
                manager.Show();
            }
            if (remax && manager.WindowState != FormWindowState.Maximized)
                manager.WindowState = FormWindowState.Maximized;
            if (Form.ActiveForm != manager) Win.ForceForeground(manager.Handle);
            Log.D("ShowManager done");
        }

        /// <summary>从管理界面直接插入某条片段（按钮 / 右键菜单）。</summary>
        public void InsertSnippet(Snippet sn)
        {
            if (sn == null) return;
            IntPtr t = Win.GetForegroundWindow();
            if (t == IntPtr.Zero || Win.IsOwnWindow(t)) t = LastExternal;
            if (t != IntPtr.Zero && !Win.IsOwnWindow(t)) lastTarget = t;
            OnChosen(null, sn);
        }

        void OnChosen(object sender, Snippet sn)
        {
            // OnChosen 里面有 Pump(80)/DoEvents，期间消息泵可能再次派发 WM_HOTKEY；
            // 重入会把同一条内容插两次（用户反馈过“按一次出两次”）。这里做一道闸。
            if (inserting)
            {
                Log.D("chosen ignored (inserting)");
                return;
            }
            inserting = true;
            try { OnChosenCore(sender, sn); }
            finally { inserting = false; }
        }

        void OnChosenCore(object sender, Snippet sn)
        {
            if (sn == null) return;
            IntPtr target = lastTarget;
            Log.W("chosen title=" + sn.Title + " target=" + target + " fg=" + Win.GetForegroundWindow());
            int caret;
            bool canceled;
            string text = Placeholders.Expand(sn.Content, Prompt, out caret, out canceled);
            if (canceled)
            {
                Log.W("chosen canceled at input prompt");
                return;
            }
            // 只复制模式不需要切回目标窗口，也不该做粘贴后的截图自检
            if (sn.ClipAction == 2)
            {
                // 剪贴板被占用导致三次写入都失败时，内容并没有交给用户，不能计成功次数和成就
                if (CopyOnly(text))
                {
                    if (Achievements.I != null) Achievements.I.Bump("lib", sn.Id + "|" + sn.Content);
                    sn.UseCount++;
                    Store.Save();
                }
                return;
            }
            // 先把"弹窗隐藏"产生的激活消息处理干净，否则抢焦点会被系统拒绝
            Pump(80);
            bool ok = false;
            if (target != IntPtr.Zero && Win.IsWindow(target))
                ok = Win.EnsureForeground(target, 900);
            // 抢到前台后再等一会儿：目标窗口处理 WM_SETFOCUS / 激活消息需要时间，
            // 立刻按键会被它丢弃（IDE、浏览器尤其明显）
            Pump(220);
            // 前台窗口正确 ≠ 键盘焦点在它身上：焦点可能还留在我们已隐藏的弹窗里，
            // 那样 Ctrl+V 会被我们自己的控件吃掉（表现为"日志成功但没插入"）
            if (ok && target != IntPtr.Zero && !Win.FocusInTarget(target))
            {
                Log.W("focus not in target, retry: focus=" + Win.Describe(Win.FocusWindowOf(target)));
                Win.EnsureForeground(target, 600);
                Pump(180);
            }
            // 重试后仍可能没拿到焦点（目标窗口卡住/被别的窗口抢走）。这时绝不能继续注入按键：
            // 按键会落进当前恰好持有焦点的窗口，等于把片段内容粘到无关程序里。
            bool focusOk = !ok || target == IntPtr.Zero || Win.FocusInTarget(target);
            Log.W("foreground ok=" + ok + " fg=" + Win.GetForegroundWindow() + " target=" + Win.Describe(target)
                + " focusIn=" + (target == IntPtr.Zero ? "-" : Win.FocusInTarget(target).ToString()));
            if (!ok || !focusOk)
            {
                // 没抢回原窗口：只写剪贴板，绝不把按键注入到"当前恰好持有焦点"的窗口里去
                bool copied = false;
                DateTime prevSuppress = SuppressClipboardWatch();
                try { ClipboardText.Set(text); copied = true; }
                catch (Exception ex) { Log.W("copy fallback failed: " + ex.Message); }
                // 写入失败时剪贴板没有变化，别让残留的 700ms 抑制吞掉用户随后真实复制
                if (!copied) RestoreClipboardWatchSuppression(prevSuppress);
                if (copied) CancelPendingClipboardRestore();
                Balloon(copied ? "没能切回原来的窗口，内容已放进剪贴板，请手动 Ctrl+V。"
                               : "没能切回原来的窗口，剪贴板也被占用，请手动复制。");
                if (copied)
                {
                    if (Achievements.I != null) Achievements.I.Bump("lib", sn.Id + "|" + sn.Content);
                    sn.UseCount++;
                    Store.Save();
                }
                return;
            }
            // 自检：粘贴前后各截一张目标窗口的图，像素几乎没有变化就说明内容根本没进去
            System.Drawing.Bitmap before = null;
            System.Drawing.Rectangle wr = System.Drawing.Rectangle.Empty;
            if (ok && target != IntPtr.Zero && sn.PasteMode == 0)
            {
                wr = Win.WindowRect(target);
                if (wr.Width > 0) before = Win.GrabRect(wr);
            }
            int clipAction = sn.ClipAction;
            PasteText(text, sn.PasteMode, caret, clipAction, sn.EnterAfter);
            bool verified = true;
            if (before != null)
            {
                Pump(260);
                System.Drawing.Bitmap after = Win.GrabRect(wr);
                int diff = Win.DiffPixels(before, after);
                if (diff >= 0)
                {
                    verified = diff > 12;
                    Log.W("verify diff=" + diff + " changed=" + verified);
                }
                if (after != null) after.Dispose();
                before.Dispose();
                if (!verified)
                {
                    // 截图自检只是“辅助判断”，很多窗口（终端、全屏游戏、硬件加速界面）抓不到变化，
                    // 但 Ctrl+V 其实已经成功。以前这里会再逐字键入一遍，等于插入两次，务必不要再补。
                    Log.W("verify: no visible change (keep as is, do not retype)");
                }
            }
            Log.W("pasted len=" + text.Length + " mode=" + sn.PasteMode + " caret=" + caret + " ok=" + ok + " verified=" + verified);
            if (Achievements.I != null) Achievements.I.Bump("lib", sn.Id + "|" + sn.Content);
            sn.UseCount++;
            Store.Save();
        }

        /// <summary>在 ms 毫秒内持续抽消息泵，让激活/焦点相关消息及时处理。</summary>
        static void Pump(int ms)
        {
            int waited = 0;
            while (waited < ms)
            {
                Application.DoEvents();
                Thread.Sleep(15);
                waited += 15;
            }
        }

        string Prompt(string message)
        {
            using (PromptDialog d = new PromptDialog(message, ""))
            {
                d.TopMost = true;
                d.ShowInTaskbar = false;
                if (AppIcon != null) d.Icon = AppIcon;
                if (d.ShowDialog(manager.Visible ? (IWin32Window)manager : null) == DialogResult.OK)
                    return d.Value;
            }
            return null;   // 取消：调用方必须区分“取消”和“输入了空内容”
        }

        /// <param name="clipAction">0=插入后还原剪贴板 1=保留 2=只复制不插入</param>
        void PasteText(string text, int mode, int caret, int clipAction, bool enterAfter)
        {
            bool keepClipboard = clipAction == 1;
            bool wantRestore = Store.RestoreClipboard && !keepClipboard;
            if (clipAction == 2) { CopyOnly(text); return; }
            if (mode == 1)
            {
                Win.SendText(text);
            }
            else
            {
                if (wantRestore)
                {
                    // 连续插入时剪贴板里是我们上一次写入的文本：沿用最初的原始快照，
                    // 否则会把上一条片段当成“用户复制的内容”，2.5 秒后再写回剪贴板。
                    // 用剪贴板序列号判断，避免用户/面板又复制了相同文本时被误判。
                    bool ours = false;
                    if (lastPastedText != null)
                    {
                        uint curSeq = Win.ClipboardSequence();
                        if (lastPastedSeq != 0 && curSeq != 0) ours = curSeq == lastPastedSeq;
                        else
                        {
                            try { ours = Clipboard.ContainsText() && Clipboard.GetText() == lastPastedText; }
                            catch { }
                        }
                    }
                    if (!ours)
                    {
                        CancelClipRestoreTimer();
                        SnapshotClipboard();
                    }
                }
                bool ok = false;
                // 这是我们自己写剪贴板：通知监听跳过，别把插入的片段文本记进剪贴板历史
                DateTime prevSuppress = SuppressClipboardWatch();
                string clipErr = "";
                for (int attempt = 0; attempt < 3 && !ok; attempt++)
                {
                    try { ClipboardText.Set(text); ok = true; }
                    catch (Exception ex) { clipErr = ex.Message; Thread.Sleep(60); Application.DoEvents(); }
                }
                Log.W("clipboard set=" + ok + (clipErr.Length > 0 ? " err=" + clipErr : ""));
                if (!ok)
                {
                    // 三次都没写进剪贴板：还原原来的抑制截止时间，避免改用逐字输入后
                    // 700ms 内用户自己复制的内容被监听忽略
                    RestoreClipboardWatchSuppression(prevSuppress);
                    Log.W("clipboard unavailable, typing instead");
                    Win.SendText(text);
                }
                else
                {
                    if (!wantRestore)
                    {
                        // 保留剪贴板或关闭了还原：现在新文本已经写进剪贴板，
                        // 取消上一条还没到点的还原，免得它稍后把新文本覆盖回去。
                        CancelPendingClipboardRestore();
                    }
                    uint writtenSeq = Win.ClipboardSequence();
                    bool sent = Win.SendCtrlV();
                    Log.W("ctrl+v sent=" + sent + " err=" + Win.LastInputError + " fg=" + Win.GetForegroundWindow());
                    if (!sent)
                    {
                        Win.SendText(text);
                        // 已经提示用户手动 Ctrl+V：剪贴板里必须保留这条文本，
                        // 不能按 2.5 秒自动还原把剪贴板覆盖回旧内容，否则用户看到提示时已经粘出旧内容了
                        CancelPendingClipboardRestore();
                        Balloon("按键被系统拦下了，通常是权限级别不一致。内容已放进剪贴板，请手动按 Ctrl+V。");
                    }
                    if (sent && wantRestore && ScheduleClipRestore(text, writtenSeq))
                    {
                        lastPastedText = text;
                        lastPastedSeq = writtenSeq;
                    }
                    else
                    {
                        // 没安排还原定时器（保留剪贴板、剪贴板原本为空或关闭还原）时不能留下状态，
                        // 否则下次粘贴可能被误判成“还是我们自己的文本”而跳过剪贴板快照。
                        lastPastedText = null;
                        lastPastedSeq = 0;
                        if (wantRestore) ClearClipSnapshot();
                    }
                }
            }
            // 光标定位必须在回车之前：先按回车换行再 SendLeft 回退，光标会从新行退到上一行末尾，
            // {cursor} 在多行片段里会停错位置
            if (caret >= 0)
            {
                int upto = caret <= 0 ? 0 : Math.Min(caret, text.Length);
                int typed = CountTypedKeys(text, upto);   // SendText 会跳过 \r 和 ESC，长度也要按实际按键数算
                int n = CountTypedKeys(text, text.Length) - typed;
                if (n > 0) { Thread.Sleep(160); Win.SendLeft(n); }
            }
            if (Store.AutoEnter || enterAfter)
            {
                Thread.Sleep(80);
                Win.SendEnter();
            }
        }

        /// <summary>Win.SendText 对这些字符产生 0/1 个按键的计数：\r 与 ESC 跳过，其余每个字符一个按键（\n/\t 也各算一个）。</summary>
        static int CountTypedKeys(string text, int length)
        {
            int n = 0;
            for (int i = 0; i < length; i++)
            {
                char c = text[i];
                if (c == '\r' || c == '\u001b') continue;
                n++;
            }
            return n;
        }

        /// <summary>仅复制到剪贴板（不切焦点、不触发粘贴）；沿用 3 次重试，且不抑制剪贴板监听。成功返回 true。</summary>
        bool CopyOnly(string text)
        {
            string err = "";
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    ClipboardText.Set(text);
                    // 成功写入后再取消上一条待还原，避免把刚复制的文本又写回旧剪贴板；
                    // 三次都失败时剪贴板没变，上一条待还原不应被误取消。
                    CancelPendingClipboardRestore();
                    Log.W("copied only, len=" + text.Length);
                    Balloon("已复制到剪贴板。");
                    return true;
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                    if (i < 2) { Thread.Sleep(60); Application.DoEvents(); }
                }
            }
            Log.W("copy failed: " + err);
            Balloon("复制失败：剪贴板被其他程序占用。");
            return false;
        }

        /// <summary>插入前存一份剪贴板快照：文本优先，其次文件列表，最后图片；其它格式不处理。</summary>
        void SnapshotClipboard()
        {
            ClearClipSnapshot();
            try
            {
                if (Clipboard.ContainsText())
                {
                    savedClip = Clipboard.GetText();
                    hadClip = true;
                    return;
                }
                if (Clipboard.ContainsFileDropList())
                {
                    StringCollection sc = Clipboard.GetFileDropList();
                    if (sc != null && sc.Count > 0)
                    {
                        savedClipFiles = new StringCollection();
                        for (int i = 0; i < sc.Count; i++) savedClipFiles.Add(sc[i]);
                        hadClip = true;
                        return;
                    }
                }
                if (Clipboard.ContainsImage())
                {
                    Image img = Clipboard.GetImage();
                    if (img != null)
                    {
                        using (img)
                        {
                            // 拷一份独立位图，之后剪贴板被改写也不影响这份快照
                            savedClipImage = new Bitmap(img);
                        }
                        hadClip = true;
                    }
                }
            }
            catch { }
        }

        void ClearClipSnapshot()
        {
            savedClip = null;
            savedClipFiles = null;
            if (savedClipImage != null)
            {
                try { savedClipImage.Dispose(); } catch { }
                savedClipImage = null;
            }
            hadClip = false;
        }

        void RestoreClipSnapshot()
        {
            // 还原旧剪贴板也是我们自己写剪贴板：不抑制的话会再触发一次剪贴板监听，
            // 把几天前那条旧内容重新记进历史并顶到第一条
            DateTime prevSuppress = SuppressClipboardWatch();
            try
            {
                if (savedClip != null) { ClipboardText.Set(savedClip); return; }
                if (savedClipFiles != null && savedClipFiles.Count > 0) { Clipboard.SetFileDropList(savedClipFiles); return; }
                if (savedClipImage != null) Clipboard.SetImage(savedClipImage);
            }
            catch
            {
                // 还原失败（剪贴板被占用等）时剪贴板没被我们改写，恢复原抑制状态，
                // 避免定时器路径抛异常后 700ms 内的真实复制被忽略
                RestoreClipboardWatchSuppression(prevSuppress);
                throw;
            }
        }

        /// <summary>界面里复制生成的内容（JSON、SM4 结果、网址链接）统一走这里：
        /// 写剪贴板时抑制监听，避免被自己重新记入剪贴板历史/刷新时间，并取消尚未触发的剪贴板自动还原。</summary>
        public static bool CopyGeneratedText(string text, out string error)
        {
            error = null;
            DateTime prev = DateTime.MinValue;
            App app = Instance;
            if (app != null) prev = app.SuppressClipboardWatch();
            try { ClipboardText.Set(text ?? ""); }
            catch (Exception ex)
            {
                error = ex.Message;
                if (app != null) app.RestoreClipboardWatchSuppression(prev);
                Log.W("copy generated text fail: " + ex.Message);
                return false;
            }
            if (app != null) app.CancelPendingClipboardRestore();
            return true;
        }

        /// <summary>界面自己把已有内容写入剪贴板前调用：让剪贴板监听忽略这次自身写入，避免把同一条再次置顶/刷新时间。
        /// 返回调用前的抑制截止时间，写入失败时交给 RestoreClipboardWatchSuppression 还原，避免误吞用户紧接着的复制。</summary>
        public DateTime SuppressClipboardWatch()
        {
            DateTime prev = suppressClipUntil;
            suppressClipUntil = DateTime.Now.AddMilliseconds(700);
            return prev;
        }

        /// <summary>写剪贴板失败时恢复调用前的监听抑制状态，避免残留的 700ms 抑制窗口吞掉用户随后的一次真实复制。</summary>
        public void RestoreClipboardWatchSuppression(DateTime prev)
        {
            suppressClipUntil = prev;
        }

        /// <summary>外部复制/选择剪贴板条目时调用：放弃上一条片段还没到点的自动还原，避免覆盖用户刚复制的内容。</summary>
        public void CancelPendingClipboardRestore()
        {
            CancelClipRestoreTimer();
            ClearClipSnapshot();
            lastPastedText = null;
            lastPastedSeq = 0;
        }

        void CancelClipRestoreTimer()
        {
            if (clipTimer == null) return;
            try { clipTimer.Stop(); } catch { }
            try { clipTimer.Dispose(); } catch { }
            clipTimer = null;
        }

        bool ScheduleClipRestore(string ours, uint oursSeq)
        {
            if (!Store.RestoreClipboard || !hadClip) return false;
            CancelClipRestoreTimer();
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 2500;
            timer.Tick += delegate
            {
                timer.Stop();
                if (clipTimer == timer) clipTimer = null;
                try
                {
                    bool same = false;
                    uint curSeq = Win.ClipboardSequence();
                    if (oursSeq != 0 && curSeq != 0) same = curSeq == oursSeq;
                    else same = Clipboard.ContainsText() && Clipboard.GetText() == ours;
                    if (same) RestoreClipSnapshot();
                }
                catch { }
                lastPastedText = null;
                lastPastedSeq = 0;
                ClearClipSnapshot();
                try { timer.Dispose(); } catch { }
            };
            clipTimer = timer;
            timer.Start();
            return true;
        }

        static Form TopOwnerForm(IWin32Window owner)
        {
            Form f = owner as Form;
            if (f != null) return f;
            Control c = owner as Control;
            return c != null ? c.FindForm() : null;
        }

        /// <summary>模态窗打开前临时取消置顶窗体；返回是否真的取消过，用于关闭后恢复。支持任意置顶窗体（主窗、固定剪贴板窗等）。</summary>
        public static bool UnpinForModal(IWin32Window owner)
        {
            Form f = TopOwnerForm(owner);
            if (f == null || !f.TopMost) return false;
            f.TopMost = false;
            return true;
        }

        public static void RepinAfterModal(IWin32Window owner, bool wasTopMost)
        {
            if (!wasTopMost) return;
            Form f = TopOwnerForm(owner);
            if (f != null && !f.IsDisposed) f.TopMost = true;
        }

        /// <summary>安全地显示模态窗口：置顶的父窗体先把置顶让开，否则会把模态子窗压在下面，看起来像卡死。</summary>
        public static DialogResult ShowModalSafe(Form d, IWin32Window owner)
        {
            if (d == null) return DialogResult.Cancel;
            Form top = TopOwnerForm(owner);
            IWin32Window target = top != null ? (IWin32Window)top : owner;
            bool repin = UnpinForModal(target);
            try { return d.ShowDialog(target); }
            finally { RepinAfterModal(target, repin); }
        }

        /// <summary>安全地显示非模态弹层：置顶父窗体下方的下拉/历史弹层也要一起置顶，否则会被父窗体盖住。</summary>
        public static void ShowPopupSafe(Form d, IWin32Window owner)
        {
            if (d == null) return;
            Form top = TopOwnerForm(owner);
            if (top != null && top.TopMost) d.TopMost = true;
            if (top != null) d.Show(top);
            else if (owner != null) d.Show(owner);
            else d.Show();
        }

        /// <summary>设置页导入完整备份后，刷新主界面显示的文本快贴和网址快贴。</summary>
        public void ReloadAfterDataRestore()
        {
            try
            {
                if (manager != null && !manager.IsDisposed) manager.ReloadAfterDataImport();
            }
            catch (Exception ex) { Log.W("reload after backup failed: " + ex.Message); }
            // 备份里的片段可能新增/移除/改掉了专属热键；不重新注册的话新热键要重启才生效，
            // 被移除片段留下的旧热键映射也还在，按下去会指向已经不存在的片段。
            try { ApplySnippetHotkeys(); }
            catch (Exception ex) { Log.W("reload snippet hotkeys after backup failed: " + ex.Message); }
        }

        public static void ShowSettings(IWin32Window owner)
        {
            if (Instance == null) return;
            bool repin = UnpinForModal(owner);
            try
            {
                using (SettingsForm f = new SettingsForm())
                {
                    f.Store = Instance.Store;
                    f.Icon = AppIcon;
                    f.ShowDialog(owner);
                }
            }
            finally { RepinAfterModal(owner, repin); }
        }

        /// <summary>写自启动项；成功 true，异常/无权限 false（调用方据此提示，不要静默当成功）。</summary>
        public static bool SetAutoStart(bool on)
        {
            try
            {
                string key = @"Software\Microsoft\Windows\CurrentVersion\Run";
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, true))
                {
                    if (k == null) return false;
                    if (on) k.SetValue("QuickSnip", "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue("QuickSnip", false);
                }
                return true;
            }
            catch { return false; }
        }
        public void Balloon(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            try
            {
                // 所有应用提示统一使用右下角自绘气泡，不依赖 Windows 通知开关、
                // 远程桌面会话或托盘图标状态，避免系统静默吞掉提示。
                NotifyBubble.Show(msg);
                Log.W("balloon custom msg=" + msg);
            }
            catch (Exception ex) { Log.W("balloon failed: " + ex.Message); }
        }

        /// <summary>外部（Program.Main）用它判断构造期间是否已经决定退出，不要再进消息循环。</summary>
        public bool QuitRequested { get { return exiting; } }

        /// <summary>退出前的收尾：落盘、拆热键、卸托盘、关主窗。可重复调用。</summary>
        void CleanupForQuit()
        {
            if (cleanupDone) return;
            cleanupDone = true;
            if (stallTimer != null) { try { stallTimer.Dispose(); } catch { } stallTimer = null; }
            // 先落盘，再拆热键：各页的防抖保存还没跑的话，退出就丢了
            try { if (manager != null && !manager.IsDisposed) manager.FlushBeforeExit(); } catch { }
            try { Store.Save(); } catch { }
            try
            {
                AutoBackupResult ab = AutoBackupService.RunIfDue(Store, Version, true, DateTime.Now);
                if (ab.Ran) Log.W("exit auto backup ok=" + ab.Ok + " pruned=" + ab.Pruned + (ab.Ok ? "" : " err=" + ab.Error));
            }
            catch (Exception exb) { Log.W("exit auto backup failed: " + exb.Message); }
            for (int id = 1; id <= 6; id++) { try { Win.UnregisterHotKey(hk.Handle, id); } catch { } }
            for (int i = 0; i < snippetHotkeyIds.Count; i++) { try { Win.UnregisterHotKey(hk.Handle, snippetHotkeyIds[i]); } catch { } }
            try { Win.RemoveClipboardFormatListener(hk.Handle); } catch { }
            try { if (fgHook != IntPtr.Zero) Win.UnhookWinEvent(fgHook); } catch { }
            if (tray != null) { tray.Remove(); tray.Dispose(); tray = null; }
            try { manager.Exiting = true; } catch { }
            try { if (manager != null && !manager.IsDisposed) manager.Close(); } catch { }
            try { Program.ReleaseInstanceMutex(); } catch { }
        }

        /// <summary>正常退出（托盘菜单 / 提权重启）：收拾干净后结束消息循环。</summary>
        void Exit()
        {
            if (exiting) return;
            Log.W("quit: tray menu");
            exiting = true;
            CleanupForQuit();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tray != null) { tray.Dispose(); tray = null; }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        internal static Mutex InstanceMutex;

        /// <summary>提权重启时保留原启动参数，并附带等待旧实例释放互斥锁的标记。</summary>
        internal static string BuildElevatedArgs(string[] commandLine)
        {
            StringBuilder args = new StringBuilder("--elevated-relaunch");
            if (commandLine == null) return args.ToString();
            for (int i = 1; i < commandLine.Length; i++)
            {
                string a = commandLine[i] ?? "";
                if (a == "--elevated-relaunch" || a == "--noelevate") continue;
                if (a.IndexOf(' ') >= 0 || a.IndexOf('\t') >= 0)
                    args.Append(" \"").Append(a.Replace("\"", "")).Append("\"");
                else
                    args.Append(" ").Append(a);
            }
            return args.ToString();
        }

        internal static void ReleaseInstanceMutex()
        {
            Mutex m = InstanceMutex;
            InstanceMutex = null;
            if (m == null) return;
            try { m.ReleaseMutex(); } catch { }
            try { m.Dispose(); } catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            CrashLog.Install();   // 先挂原生崩溃取证，再碰任何 GDI/窗口代码
            App.ShowManagerMsg = Win.RegisterWindowMessage("QuickSnip_ShowManager_7C31");
            App.TaskbarCreatedMsg = Win.RegisterWindowMessage("TaskbarCreated");
            string startupMode = "";
            bool wantAbout = false, wantHelp = false, elevatedRestart = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a == "--tray") startupMode = "tray";
                else if (a == "--manager") startupMode = "manager";
                else if (a == "--popup") startupMode = "popup";
                else if (a == "--settings") startupMode = "settings";
                else if (a == "--about") wantAbout = true;
                else if (a == "--help") wantHelp = true;
                else if (a == "--elevated-relaunch") elevatedRestart = true;
            }
            // 帮助和关于是独立小窗，不应受“已有实例在运行”影响，必须在单实例检查之前处理
            if (wantAbout || wantHelp)
            {
                Win.EnableDpi();
                Theme.S = Win.DetectScale();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (wantAbout) InfoForm.ShowAbout(null);
                else InfoForm.ShowHelp(null);
                return;
            }
            bool created = false;
            string inst = Environment.GetEnvironmentVariable("QS_INSTANCE");
            string mutexName = "QuickSnip_SingleInstance_7C31" + (inst == null ? "" : inst);
            int maxWait = elevatedRestart ? 10000 : 0;
            int waited = 0;
            Mutex m = null;
            while (true)
            {
                m = new Mutex(true, mutexName, out created);
                if (created) break;
                try { m.Dispose(); } catch { }
                m = null;
                if (waited >= maxWait) break;
                Thread.Sleep(100);
                waited += 100;
            }
            if (!created)
            {
                Win.PostMessage(Win.HWND_BROADCAST, App.ShowManagerMsg, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            InstanceMutex = m;
            App.StartupTick = Environment.TickCount;
            Log.W("---- process start ----");
            AppDomain.CurrentDomain.UnhandledException += delegate (object s2, UnhandledExceptionEventArgs e2) { Log.W("UNHANDLED " + e2.ExceptionObject); };
            Win.EnableDpi();
            Theme.S = Win.DetectScale();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate (object s3, System.Threading.ThreadExceptionEventArgs e3)
            {
                Log.W("THREAD EX " + e3.Exception);
                try
                {
                    ConfirmForm.Tell(null, "快贴", "刚才那步操作出错了，但程序还在运行，可以继续用。\r\n\r\n" + e3.Exception.Message);
                }
                catch { }
            };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            try
            {
                App.StartupMode = startupMode;
                App startup = new App();
                if (!startup.QuitRequested) Application.Run(startup);
            }
            catch (Exception ex)
            {
                Log.W("FATAL " + ex.ToString());
                ConfirmForm.Tell(null, "QuickSnip 出错了", ex.ToString());
            }
            finally
            {
                GC.KeepAlive(m);
            }
        }
    }
}








