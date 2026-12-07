using System;
using System.Collections.Generic;
using System.Globalization;

namespace Syebun.FbxPatchManager.Core.HDiff
{
    /// <summary>内蔵の差分作成の設定。hdiffzの指定（-c-zstd-21-24 など）から作れる。</summary>
    public sealed class HDiffCreateOptions
    {
        /// <summary>zstdの圧縮レベル（1〜22）。0なら圧縮しない。</summary>
        public int ZstdLevel = 19;
        /// <summary>内蔵の差分作成で使う圧縮レベルの上限。</summary>
        public const int MaxZstdLevel = 19;
        /// <summary>zstdのウィンドウサイズ（2の累乗の指数）。0なら既定。</summary>
        public int ZstdWindowLog;
        /// <summary>1ステップ（カバー＋RLE）の目安のバイト数。適用側のメモリ使用量の上限になる。</summary>
        public int StepSize = 256 * 1024;
        /// <summary>一致とみなす最短の長さ（完全一致の部分）。</summary>
        public int MinMatch = 24;
        /// <summary>同じハッシュの候補を調べる最大数。</summary>
        public int MaxChain = 64;

        /// <summary>hdiffzのオプションから作る。-c-zstd-L[-W] で圧縮、-c- がなければ無圧縮。</summary>
        public static HDiffCreateOptions FromHDiffzOptions(IEnumerable<string> options)
        {
            var result = new HDiffCreateOptions { ZstdLevel = 0 };
            foreach (var o in options ?? Array.Empty<string>())
            {
                if (!o.StartsWith("-c-", StringComparison.Ordinal)) continue;
                var parts = o.Substring(3).Split('-');
                if (parts[0] != "zstd") throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, "unsupported compression: " + o);
                result.ZstdLevel = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) ? level : 19;
                if (parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var window)) result.ZstdWindowLog = window;
            }
            // 20以上（ultra）はC#の実装では非常に遅く、差分の大きさはほとんど変わらないため19までにする。
            result.ZstdLevel = Math.Max(0, Math.Min(MaxZstdLevel, result.ZstdLevel));
            if (result.ZstdWindowLog != 0) result.ZstdWindowLog = Math.Max(10, Math.Min(27, result.ZstdWindowLog));
            return result;
        }
    }
}
