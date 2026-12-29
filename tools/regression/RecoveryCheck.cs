using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using QuickSnip;

static class RecoveryCheck
{
    static int fail;
    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) fail++;
    }
    static void Write(string p, string text) { File.WriteAllText(p, text, new UTF8Encoding(false)); }

    static void Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "recover";
        string dataPath = Store.ResolveDataPath();
        string dir = Path.GetDirectoryName(dataPath);
        Directory.CreateDirectory(dir);
        if (mode == "recover")
        {
            // ---- main store: recovery from .bak1
            Store s = new Store();
            s.DataPath = dataPath;
            s.Snippets.Add(new Snippet { Id = "a1", Title = "备份里的片段", Content = "hello", Group = "", Enabled = true });
            Check(s.Save(), "main initial save");
            string goodJson = s.ToJson();
            s.Hotkey = "Ctrl+Alt+Z";
            Check(s.Save(), "main second save creates backup");
            Check(File.Exists(dataPath + ".bak1"), "main .bak1 exists");
            Write(dataPath, "{ this is broken json");
            Store rec = Store.Load();
            Check(rec.SaveLocked == false, "main recovered is not save-locked");
            Check(rec.RecoveryNotice != null && rec.RecoveryNotice.Contains(".bak1"), "main recovery notice names .bak1: " + rec.RecoveryNotice);
            Check(rec.Snippets.Count == 1 && rec.Snippets[0].Title == "备份里的片段", "main recovered snippet data");
            Check(File.ReadAllText(dataPath).TrimStart().StartsWith("{"), "main primary rewritten valid json");
            string[] broken = Directory.GetFiles(dir, "QuickSnip.data.json.broken-*");
            Check(broken.Length >= 1, "main broken source kept");

            // ---- sites store: recovery from .bak1
            SitesStore ss = new SitesStore();
            ss.EnsureDefaults(true);
            SitesStore.I = ss;
            ss.Sites.Add(new SiteItem { Id = "s1", Title = "备份站点", Url = "https://example.com/", CategoryId = "fav", SubCategoryId = "" });
            Check(ss.Save(), "sites initial save");
            ss.Sites[0].Title = "新标题";
            Check(ss.Save(), "sites second save creates backup");
            Check(File.Exists(SitesStore.DataPath() + ".bak1"), "sites .bak1 exists");
            Write(SitesStore.DataPath(), "not json at all");
            SitesStore srec = SitesStore.LoadStore();
            Check(srec.SaveLocked == false, "sites recovered is not save-locked");
            Check(srec.RecoveryNotice != null && srec.RecoveryNotice.Contains(".bak1"), "sites recovery notice names .bak1: " + srec.RecoveryNotice);
            Check(srec.Sites.Count == 1 && srec.Sites[0].Title == "备份站点", "sites recovered backup data");
            Check(File.ReadAllText(SitesStore.DataPath()).TrimStart().StartsWith("{"), "sites primary rewritten valid json");

            // ---- SaveLocked guard (manual set simulates locked session)
            srec.SaveLocked = true;
            string before = File.ReadAllText(SitesStore.DataPath());
            Check(srec.Save() == false, "sites save blocked when locked");
            Check(File.ReadAllText(SitesStore.DataPath()) == before, "sites locked save leaves file untouched");
        }
        else if (mode == "nobackup")
        {
            SitesStore ss = new SitesStore();
            ss.EnsureDefaults(true);
            ss.Sites.Add(new SiteItem { Id = "s1", Title = "原数据", Url = "https://example.com/", CategoryId = "fav", SubCategoryId = "" });
            Check(ss.Save(), "sites initial save");
            string originalGood = File.ReadAllText(SitesStore.DataPath());
            Write(SitesStore.DataPath(), "broken-without-backup");
            SitesStore.I = new SitesStore();
            SitesStore broken = SitesStore.LoadStore();
            Check(broken.SaveLocked == true, "sites no-backup is save-locked");
            Check(broken.Save() == false, "sites no-backup Save refuses");
            Check(File.ReadAllText(SitesStore.DataPath()) == "broken-without-backup", "sites original broken file not overwritten");
            string[] brokenFiles = Directory.GetFiles(dir, "QuickSnip.sites.json.broken-*");
            Check(brokenFiles.Length >= 1, "sites broken copy kept");
        }
        else if (mode == "search")
        {
            Store s = new Store();
            s.DataPath = dataPath;
            for (int i = 0; i < 20000; i++)
            {
                s.Snippets.Add(new Snippet {
                    Id = "id" + i,
                    Title = "片段 " + i + (i % 7 == 0 ? " alpha" : ""),
                    Keywords = (i % 5 == 0 ? "mail" : "x") + "," + (i % 11 == 0 ? "work" : "y"),
                    Content = "content hello world " + i + (i % 3 == 0 ? " beta" : ""),
                    Group = "", Enabled = true
                });
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var hits = s.Search("alpha mail");
            sw.Stop();
            Check(hits.Count > 0, "search alpha mail returns hits: " + hits.Count);
            bool allOnce = true;
            foreach (var h in hits)
            {
                if (!h.Title.ToLowerInvariant().Contains("alpha") && !h.Keywords.ToLowerInvariant().Contains("alpha") && !h.Content.ToLowerInvariant().Contains("alpha")) allOnce = false;
                if (!h.Title.ToLowerInvariant().Contains("mail") && !h.Keywords.ToLowerInvariant().Contains("mail") && !h.Content.ToLowerInvariant().Contains("mail")) allOnce = false;
            }
            Check(allOnce, "all search hits contain every term");
            Console.WriteLine("search 20000 items ms=" + sw.ElapsedMilliseconds + " hits=" + hits.Count);
            Check(sw.ElapsedMilliseconds < 2000, "search performance under 2s for 20k");
        }
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
