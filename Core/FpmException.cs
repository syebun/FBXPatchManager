using System;

namespace Syebun.FbxPatchManager.Core
{
    /// <summary>外部仕様書11章のエラーコード。</summary>
    public enum FpmErrorCode
    {
        /// <summary>どのベースにも一致するファイルがない。</summary>
        E01BaseNotFound,
        /// <summary>指定されたファイルがベースと一致しない。</summary>
        E02BaseMismatch,
        /// <summary>差分データが壊れている。</summary>
        E03DiffCorrupted,
        /// <summary>適用結果が期待値と一致しない。</summary>
        E04OutputMismatch,
        /// <summary>本ツールの版が古い。</summary>
        E05ToolTooOld,
        /// <summary>書き込みや読み込みに失敗した。</summary>
        E06FileAccess,
        /// <summary>マニフェストや差分の形式が不正、または未対応。</summary>
        E07ManifestInvalid,
        /// <summary>（配布者）ビルド時の試し当てで出力が一致しない、差分を作れない、または入力が不正。</summary>
        B01BuildVerifyFailed,
    }

    /// <summary>本ツールのすべての例外の基底。コードと詳細を持ち、画面の文言はEditor側で組み立てる。</summary>
    public class FpmException : Exception
    {
        public FpmErrorCode Code { get; }
        public string Detail { get; }

        public FpmException(FpmErrorCode code, string detail, Exception inner = null)
            : base(code + ": " + detail, inner)
        {
            Code = code;
            Detail = detail;
        }

        /// <summary>画面表示用の短いコード（E01など）。</summary>
        public string ShortCode => Code.ToString().Substring(0, 3);
    }
}
