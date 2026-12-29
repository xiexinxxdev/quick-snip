using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using QuickSnip;

static class PerfCheck
{
    static int fail;
    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) fail++;
    }
    static string MakeJsonDoc(int targetBytes)
    {
        StringBuilder sb = new StringBuilder(targetBytes + 4096);
        sb.Append("{\"meta\":{\"app\":\"QuickSnip\",\"version\":\"1.2.1\"},\"items\":[");
        int i = 0;
        while (sb.Length < targetBytes - 1024)
        {
            if (i > 0) sb.Append(',');
            sb.Append("{\"id\":").Append(i)
              .Append(",\"name\":\"性能测试项目").Append(i).Append("\",\"active\":").Append(i % 2 == 0 ? "true" : "false")
              .Append(",\"tags\":[\"alpha\",\"beta\",\"gamma\"],\"desc\":\"用于测量解析和折行的中文字符串 ").Append(i % 97).Append("\"}");
            i++;
        }
        sb.Append("]}");
        return sb.ToString();
    }

    static void Main(string[] args)
    {
        string dir = args[0];
        Environment.SetEnvironmentVariable("QS_DATA", System.IO.Path.Combine(dir, "QuickSnip.data.json"));
        // ---- store search 20k x 100 queries
        Store s = new Store();
        for (int i = 0; i < 20000; i++)
            s.Snippets.Add(new Snippet { Id = "id" + i, Title = "片段 " + i + (i % 7 == 0 ? " alpha" : ""), Keywords = (i % 5 == 0 ? "mail" : "x") + "," + (i % 11 == 0 ? "work" : "y"), Content = "content hello world " + i + (i % 3 == 0 ? " beta" : ""), Group = "", Enabled = true });
        var sw = Stopwatch.StartNew();
        int hits = 0;
        for (int q = 0; q < 50; q++) hits = s.Search("alpha mail").Count;
        sw.Stop();
        Console.WriteLine("store 20k x50 search ms=" + sw.ElapsedMilliseconds + " hits=" + hits);
        Check(sw.ElapsedMilliseconds < 4000, "store 20k x50 search under 4s");

        // ---- sites search 10k x 50 queries
        SitesStore ss = new SitesStore();
        ss.EnsureDefaults(true);
        for (int i = 0; i < 10000; i++)
            ss.Sites.Add(new SiteItem { Id = "s" + i, Title = "站点 " + i + (i % 7 == 0 ? " alpha" : ""), Url = "https://example" + i + ".com/" + (i % 3 == 0 ? "beta" : "x"), Description = (i % 5 == 0 ? "mail" : "") + " 描述", CategoryId = "fav", SubCategoryId = "", SortOrder = i });
        sw = Stopwatch.StartNew();
        int shit = 0;
        for (int q = 0; q < 50; q++) shit = ss.Search("alpha mail").Count;
        sw.Stop();
        Console.WriteLine("sites 10k x50 search ms=" + sw.ElapsedMilliseconds + " hits=" + shit);
        Check(sw.ElapsedMilliseconds < 4000, "sites 10k x50 search under 4s");

        // ---- measure save time in the isolated temp folder (no UI)
        s.DataPath = Path.Combine(dir, "QuickSnip.data.json");
        sw = Stopwatch.StartNew();
        bool mainSaved = s.Save();
        sw.Stop();
        Console.WriteLine("store 20k save ms=" + sw.ElapsedMilliseconds);
        Check(mainSaved && sw.ElapsedMilliseconds < 5000, "store 20k save succeeds and under 5s");
        sw = Stopwatch.StartNew();
        bool sitesSaved = ss.Save();
        sw.Stop();
        Console.WriteLine("sites 10k save ms=" + sw.ElapsedMilliseconds);
        Check(sitesSaved && sw.ElapsedMilliseconds < 5000, "sites 10k save succeeds and under 5s");

        // ---- SnippetTable large rows + reusable row buffer
        Application.EnableVisualStyles();
        Form f = new Form();
        f.ClientSize = new Size(1120, 720);
        SnippetTable table = new SnippetTable();
        table.SetBounds(10, 10, 1090, 690);
        f.Controls.Add(table);
        f.Show();
        Application.DoEvents();
        List<Snippet> rows = s.Snippets.GetRange(0, 5000);
        table.SetRows(rows, null);
        sw = Stopwatch.StartNew();
        using (Bitmap b1 = new Bitmap(f.Width, f.Height)) f.DrawToBitmap(b1, new Rectangle(0, 0, f.Width, f.Height));
        Application.DoEvents();
        using (Bitmap b2 = new Bitmap(f.Width, f.Height)) f.DrawToBitmap(b2, new Rectangle(0, 0, f.Width, f.Height));
        sw.Stop();
        FieldInfo bufField = typeof(SnippetTable).GetField("rowBuf", BindingFlags.Instance | BindingFlags.NonPublic);
        object buf1 = bufField.GetValue(table);
        using (Bitmap b3 = new Bitmap(f.Width, f.Height)) f.DrawToBitmap(b3, new Rectangle(0, 0, f.Width, f.Height));
        object buf2 = bufField.GetValue(table);
        Check(buf1 != null && object.ReferenceEquals(buf1, buf2), "SnippetTable reuses row buffer");
        Check(sw.ElapsedMilliseconds < 3000, "table 5000 rows 2 paints under 3s: " + sw.ElapsedMilliseconds + "ms");
        f.Close(); f.Dispose();
        int[] jsonSizes = new int[] { 512 * 1024, 1024 * 1024, 1900 * 1024 };
        for (int si = 0; si < jsonSizes.Length; si++)
        {
            string doc = MakeJsonDoc(jsonSizes[si]);
            sw = Stopwatch.StartNew();
            string jerr;
            JNode jroot = JsonParse.Parse(doc, out jerr);
            sw.Stop();
            long parseMs = sw.ElapsedMilliseconds;
            sw = Stopwatch.StartNew();
            int dupKeys = jroot == null ? -1 : JsonParse.DedupeKeys(jroot);
            sw.Stop();
            long dedupeMs = sw.ElapsedMilliseconds;
            long setMs = -1, searchMs = -1;
            int jlines = 0;
            using (JsonTree jt = new JsonTree())
            {
                jt.SetBounds(0, 0, 1000, 700);
                sw = Stopwatch.StartNew();
                if (jroot != null) jt.SetRoot(jroot);
                sw.Stop();
                setMs = sw.ElapsedMilliseconds;
                jlines = jt.TotalLines;
                sw = Stopwatch.StartNew();
                jt.SearchText = "alpha";
                sw.Stop();
                searchMs = sw.ElapsedMilliseconds;
            }
            long totalMs = parseMs + dedupeMs + setMs;
            Console.WriteLine("json " + (doc.Length / 1024) + "KB parse=" + parseMs + "ms dedupe=" + dedupeMs
                + "ms setRoot=" + setMs + "ms search=" + searchMs + "ms total=" + totalMs + "ms lines=" + jlines + " dup=" + dupKeys);
            Check(jroot != null, "json " + (jsonSizes[si] / 1024) + "KB parses");
            Check(totalMs < 5000, "json " + (jsonSizes[si] / 1024) + "KB parse+setRoot under 5s");
        }

        // long single string value: unwrap + width split (Wrap) path
        string longDoc = "{\"note\":\"" + new string('a', 1900000) + "\",\"tail\":42}";
        sw = Stopwatch.StartNew();
        string lerr;
        JNode lroot = JsonParse.Parse(longDoc, out lerr);
        sw.Stop();
        long longParseMs = sw.ElapsedMilliseconds;
        long longSetMs = -1;
        int longLines = 0;
        using (JsonTree lt = new JsonTree())
        {
            lt.SetBounds(0, 0, 1000, 700);
            sw = Stopwatch.StartNew();
            if (lroot != null) lt.SetRoot(lroot);
            sw.Stop();
            longSetMs = sw.ElapsedMilliseconds;
            longLines = lt.TotalLines;
        }
        Console.WriteLine("json long-string " + (longDoc.Length / 1024) + "KB parse=" + longParseMs + "ms setRoot=" + longSetMs
            + "ms lines=" + longLines);
        Check(lroot != null, "json long-string parses");
        Check(longParseMs + longSetMs < 5000, "json long-string parse+setRoot under 5s");

        // clipboard history large: 200 text entries ~2M chars, reload/search/render
        ClipStore.Items.Clear();
        ClipStore.Version = 0;
        for (int i = 0; i < 200; i++)
        {
            string body = new string((char)('a' + (i % 26)), 10000) + " 搜索词 条目" + i;
            ClipStore.Items.Add(new ClipItem { Kind = ClipItem.KindText, Text = body, Hash = "h" + i, Pinned = false, Time = DateTime.Now.AddSeconds(-i) });
        }
        sw = Stopwatch.StartNew();
        ClipStore.Save();
        sw.Stop();
        long clipSaveMs = sw.ElapsedMilliseconds;
        sw = Stopwatch.StartNew();
        List<ClipItem> clipFiltered = ClipStore.Filter("条目150", -1, false);
        sw.Stop();
        long clipFilterMs = sw.ElapsedMilliseconds;
        long clipActivateMs = -1, clipPaintMs = -1;
        Form cf = new Form();
        cf.ClientSize = new Size(1120, 720);
        ClipPage cp = new ClipPage();
        cp.Dock = DockStyle.Fill;
        cf.Controls.Add(cp);
        cf.Show();
        Application.DoEvents();
        sw = Stopwatch.StartNew();
        cp.Activate();
        Application.DoEvents();
        sw.Stop();
        clipActivateMs = sw.ElapsedMilliseconds;
        sw = Stopwatch.StartNew();
        using (Bitmap cbmp = new Bitmap(cf.Width, cf.Height)) cf.DrawToBitmap(cbmp, new Rectangle(0, 0, cf.Width, cf.Height));
        Application.DoEvents();
        sw.Stop();
        clipPaintMs = sw.ElapsedMilliseconds;
        cp.Deactivate();
        cf.Close(); cf.Dispose();
        Console.WriteLine("clipboard 200x10k chars save=" + clipSaveMs + "ms filter=" + clipFilterMs + "ms activate(load+rows)="
            + clipActivateMs + "ms paint=" + clipPaintMs + "ms hits=" + clipFiltered.Count);
        Check(clipFiltered.Count == 1, "clipboard large filter finds entry");
        Check(clipActivateMs + clipPaintMs < 5000, "clipboard large activate+paint under 5s");

        Console.WriteLine("RESULT " + (fail == 0 ? "ALL PASS" : "FAILED " + fail));
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
