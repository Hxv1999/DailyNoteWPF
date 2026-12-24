// 单独加密（笔记 / 便签）：与飞牛 Web 端 DNENC1 格式完全互通。
// 格式：DNENC1$iterations$saltB64$ivB64$cipherB64$macB64
// key = PBKDF2-HMAC-SHA256(password, salt, iterations, 32)
// encKey = HMAC-SHA256(key, "dn-enc") / macKey = HMAC-SHA256(key, "dn-mac")
// keystream_i = HMAC-SHA256(encKey, iv || uint32_be(i))
// mac = HMAC-SHA256(macKey, iv || ciphertext)
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DailyNote
{
    public static class DnCrypto
    {
        public const int Iterations = 30000;
        private const string Prefix = "DNENC1";

        private static byte[] Hmac(byte[] key, byte[] data)
        {
            using (var h = new HMACSHA256(key)) return h.ComputeHash(data);
        }

        private static byte[] Concat(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, r, 0, a.Length);
            Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
            return r;
        }

        private static byte[] UInt32Be(uint n)
        {
            return new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n };
        }

        private static void DeriveKeys(string password, byte[] salt, int iterations, out byte[] enc, out byte[] mac)
        {
            byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password ?? ""), salt,
                iterations, HashAlgorithmName.SHA256, 32);
            enc = Hmac(key, Encoding.UTF8.GetBytes("dn-enc"));
            mac = Hmac(key, Encoding.UTF8.GetBytes("dn-mac"));
        }

        private static byte[] Crypt(byte[] encKey, byte[] iv, byte[] input)
        {
            var output = new byte[input.Length];
            uint counter = 0;
            int pos = 0;
            while (pos < input.Length)
            {
                byte[] ks = Hmac(encKey, Concat(iv, UInt32Be(counter++)));
                for (int j = 0; j < ks.Length && pos < input.Length; j++, pos++)
                    output[pos] = (byte)(input[pos] ^ ks[j]);
            }
            return output;
        }

        public static string Sha256Hex(string text)
        {
            byte[] d = SHA256.HashData(Encoding.UTF8.GetBytes(text ?? ""));
            var sb = new StringBuilder(d.Length * 2);
            foreach (byte b in d) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static string RandomSaltHex(int bytes = 8)
        {
            var buf = new byte[bytes];
            RandomNumberGenerator.Fill(buf);
            var sb = new StringBuilder(buf.Length * 2);
            foreach (byte b in buf) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static string EncryptText(string password, string plaintext)
        {
            var salt = new byte[16];
            var iv = new byte[16];
            RandomNumberGenerator.Fill(salt);
            RandomNumberGenerator.Fill(iv);
            DeriveKeys(password, salt, Iterations, out byte[] encKey, out byte[] macKey);
            byte[] pt = Encoding.UTF8.GetBytes(plaintext ?? "");
            byte[] ct = Crypt(encKey, iv, pt);
            byte[] mac = Hmac(macKey, Concat(iv, ct));
            return Prefix + "$" + Iterations + "$" + Convert.ToBase64String(salt) + "$" +
                   Convert.ToBase64String(iv) + "$" + Convert.ToBase64String(ct) + "$" + Convert.ToBase64String(mac);
        }

        public static string DecryptText(string password, string token)
        {
            if (string.IsNullOrEmpty(token)) throw new CryptographicException("密文无效");
            string[] parts = token.Split('$');
            if (parts.Length != 6 || parts[0] != Prefix) throw new CryptographicException("密文格式无效");
            int iterations;
            if (!int.TryParse(parts[1], out iterations) || iterations < 1 || iterations > 2000000)
                throw new CryptographicException("密文参数无效");
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] iv = Convert.FromBase64String(parts[3]);
            byte[] ct = Convert.FromBase64String(parts[4]);
            byte[] mac = Convert.FromBase64String(parts[5]);
            DeriveKeys(password, salt, iterations, out byte[] encKey, out byte[] macKey);
            byte[] expect = Hmac(macKey, Concat(iv, ct));
            if (expect.Length != mac.Length || !CryptographicOperations.FixedTimeEquals(expect, mac))
                throw new CryptographicException("密码错误或数据已损坏");
            byte[] pt = Crypt(encKey, iv, ct);
            return Encoding.UTF8.GetString(pt);
        }

        /// <summary>加密一篇笔记/便签内容：JSON {html,text}，与 Web 端 encryptItem 一致。</summary>
        public static string EncryptItem(string password, string html, string text)
        {
            var obj = new Dictionary<string, string> { { "html", html ?? "" }, { "text", text ?? "" } };
            return EncryptText(password, JsonSerializer.Serialize(obj));
        }

        /// <summary>解密并拆出 html/text；密码错误抛异常。</summary>
        public static void DecryptItem(string password, string token, out string html, out string text)
        {
            string raw = DecryptText(password, token);
            using (var doc = JsonDocument.Parse(raw))
            {
                html = doc.RootElement.TryGetProperty("html", out var h) && h.ValueKind == JsonValueKind.String
                    ? (h.GetString() ?? "") : "";
                text = doc.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String
                    ? (t.GetString() ?? "") : "";
            }
        }
    }
}
