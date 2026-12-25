// .hx 真正加密（HXNOTE2）：用飞牛端 24 位访问密钥派生密钥，AES 级强度（HMAC-SHA256 流 + 认证标签）。
// 与飞牛端 FnOS/app/server/server.py 的 _hx_encode_v2 / _hx_decode_v2 完全一致：
//   salt = SHA256("DailyNote.SyncSalt.2026:" + key)[:16]
//   master = PBKDF2-HMAC-SHA256(key, salt, iter=120000, 32)
//   encKey = HMAC-SHA256(master, "DailyNote.Hx.Enc.v2")；macKey = HMAC-SHA256(master, "DailyNote.Hx.Mac.v2")
//   keystream_i = HMAC-SHA256(encKey, nonce(12B) || uint32_be(i))，与明文异或得到密文
//   tag = HMAC-SHA256(macKey, headerB64_ascii || "|" || ciphertext)
// 文件：HXNOTE2\n<base64(header_json)>\n<base64(cipher||tag)>\n
// header（明文，仅元数据）：{v, creator, key(密钥指纹), updated, kdf, iter, salt, nonce}
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DailyNote
{
    public static class HxCrypto
    {
        public const string Magic = "HXNOTE2";
        public const int Iterations = 120000;
        private const string KdfName = "pbkdf2-sha256";
        private const string SaltPrefix = "DailyNote.SyncSalt.2026:";

        private static readonly object _gate = new object();
        private static string _cacheId = "";
        private static byte[] _encKey, _macKey;

        /// <summary>由访问密钥得到固定盐（两端一致，便于同一账号只做一次 PBKDF2）。</summary>
        public static byte[] SaltFor(string key)
        {
            byte[] h = SHA256.HashData(Encoding.UTF8.GetBytes(SaltPrefix + (key ?? "")));
            var salt = new byte[16];
            Buffer.BlockCopy(h, 0, salt, 0, 16);
            return salt;
        }

        private static void Subkeys(string key, byte[] salt, int iterations, out byte[] enc, out byte[] mac)
        {
            string id = key + "|" + Convert.ToBase64String(salt) + "|" + iterations;
            lock (_gate)
            {
                if (_cacheId == id && _encKey != null)
                {
                    enc = _encKey;
                    mac = _macKey;
                    return;
                }
            }
            byte[] master = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(key), salt, iterations,
                HashAlgorithmName.SHA256, 32);
            enc = HMACSHA256.HashData(master, Encoding.UTF8.GetBytes("DailyNote.Hx.Enc.v2"));
            mac = HMACSHA256.HashData(master, Encoding.UTF8.GetBytes("DailyNote.Hx.Mac.v2"));
            lock (_gate)
            {
                _cacheId = id;
                _encKey = enc;
                _macKey = mac;
            }
        }

        /// <summary>HMAC-SHA256 计数器模式流密码（加解密同一函数）。</summary>
        public static byte[] StreamXor(byte[] encKey, byte[] nonce, byte[] data)
        {
            var output = new byte[data.Length];
            if (data.Length == 0) return output;
            using var h = new HMACSHA256(encKey);
            var input = new byte[16];
            Buffer.BlockCopy(nonce, 0, input, 0, 12);
            var block = new byte[32];
            uint counter = 0;
            int pos = 0;
            while (pos < data.Length)
            {
                input[12] = (byte)(counter >> 24);
                input[13] = (byte)(counter >> 16);
                input[14] = (byte)(counter >> 8);
                input[15] = (byte)counter;
                h.TryComputeHash(input, block, out _);
                counter++;
                for (int j = 0; j < 32 && pos < data.Length; j++, pos++)
                    output[pos] = (byte)(data[pos] ^ block[j]);
            }
            return output;
        }

        /// <summary>加密为 HXNOTE2 文件内容。</summary>
        public static string Encrypt(string json, string creator, string key, string updated)
        {
            byte[] salt = SaltFor(key);
            Subkeys(key, salt, Iterations, out byte[] encKey, out byte[] macKey);
            byte[] nonce = new byte[12];
            RandomNumberGenerator.Fill(nonce);
            byte[] pt = Encoding.UTF8.GetBytes(json ?? "{}");
            byte[] ct = StreamXor(encKey, nonce, pt);

            var header = new Dictionary<string, object>
            {
                { "v", 2 },
                { "creator", creator ?? "" },
                { "key", Store.KeyVerifier(key) },
                { "updated", updated ?? "" },
                { "kdf", KdfName },
                { "iter", Iterations },
                { "salt", Convert.ToBase64String(salt) },
                { "nonce", Convert.ToBase64String(nonce) }
            };
            string hb = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(header)));

            byte[] hbBytes = Encoding.ASCII.GetBytes(hb);
            var macInput = new byte[hbBytes.Length + 1 + ct.Length];
            Buffer.BlockCopy(hbBytes, 0, macInput, 0, hbBytes.Length);
            macInput[hbBytes.Length] = (byte)'|';
            Buffer.BlockCopy(ct, 0, macInput, hbBytes.Length + 1, ct.Length);
            byte[] tag = HMACSHA256.HashData(macKey, macInput);

            var body = new byte[ct.Length + 32];
            Buffer.BlockCopy(ct, 0, body, 0, ct.Length);
            Buffer.BlockCopy(tag, 0, body, ct.Length, 32);
            return Magic + "\n" + hb + "\n" + Convert.ToBase64String(body) + "\n";
        }

        public class Header
        {
            public string creator = "";
            public string key = "";
            public string updated = "";
        }

        private static string[] SplitLines(string s)
        {
            return (s ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>只读取明文头（不做 PBKDF2 / 解密），用于按密钥指纹快速筛选。</summary>
        public static bool TryReadHeader(string fileText, out Header header)
        {
            header = null;
            try
            {
                string[] lines = SplitLines(fileText);
                if (lines.Length < 3 || lines[0] != Magic) return false;
                using var doc = JsonDocument.Parse(Convert.FromBase64String(lines[1]));
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return false;
                string kdf = r.TryGetProperty("kdf", out var kd) && kd.ValueKind == JsonValueKind.String
                    ? kd.GetString() : "";
                if (kdf != KdfName) return false;
                header = new Header
                {
                    creator = r.TryGetProperty("creator", out var c) && c.ValueKind == JsonValueKind.String
                        ? (c.GetString() ?? "") : "",
                    key = r.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String
                        ? (k.GetString() ?? "") : "",
                    updated = r.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String
                        ? (u.GetString() ?? "") : ""
                };
                return true;
            }
            catch { header = null; return false; }
        }

        /// <summary>用访问密钥解密 HXNOTE2 文件内容；密钥不一致、指纹不符或认证失败返回 null。</summary>
        public static string Decrypt(string fileText, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try
            {
                string[] lines = SplitLines(fileText);
                if (lines.Length < 3 || lines[0] != Magic) return null;
                string hb = lines[1];
                using var doc = JsonDocument.Parse(Convert.FromBase64String(hb));
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return null;
                string kdf = r.TryGetProperty("kdf", out var kd) && kd.ValueKind == JsonValueKind.String
                    ? kd.GetString() : "";
                if (kdf != KdfName) return null;
                string hk = r.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String
                    ? (k.GetString() ?? "").Trim() : "";
                string expect = Store.KeyVerifier(key);
                if (hk.Length == 0 || !string.Equals(hk, expect, StringComparison.OrdinalIgnoreCase)) return null;
                int iter = r.TryGetProperty("iter", out var it) && it.ValueKind == JsonValueKind.Number
                    ? it.GetInt32() : 0;
                if (iter < 10000 || iter > 5000000) return null;
                byte[] salt = Convert.FromBase64String(
                    r.TryGetProperty("salt", out var st) && st.ValueKind == JsonValueKind.String ? (st.GetString() ?? "") : "");
                byte[] nonce = Convert.FromBase64String(
                    r.TryGetProperty("nonce", out var nn) && nn.ValueKind == JsonValueKind.String ? (nn.GetString() ?? "") : "");
                if (salt.Length < 8 || nonce.Length != 12) return null;
                byte[] body = Convert.FromBase64String(lines[2]);
                if (body.Length < 32) return null;
                byte[] ct = new byte[body.Length - 32];
                Buffer.BlockCopy(body, 0, ct, 0, ct.Length);
                byte[] tag = new byte[32];
                Buffer.BlockCopy(body, ct.Length, tag, 0, 32);

                Subkeys(key, salt, iter, out byte[] encKey, out byte[] macKey);
                byte[] hbBytes = Encoding.ASCII.GetBytes(hb);
                var macInput = new byte[hbBytes.Length + 1 + ct.Length];
                Buffer.BlockCopy(hbBytes, 0, macInput, 0, hbBytes.Length);
                macInput[hbBytes.Length] = (byte)'|';
                Buffer.BlockCopy(ct, 0, macInput, hbBytes.Length + 1, ct.Length);
                byte[] expectTag = HMACSHA256.HashData(macKey, macInput);
                if (!CryptographicOperations.FixedTimeEquals(expectTag, tag)) return null;

                byte[] raw = StreamXor(encKey, nonce, ct);
                return Encoding.UTF8.GetString(raw);
            }
            catch { return null; }
        }
    }
}
