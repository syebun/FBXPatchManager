using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Syebun.FbxPatchManager.Core.Hashing
{
    /// <summary>SHA-256の計算。結果は小文字の16進数64桁。</summary>
    public static class Sha256Hasher
    {
        const int BufferSize = 1 << 16;

        public static string ComputeFile(string path, IProgress<float> progress = null, CancellationToken token = default)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
                    return Compute(stream, progress, token);
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
        }

        public static string Compute(Stream stream, IProgress<float> progress = null, CancellationToken token = default)
        {
            using (var sha = SHA256.Create())
            {
                var buffer = new byte[BufferSize];
                long total = stream.CanSeek ? stream.Length : -1, done = 0;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    if (total > 0 && progress != null) progress.Report((float)done / total);
                    token.ThrowIfCancellationRequested();
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return ToHex(sha.Hash);
            }
        }

        public static string ComputeBytes(byte[] data)
        {
            using (var sha = SHA256.Create()) return ToHex(sha.ComputeHash(data));
        }

        public static bool IsValidHex(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (var c in value)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        public static bool Equal(string a, string b) =>
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
