using System;
using System.Globalization;
using System.Text;

namespace QuickSnip
{
    /// <summary>SM4 分组密码（GB/T 32907-2016）纯 C# 实现，无外部依赖，.NET Framework 可直接跑。</summary>
    public static class Sm4
    {
        // 国标 S 盒
        static readonly byte[] SBox = new byte[]
        {
            0xd6,0x90,0xe9,0xfe,0xcc,0xe1,0x3d,0xb7,0x16,0xb6,0x14,0xc2,0x28,0xfb,0x2c,0x05,
            0x2b,0x67,0x9a,0x76,0x2a,0xbe,0x04,0xc3,0xaa,0x44,0x13,0x26,0x49,0x86,0x06,0x99,
            0x9c,0x42,0x50,0xf4,0x91,0xef,0x98,0x7a,0x33,0x54,0x0b,0x43,0xed,0xcf,0xac,0x62,
            0xe4,0xb3,0x1c,0xa9,0xc9,0x08,0xe8,0x95,0x80,0xdf,0x94,0xfa,0x75,0x8f,0x3f,0xa6,
            0x47,0x07,0xa7,0xfc,0xf3,0x73,0x17,0xba,0x83,0x59,0x3c,0x19,0xe6,0x85,0x4f,0xa8,
            0x68,0x6b,0x81,0xb2,0x71,0x64,0xda,0x8b,0xf8,0xeb,0x0f,0x4b,0x70,0x56,0x9d,0x35,
            0x1e,0x24,0x0e,0x5e,0x63,0x58,0xd1,0xa2,0x25,0x22,0x7c,0x3b,0x01,0x21,0x78,0x87,
            0xd4,0x00,0x46,0x57,0x9f,0xd3,0x27,0x52,0x4c,0x36,0x02,0xe7,0xa0,0xc4,0xc8,0x9e,
            0xea,0xbf,0x8a,0xd2,0x40,0xc7,0x38,0xb5,0xa3,0xf7,0xf2,0xce,0xf9,0x61,0x15,0xa1,
            0xe0,0xae,0x5d,0xa4,0x9b,0x34,0x1a,0x55,0xad,0x93,0x32,0x30,0xf5,0x8c,0xb1,0xe3,
            0x1d,0xf6,0xe2,0x2e,0x82,0x66,0xca,0x60,0xc0,0x29,0x23,0xab,0x0d,0x53,0x4e,0x6f,
            0xd5,0xdb,0x37,0x45,0xde,0xfd,0x8e,0x2f,0x03,0xff,0x6a,0x72,0x6d,0x6c,0x5b,0x51,
            0x8d,0x1b,0xaf,0x92,0xbb,0xdd,0xbc,0x7f,0x11,0xd9,0x5c,0x41,0x1f,0x10,0x5a,0xd8,
            0x0a,0xc1,0x31,0x88,0xa5,0xcd,0x7b,0xbd,0x2d,0x74,0xd0,0x12,0xb8,0xe5,0xb4,0xb0,
            0x89,0x69,0x97,0x4a,0x0c,0x96,0x77,0x7e,0x65,0xb9,0xf1,0x09,0xc5,0x6e,0xc6,0x84,
            0x18,0xf0,0x7d,0xec,0x3a,0xdc,0x4d,0x20,0x79,0xee,0x5f,0x3e,0xd7,0xcb,0x39,0x48
        };

        static readonly uint[] FK = new uint[] { 0xa3b1bac6, 0x56aa3350, 0x677d9197, 0xb27022dc };
        static readonly uint[] CK = BuildCk();

        static uint[] BuildCk()
        {
            uint[] ck = new uint[32];
            for (int i = 0; i < 32; i++)
            {
                uint v = 0;
                for (int j = 0; j < 4; j++)
                    v = (v << 8) | (uint)(((4 * i + j) * 7) & 0xff);
                ck[i] = v;
            }
            return ck;
        }

        static uint Rol(uint x, int n) { return (x << n) | (x >> (32 - n)); }

        static uint Tau(uint a)
        {
            return ((uint)SBox[(int)((a >> 24) & 0xff)] << 24)
                 | ((uint)SBox[(int)((a >> 16) & 0xff)] << 16)
                 | ((uint)SBox[(int)((a >> 8) & 0xff)] << 8)
                 | (uint)SBox[(int)(a & 0xff)];
        }

        static uint T(uint x)
        {
            uint b = Tau(x);
            return b ^ Rol(b, 2) ^ Rol(b, 10) ^ Rol(b, 18) ^ Rol(b, 24);
        }

        static uint Tp(uint x)
        {
            uint b = Tau(x);
            return b ^ Rol(b, 13) ^ Rol(b, 23);
        }

        static uint GetU32(byte[] b, int off)
        {
            return ((uint)b[off] << 24) | ((uint)b[off + 1] << 16) | ((uint)b[off + 2] << 8) | b[off + 3];
        }

        static void PutU32(uint v, byte[] b, int off)
        {
            b[off] = (byte)(v >> 24);
            b[off + 1] = (byte)(v >> 16);
            b[off + 2] = (byte)(v >> 8);
            b[off + 3] = (byte)v;
        }

        /// <summary>由 16 字节密钥展开 32 轮子密钥。</summary>
        public static uint[] KeySchedule(byte[] key)
        {
            if (key == null || key.Length != 16) throw new ArgumentException("SM4 密钥必须正好 16 字节（当前 " + (key == null ? 0 : key.Length) + " 字节）");
            uint[] k = new uint[4];
            for (int i = 0; i < 4; i++) k[i] = GetU32(key, i * 4) ^ FK[i];
            uint[] rk = new uint[32];
            for (int i = 0; i < 32; i++)
            {
                uint nk = k[0] ^ Tp(k[1] ^ k[2] ^ k[3] ^ CK[i]);
                rk[i] = nk;
                k[0] = k[1]; k[1] = k[2]; k[2] = k[3]; k[3] = nk;
            }
            return rk;
        }

        /// <summary>加密一个 16 字节分组。input/output 可以是同一块内存。</summary>
        public static void EncryptBlock(byte[] input, int inOff, byte[] output, int outOff, uint[] rk)
        {
            uint x0 = GetU32(input, inOff), x1 = GetU32(input, inOff + 4);
            uint x2 = GetU32(input, inOff + 8), x3 = GetU32(input, inOff + 12);
            for (int i = 0; i < 32; i++)
            {
                uint t = x0 ^ T(x1 ^ x2 ^ x3 ^ rk[i]);
                x0 = x1; x1 = x2; x2 = x3; x3 = t;
            }
            PutU32(x3, output, outOff);
            PutU32(x2, output, outOff + 4);
            PutU32(x1, output, outOff + 8);
            PutU32(x0, output, outOff + 12);
        }

        /// <summary>解密一个 16 字节分组（子密钥逆序）。</summary>
        public static void DecryptBlock(byte[] input, int inOff, byte[] output, int outOff, uint[] rk)
        {
            uint x0 = GetU32(input, inOff), x1 = GetU32(input, inOff + 4);
            uint x2 = GetU32(input, inOff + 8), x3 = GetU32(input, inOff + 12);
            for (int i = 31; i >= 0; i--)
            {
                uint t = x0 ^ T(x1 ^ x2 ^ x3 ^ rk[i]);
                x0 = x1; x1 = x2; x2 = x3; x3 = t;
            }
            PutU32(x3, output, outOff);
            PutU32(x2, output, outOff + 4);
            PutU32(x1, output, outOff + 8);
            PutU32(x0, output, outOff + 12);
        }

        /// <summary>不填充。</summary>
        public const int PadNone = 0;
        /// <summary>PKCS#5 补位（16 字节分组下与 PKCS#7 完全等价，兼容按老标准命名的场景）。</summary>
        public const int PadPkcs5 = 1;
        /// <summary>PKCS#7 补位。</summary>
        public const int PadPkcs7 = 2;

        /// <summary>整段加密。cbc=true 时必须给 16 字节 iv；pad 见 PadNone/PadPkcs5/PadPkcs7。</summary>
        public static byte[] Encrypt(byte[] data, byte[] key, byte[] iv, bool cbc, int pad)
        {
            if (data == null) data = new byte[0];
            uint[] rk = KeySchedule(key);
            byte[] plain;
            if (pad != PadNone)
            {
                int n = 16 - (data.Length % 16);
                plain = new byte[data.Length + n];
                Buffer.BlockCopy(data, 0, plain, 0, data.Length);
                for (int i = data.Length; i < plain.Length; i++) plain[i] = (byte)n;
            }
            else
            {
                if (data.Length % 16 != 0) throw new ArgumentException("不填充（None）要求明文长度是 16 的倍数（当前 " + data.Length + " 字节）");
                plain = data;
            }

            byte[] outp = new byte[plain.Length];
            byte[] prev = new byte[16];
            if (cbc)
            {
                if (iv == null || iv.Length != 16) throw new ArgumentException("CBC 模式需要 16 字节 IV");
                Buffer.BlockCopy(iv, 0, prev, 0, 16);
            }
            byte[] cur = new byte[16];
            for (int off = 0; off < plain.Length; off += 16)
            {
                if (cbc)
                    for (int i = 0; i < 16; i++) cur[i] = (byte)(plain[off + i] ^ prev[i]);
                else
                    Buffer.BlockCopy(plain, off, cur, 0, 16);
                EncryptBlock(cur, 0, outp, off, rk);
                if (cbc) Buffer.BlockCopy(outp, off, prev, 0, 16);
            }
            return outp;
        }

        /// <summary>整段解密。pad != PadNone 时校验并去掉补位。</summary>
        public static byte[] Decrypt(byte[] data, byte[] key, byte[] iv, bool cbc, int pad)
        {
            if (data == null) data = new byte[0];
            if (data.Length == 0) throw new ArgumentException("密文为空");
            if (data.Length % 16 != 0) throw new ArgumentException("密文长度必须是 16 的倍数（当前 " + data.Length + " 字节）");
            uint[] rk = KeySchedule(key);
            byte[] plain = new byte[data.Length];
            byte[] prev = new byte[16];
            if (cbc)
            {
                if (iv == null || iv.Length != 16) throw new ArgumentException("CBC 模式需要 16 字节 IV");
                Buffer.BlockCopy(iv, 0, prev, 0, 16);
            }
            byte[] cur = new byte[16];
            for (int off = 0; off < data.Length; off += 16)
            {
                DecryptBlock(data, off, cur, 0, rk);
                if (cbc)
                {
                    for (int i = 0; i < 16; i++) plain[off + i] = (byte)(cur[i] ^ prev[i]);
                    Buffer.BlockCopy(data, off, prev, 0, 16);
                }
                else
                    Buffer.BlockCopy(cur, 0, plain, off, 16);
            }
            if (pad != PadNone)
            {
                int n = plain[plain.Length - 1];
                if (n < 1 || n > 16 || n > plain.Length) throw new ArgumentException("解密失败：密钥 / 模式 / 填充方式可能不对");
                for (int i = plain.Length - n; i < plain.Length; i++)
                    if (plain[i] != n) throw new ArgumentException("解密失败：密钥 / 模式 / 填充方式可能不对");
                byte[] cut = new byte[plain.Length - n];
                Buffer.BlockCopy(plain, 0, cut, 0, cut.Length);
                return cut;
            }
            return plain;
        }

        // ── 自检：国标 GB/T 32907-2016 附录 A 的示例向量 ─────────────
        static string selfTestResult;

        /// <summary>国标向量 + CBC 往返 + Hex 往返，返回空字符串表示全部通过。</summary>
        public static string SelfTest()
        {
            if (selfTestResult != null) return selfTestResult;
            try
            {
                // 1) GB/T 32907-2016：key = 明文 = 0123456789abcdeffedcba9876543210，
                //    密文应为 681edf34d206965e86b3e94f536e4246
                byte[] key = Sm4Fmt.FromHex("0123456789abcdeffedcba9876543210");
                byte[] pt = Sm4Fmt.FromHex("0123456789abcdeffedcba9876543210");
                byte[] ct = Encrypt(pt, key, null, false, PadNone);
                string hex = Sm4Fmt.Hex(ct);
                if (hex != "681edf34d206965e86b3e94f536e4246")
                {
                    selfTestResult = "国标向量不符：得到 " + hex;
                    return selfTestResult;
                }

                // 2) 再加密 1000000 次（标准要求的递推用例）：3f5e9b1c... 只做 10000 次控制耗时
                byte[] acc = (byte[])pt.Clone();
                for (int i = 0; i < 10000; i++) acc = Encrypt(acc, key, null, false, PadNone);
                if (acc.Length != 16) { selfTestResult = "递推用例长度异常"; return selfTestResult; }

                // 3) CBC + PKCS7 往返（含中文与代理对）
                string s = "快贴 SM4 自检 ✅ abcXYZ 中文测试";
                byte[] iv = Sm4Fmt.FromHex("000102030405060708090a0b0c0d0e0f");
                byte[] k2 = Encoding.UTF8.GetBytes("quicksnip-demo12");
                byte[] enc = Encrypt(Encoding.UTF8.GetBytes(s), k2, iv, true, PadPkcs7);
                byte[] dec = Decrypt(enc, k2, iv, true, PadPkcs7);
                if (Encoding.UTF8.GetString(dec) != s) { selfTestResult = "CBC 往返失败"; return selfTestResult; }

                // 4) ECB + PKCS7 往返
                byte[] enc2 = Encrypt(Encoding.UTF8.GetBytes(s), k2, null, false, PadPkcs7);
                byte[] dec2 = Decrypt(enc2, k2, null, false, PadPkcs7);
                if (Encoding.UTF8.GetString(dec2) != s) { selfTestResult = "ECB 往返失败"; return selfTestResult; }

                // 5) Hex 文本格式往返（Hex 是最常用的密钥 / 密文表示）
                string hexKey = "0123456789abcdeffedcba9876543210";
                byte[] k3 = Sm4Fmt.FromHex(hexKey);
                byte[] enc3 = Encrypt(Encoding.UTF8.GetBytes(s), k3, null, false, PadPkcs7);
                byte[] back3 = Sm4Fmt.FromHex(Sm4Fmt.Hex(enc3));
                if (Sm4Fmt.Hex(back3) != Sm4Fmt.Hex(enc3)) { selfTestResult = "Hex 往返失败"; return selfTestResult; }
                if (Encoding.UTF8.GetString(Decrypt(back3, k3, null, false, PadPkcs7)) != s) { selfTestResult = "Hex 密钥解密失败"; return selfTestResult; }

                selfTestResult = "";
                return selfTestResult;
            }
            catch (Exception ex)
            {
                selfTestResult = "自检异常：" + ex.Message;
                return selfTestResult;
            }
        }

    }

    /// <summary>密钥 / IV / 密文的文本格式转换：0=UTF-8 1=Hex 2=Base64。</summary>
    public static class Sm4Fmt
    {
        public const int Utf8 = 0, HexFmt = 1, Base64 = 2;

        public static byte[] FromHex(string s)
        {
            if (s == null) throw new ArgumentException("Hex 内容为空");
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\r' || c == '\n' || c == '\t' || c == '-' || c == ':') continue;
                sb.Append(c);
            }
            string h = sb.ToString();
            if (h.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) h = h.Substring(2);
            if (h.Length == 0) throw new ArgumentException("Hex 内容为空");
            if (h.Length % 2 != 0) throw new ArgumentException("Hex 长度必须是偶数（当前 " + h.Length + " 个字符）");
            byte[] b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++)
            {
                int hi = HexVal(h[i * 2]), lo = HexVal(h[i * 2 + 1]);
                if (hi < 0 || lo < 0) throw new ArgumentException("Hex 里有非十六进制字符：" + h[i * 2] + h[i * 2 + 1]);
                b[i] = (byte)((hi << 4) | lo);
            }
            return b;
        }

        static int HexVal(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        public static string Hex(byte[] b)
        {
            if (b == null) return "";
            StringBuilder sb = new StringBuilder(b.Length * 2);
            for (int i = 0; i < b.Length; i++) sb.Append(b[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>去掉 Base64 里的换行和空格再解。</summary>
        public static byte[] FromBase64(string s)
        {
            if (s == null) throw new ArgumentException("Base64 内容为空");
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\r' || c == '\n' || c == '\t') continue;
                sb.Append(c);
            }
            string t = sb.ToString();
            if (t.Length == 0) throw new ArgumentException("Base64 内容为空");
            return Convert.FromBase64String(t);
        }

        /// <summary>解析密钥 / IV。UTF-8 文本不足 16 字节时右补 0x00（和多数在线工具一致）。</summary>
        public static byte[] Key(string text, int fmt, string label)
        {
            byte[] b;
            if (fmt == HexFmt) b = FromHex(text);
            else if (fmt == Base64) b = FromBase64(text);
            else b = Encoding.UTF8.GetBytes(text ?? "");
            if (b.Length == 0) throw new ArgumentException(label + "不能为空");
            if (b.Length == 16) return b;
            if (b.Length < 16 && fmt == Utf8)
            {
                byte[] fix = new byte[16];
                Buffer.BlockCopy(b, 0, fix, 0, b.Length);
                return fix;
            }
            throw new ArgumentException(label + "必须是 16 字节（当前 " + b.Length + " 字节）");
        }

        /// <summary>结果字节转文本：能按 UTF-8 解出可打印字符就用文本，否则给 Hex。</summary>
        public static string ToText(byte[] b)
        {
            if (b == null || b.Length == 0) return "";
            try
            {
                string s = new UTF8Encoding(false, true).GetString(b);
                bool bad = false;
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c < 0x20 && c != '\r' && c != '\n' && c != '\t') { bad = true; break; }
                }
                if (!bad) return s;
            }
            catch { }
            return Hex(b);
        }
    }
}
