using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UsagePeek
{
    internal static class ExecutableIntegrity
    {
        public static Task<string> ComputeSha256Async(string path, CancellationToken cancellation)
        {
            return Task.Run(delegate
            {
                string hash = ComputeSha256(path);
                cancellation.ThrowIfCancellationRequested();
                return hash;
            }, cancellation);
        }

        public static string ComputeSha256(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("文件路径不能为空。", "path");
            }

            using (FileStream stream = new FileStream(
                path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (SHA256 algorithm = SHA256.Create())
            {
                return ToHex(algorithm.ComputeHash(stream));
            }
        }

        public static string ComputeSha256(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            using (SHA256 algorithm = SHA256.Create())
            {
                return ToHex(algorithm.ComputeHash(bytes));
            }
        }

        public static string NormalizeSha256(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            string result = value.Replace(" ", string.Empty)
                .Replace("-", string.Empty).Trim().ToUpperInvariant();
            if (result.Length != 64)
            {
                return null;
            }

            foreach (char character in result)
            {
                if (!Uri.IsHexDigit(character))
                {
                    return null;
                }
            }
            return result;
        }

        private static string ToHex(byte[] hash)
        {
            StringBuilder builder = new StringBuilder(hash.Length * 2);
            foreach (byte value in hash)
            {
                builder.Append(value.ToString("X2",
                    CultureInfo.InvariantCulture));
            }
            return builder.ToString();
        }
    }
}
