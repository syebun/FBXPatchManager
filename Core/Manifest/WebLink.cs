using System;

namespace Syebun.FbxPatchManager.Core.Manifest
{
    /// <summary>
    /// マニフェストに書かれたWebのリンク（readmeUrlなど）の扱い。
    /// パッチは他人が作ったものなので、ブラウザで開くのは http / https の絶対URLだけにする
    /// （file: やアプリを起動するスキームは開かない）。
    /// </summary>
    public static class WebLink
    {
        /// <summary>開いてよいURLか（http / https の絶対URLで、ホストがある）。</summary>
        public static bool IsSafe(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            var trimmed = url.Trim();
            if (trimmed.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return false;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return false;
            return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && !string.IsNullOrEmpty(uri.Host);
        }

        /// <summary>開いてよいURLなら前後の空白を除いて返し、そうでなければnull。</summary>
        public static string Normalize(string url) => IsSafe(url) ? url.Trim() : null;
    }
}
