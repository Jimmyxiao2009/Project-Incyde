using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;

namespace Incyde.Services.Online
{
    /// <summary>
    /// 网易云音乐 weapi / eapi 加密的 UWP 移植版。
    ///
    /// 设计要点（针对 min 10586 / C#6 / Lumia 950）：
    ///   - AES 用 WinRT 原生 SymmetricKeyAlgorithmProvider（AesCbcPkcs7 / AesEcbPkcs7），10586 上确定可用；
    ///   - RSA 用 System.Numerics.BigInteger 自算幂模（c = m^e mod n），
    ///     避开 WinRT AsymmetricKeyAlgorithmProvider 不支持 NoPadding 的坑；
    ///   - MD5 用 WinRT HashAlgorithmProvider。
    ///
    /// 不引用 netstandard2.0 的 NeteaseCloudMusicApi 库（会把最低版本顶到 16299，断掉手机端），
    /// 仅以其 Crypto.cs 为规格参考。公钥模数已从其 PEM 实解，见下方常量。
    /// </summary>
    internal static class NeteaseCrypto
    {
        private static readonly byte[] Iv = Encoding.ASCII.GetBytes("0102030405060708");
        private static readonly byte[] PresetKey = Encoding.ASCII.GetBytes("0CoJUm6Qyw8W8jud");
        private static readonly byte[] EapiKey = Encoding.ASCII.GetBytes("e82ckenh8dichen8");
        private const string Base62 = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

        // 从参考实现的 PEM 公钥实解得到（128 字节模数 + 指数 65537）
        private static readonly BigInteger RsaModulus = ParseHexBigEndian(
            "e0b509f6259df8642dbc35662901477df22677ec152b5ff68ace615bb7b725152b3ab17a876aea8a5aa76d2e417629ec4ee341f56135fccf695280104e0312ecbda92557c93870114af6c9d05c4f7f0c3685b7a46bee255932575cce10b424d813cfe4875d3e82047b97ddef52741d546b8e289dc6935b3ece0462db0a22b8e7");
        private static readonly BigInteger RsaExponent = ParseHexBigEndian("010001");

        /// <summary>
        /// weapi 加密：两层 AES-CBC（先 presetKey，再随机 secretKey）+ RSA(secretKey 反转)。
        /// 返回 params(base64) 与 encSecKey(hex)。
        /// </summary>
        public static Dictionary<string, string> Weapi(string jsonText)
        {
            byte[] secretKey = GenerateSecretKey();

            byte[] enc1 = AesCbc(Encoding.UTF8.GetBytes(jsonText), PresetKey, Iv);
            string b64First = Convert.ToBase64String(enc1);
            byte[] enc2 = AesCbc(Encoding.UTF8.GetBytes(b64First), secretKey, Iv);

            byte[] reversed = (byte[])secretKey.Clone();
            Array.Reverse(reversed);

            return new Dictionary<string, string>
            {
                { "params", Convert.ToBase64String(enc2) },
                { "encSecKey", RsaEncryptHex(reversed) }
            };
        }

        /// <summary>
        /// eapi 加密：AES-ECB(eapiKey)，data = url-36cd479b6b5-text-36cd479b6b5-md5(...)。
        /// 返回 params(hex 大写)。
        /// </summary>
        public static Dictionary<string, string> Eapi(string url, string jsonText)
        {
            string message = "nobody" + url + "use" + jsonText + "md5forencrypt";
            string digest = Md5Hex(Encoding.UTF8.GetBytes(message));
            string data = url + "-36cd479b6b5-" + jsonText + "-36cd479b6b5-" + digest;
            byte[] enc = AesEcb(Encoding.UTF8.GetBytes(data), EapiKey);
            return new Dictionary<string, string>
            {
                { "params", ToHexUpper(enc) }
            };
        }

        // ---- AES (WinRT) ----

        private static byte[] AesCbc(byte[] data, byte[] key, byte[] iv)
        {
            var provider = SymmetricKeyAlgorithmProvider.OpenAlgorithm(SymmetricAlgorithmNames.AesCbcPkcs7);
            var symKey = provider.CreateSymmetricKey(CryptographicBuffer.CreateFromByteArray(key));
            var encrypted = CryptographicEngine.Encrypt(
                symKey,
                CryptographicBuffer.CreateFromByteArray(data),
                CryptographicBuffer.CreateFromByteArray(iv));
            byte[] result;
            CryptographicBuffer.CopyToByteArray(encrypted, out result);
            return result;
        }

        private static byte[] AesEcb(byte[] data, byte[] key)
        {
            var provider = SymmetricKeyAlgorithmProvider.OpenAlgorithm(SymmetricAlgorithmNames.AesEcbPkcs7);
            var symKey = provider.CreateSymmetricKey(CryptographicBuffer.CreateFromByteArray(key));
            var encrypted = CryptographicEngine.Encrypt(
                symKey,
                CryptographicBuffer.CreateFromByteArray(data),
                null); // ECB 无 IV
            byte[] result;
            CryptographicBuffer.CopyToByteArray(encrypted, out result);
            return result;
        }

        // ---- MD5 (WinRT) ----

        private static string Md5Hex(byte[] data)
        {
            var provider = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Md5);
            var hashed = provider.HashData(CryptographicBuffer.CreateFromByteArray(data));
            byte[] result;
            CryptographicBuffer.CopyToByteArray(hashed, out result);
            return ToHexLower(result);
        }

        // ---- RSA (BigInteger 幂模，无填充) ----

        private static string RsaEncryptHex(byte[] bigEndianData)
        {
            BigInteger m = ToPositiveBigIntegerBigEndian(bigEndianData);
            BigInteger c = BigInteger.ModPow(m, RsaExponent, RsaModulus);
            return ToFixedHexBigEndian(c, 256); // 128 字节定长，左补零
        }

        // ---- 工具 ----

        private static byte[] GenerateSecretKey()
        {
            var randomBuffer = CryptographicBuffer.GenerateRandom(16u);
            byte[] raw;
            CryptographicBuffer.CopyToByteArray(randomBuffer, out raw);
            var key = new byte[16];
            for (int i = 0; i < 16; i++)
                key[i] = (byte)Base62[raw[i] % 62];
            return key;
        }

        private static BigInteger ParseHexBigEndian(string hex)
        {
            int n = hex.Length / 2;
            var le = new byte[n + 1]; // 末位保持 0 → 正数
            for (int i = 0; i < n; i++)
            {
                byte b = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                le[n - 1 - i] = b;
            }
            return new BigInteger(le);
        }

        private static BigInteger ToPositiveBigIntegerBigEndian(byte[] bigEndian)
        {
            var le = new byte[bigEndian.Length + 1];
            for (int i = 0; i < bigEndian.Length; i++)
                le[bigEndian.Length - 1 - i] = bigEndian[i];
            return new BigInteger(le); // 末位 0 → 正数
        }

        private static string ToFixedHexBigEndian(BigInteger value, int hexLen)
        {
            byte[] le = value.ToByteArray(); // 小端，可能含末尾符号 0
            int start = le.Length - 1;
            while (start > 0 && le[start] == 0) start--;
            var sb = new StringBuilder();
            for (int i = start; i >= 0; i--)
                sb.Append(le[i].ToString("x2"));
            string hex = sb.ToString();
            if (hex.Length < hexLen)
                hex = new string('0', hexLen - hex.Length) + hex;
            return hex;
        }

        private static string ToHexLower(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            foreach (var b in data)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private static string ToHexUpper(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            foreach (var b in data)
                sb.Append(b.ToString("X2"));
            return sb.ToString();
        }
    }
}
