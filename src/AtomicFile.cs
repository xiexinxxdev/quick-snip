using System;
using System.IO;
using System.Text;

namespace QuickSnip
{
    /// <summary>小文件的原子写入：先写 .tmp，再整体替换，避免写一半掉电留下半截 JSON。</summary>
    internal static class AtomicFile
    {
        public static void WriteAllText(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                // 第三个参数是备份文件；磁盘不支持 Replace 时回退成 Copy
                try { File.Replace(tmp, path, path + ".bak", true); }
                catch (Exception)
                {
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch { }
                }
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        /// <summary>解析失败时把原文件改名备份，避免用户手改坏的记录被下一次保存彻底覆盖。</summary>
        public static void BackupCorrupt(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string dst = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(path, dst, true);
                Log.W("backup corrupt file: " + dst);
            }
            catch (Exception ex) { Log.W("backup corrupt file fail: " + ex.Message); }
        }
    }
}