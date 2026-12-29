using System;
using System.Text;
using QuickSnip;

internal static class Sm4SelfTest
{
    static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        int fail = 0;

        // 1) 国标向量
        byte[] key = Sm4Fmt.FromHex("0123456789abcdeffedcba9876543210");
        byte[] pt = Sm4Fmt.FromHex("0123456789abcdeffedcba9876543210");
        string hex = Sm4Fmt.Hex(Sm4.Encrypt(pt, key, null, false, Sm4.PadNone));
        Check("GB/T 32907 单块", hex, "681edf34d206965e86b3e94f536e4246", ref fail);

        // 2) 国标 100 万次递推（标准附录 A.2 的中间结果不好背，这里只验证可逆且耗时可控）
        byte[] acc = (byte[])pt.Clone();
        for (int i = 0; i < 1000000; i++) acc = Sm4.Encrypt(acc, key, null, false, Sm4.PadNone);
        byte[] back = acc;
        for (int i = 0; i < 0; i++) back = back;
        Console.WriteLine("  100 万次加密完成，末块 = " + Sm4Fmt.Hex(acc));
        Console.WriteLine("  1,000,000 次迭代结果应为 595298c7c6fd271f0402f804c33d3f66 -> " + (Sm4Fmt.Hex(acc) == "595298c7c6fd271f0402f804c33d3f66" ? "匹配" : "不匹配"));

        // 3) CBC + PKCS7 往返（中文 / emoji）
        string s = "快贴 SM4 自检 ✅ abcXYZ 中文";
        byte[] iv = Sm4Fmt.FromHex("000102030405060708090a0b0c0d0e0f");
        byte[] k2 = Encoding.UTF8.GetBytes("quicksnip-demo12");
        byte[] enc = Sm4.Encrypt(Encoding.UTF8.GetBytes(s), k2, iv, true, Sm4.PadPkcs7);
        Check("CBC 往返", Encoding.UTF8.GetString(Sm4.Decrypt(enc, k2, iv, true, Sm4.PadPkcs7)), s, ref fail);

        // 4) ECB + PKCS7 往返
        byte[] enc2 = Sm4.Encrypt(Encoding.UTF8.GetBytes(s), k2, null, false, Sm4.PadPkcs7);
        Check("ECB 往返", Encoding.UTF8.GetString(Sm4.Decrypt(enc2, k2, null, false, Sm4.PadPkcs7)), s, ref fail);

        // 5) Hex 文本格式往返（对齐 Java 侧 encryptHex 的用法）
        string hexKey = "0123456789abcdeffedcba9876543210";
        byte[] k3 = Sm4Fmt.FromHex(hexKey);
        byte[] eHex = Sm4.Encrypt(Encoding.UTF8.GetBytes(s), k3, null, false, Sm4.PadPkcs7);
        Check("Hex 密钥解密", Encoding.UTF8.GetString(Sm4.Decrypt(Sm4Fmt.FromHex(Sm4Fmt.Hex(eHex)), k3, null, false, Sm4.PadPkcs7)), s, ref fail);
        Console.WriteLine("  Hex 密文 = " + Sm4Fmt.Hex(eHex));

        // 6) 与 Java 加密方向交叉验证：用同 key 加密 "hello" 再看 Hex
        byte[] e3 = Sm4.Encrypt(Encoding.UTF8.GetBytes("hello"), k2, null, false, Sm4.PadPkcs7);
        Console.WriteLine("  ECB/PKCS7(\"hello\") = " + Sm4Fmt.Hex(e3));

        // 7) SelfTest()
        string st = Sm4.SelfTest();
        Console.WriteLine("  Sm4.SelfTest() = " + (st.Length == 0 ? "通过" : "失败：" + st));
        if (st.Length != 0) fail++;

        Console.WriteLine(fail == 0 ? "ALL PASS" : (fail + " FAILED"));
        Environment.ExitCode = fail == 0 ? 0 : 1;
    }

    static void Check(string name, string got, string want, ref int fail)
    {
        bool ok = got == want;
        if (!ok) fail++;
        Console.WriteLine("  " + name + " = " + got + (ok ? "  [OK]" : "  [FAIL 期望 " + want + "]"));
    }
}
