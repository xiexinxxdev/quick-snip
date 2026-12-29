using System;
using System.Collections.Generic;
using System.Windows.Forms;
using QuickSnip;

/// <summary>
/// 关键界面回归（可选，-IncludeUi 时运行）：只创建离屏窗体检查控件，不显示窗口、不碰剪贴板/注册表/全局热键。
/// </summary>
static class UiCheck
{
    static int fail;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) fail++;
    }

    static void Collect(Control root, List<Control> all)
    {
        foreach (Control c in root.Controls)
        {
            all.Add(c);
            Collect(c, all);
        }
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        SettingsForm f = new SettingsForm();
        try
        {
            Store st = new Store();
            st.DataPath = Store.ResolveDataPath();
            f.Store = st;
            List<Control> all = new List<Control>();
            Collect(f, all);
            bool hasExportBackup = false;
            bool hasImportBackup = false;
            bool hasOldSingleBackup = false;
            bool hasOldAchButtons = false;
            for (int i = 0; i < all.Count; i++)
            {
                string t = all[i].Text ?? "";
                if (t == "导出完整备份") hasExportBackup = true;
                if (t == "导入完整备份") hasImportBackup = true;
                if (t == "备份一份") hasOldSingleBackup = true;
                if (t == "导出成就" || t == "导入成就") hasOldAchButtons = true;
            }
            Check(hasExportBackup, "settings data page has unified export button");
            Check(hasImportBackup, "settings data page has unified import button");
            Check(!hasOldSingleBackup, "settings data page removed old single-file backup button");
            Check(!hasOldAchButtons, "settings data page removed separate achievement buttons");

            bool hasCleanup = false, hasOpenLog = false, hasDiag = false, hasAutoBackup = false, hasExcludeBox = false, hasExcludeHint = false;
            for (int i = 0; i < all.Count; i++)
            {
                string t = all[i].Text ?? "";
                if (t == "清理旧备份与残留") hasCleanup = true;
                if (t == "打开日志") hasOpenLog = true;
                if (t == "导出诊断信息") hasDiag = true;
                PickBox pb = all[i] as PickBox;
                if (pb != null)
                {
                    for (int k = 0; k < pb.Items.Count; k++)
                        if ((pb.Items[k] ?? "") == "每次退出") hasAutoBackup = true;
                }
                InputBox ib = all[i] as InputBox;
                if (ib != null && (ib.Placeholder ?? "").Contains("工商银行")) hasExcludeBox = true;
                if (t.Contains("密码管理器") && t.Contains("默认已排除")) hasExcludeHint = true;
            }
            Check(hasCleanup, "settings data page has cleanup button");
            Check(hasOpenLog && hasDiag, "settings data page has open log and diagnostics buttons");
            Check(hasAutoBackup, "settings data page has auto backup options");
            Check(hasExcludeBox && hasExcludeHint, "settings general page has clipboard exclude rules input and hint");

            int hkStatusCount = 0, hkRecCount = 0;
            bool hkRecHiddenByDefault = true;
            bool hkHintFound = false;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Name == "hkStatus") hkStatusCount++;
                if (all[i].Name == "hkRecommend")
                {
                    hkRecCount++;
                    if (all[i].Visible) hkRecHiddenByDefault = false;
                }
                if ((all[i].Text ?? "").Contains("推荐键")) hkHintFound = true;
            }
            Check(hkStatusCount == 5, "settings hotkey page has five status rows");
            Check(hkRecCount == 5 && hkRecHiddenByDefault, "settings hotkey page has hidden recommendation buttons");
            Check(hkHintFound, "settings hotkey page explains status and recommended keys");
        }
        finally
        {
            try { f.Dispose(); } catch { }
        }

        InfoForm help = new InfoForm("帮助", "从零开始用起来",
            new string[] { InfoForm.HelpLib, InfoForm.HelpClip, InfoForm.HelpSites, InfoForm.HelpJson, InfoForm.HelpSm4, InfoForm.HelpBackup },
            false, "备份与恢复", "arrows-down-up");
        try
        {
            List<Control> all = new List<Control>();
            Collect(help, all);
            bool hasBackupTab = false;
            for (int i = 0; i < all.Count; i++)
                if ((all[i].Text ?? "") == "备份与恢复") hasBackupTab = true;
            Check(hasBackupTab, "help window has backup and restore tab");
            Check(Icons.Has("arrows-down-up"), "help backup tab icon is registered");
            Check(InfoForm.HelpBackup != null && InfoForm.HelpBackup.Contains("导出完整备份") && InfoForm.HelpBackup.Contains("不备份") && InfoForm.HelpBackup.Contains("包含对应的图标"),
                "help backup text explains export entry, icons and exclusions");
            Check(InfoForm.HelpLib != null && InfoForm.HelpLib.Contains("备份与恢复") && !InfoForm.HelpLib.Contains("底栏五个图标"),
                "help text page updated bottom bar and backup guidance");
        }
        finally
        {
            try { help.Dispose(); } catch { }
        }

        InfoForm about = new InfoForm("关于软件", "测试", new string[] { "", "", "", "", "", "" }, true);
        try
        {
            List<Control> all = new List<Control>();
            Collect(about, all);
            bool hasAchTab = false;
            for (int i = 0; i < all.Count; i++)
                if ((all[i].Text ?? "") == "成就") hasAchTab = true;
            Check(hasAchTab, "about window sixth tab remains achievement");
        }
        finally
        {
            try { about.Dispose(); } catch { }
        }

        using (GlobalSearchForm gs = new GlobalSearchForm(new Store()))
        {
            List<Control> gsAll = new List<Control>();
            Collect(gs, gsAll);
            bool hasInput = false, hasList = false, hasCtrlKHint = false;
            for (int i = 0; i < gsAll.Count; i++)
            {
                if (gsAll[i] is InputBox) hasInput = true;
                if (gsAll[i] is GlobalResultList) hasList = true;
                if ((gsAll[i].Text ?? "").IndexOf("Ctrl+K 全局搜索", StringComparison.Ordinal) >= 0) hasCtrlKHint = true;
            }
            Check(hasInput && hasList, "global search form has input and result list");
            Check(hasCtrlKHint, "global search form shows Ctrl+K hint");
        }

        if (fail > 0)
        {
            Console.WriteLine("UI FAILED (" + fail + ")");
            return 1;
        }
        Console.WriteLine("UI OK");
        return 0;
    }
}