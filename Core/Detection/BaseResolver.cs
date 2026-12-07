using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Core.Detection
{
    public enum MatchKind
    {
        /// <summary>いずれかのベースと一致（未適用）。</summary>
        Base,
        /// <summary>この版の出力と一致（適用済み）。</summary>
        CurrentOutput,
        /// <summary>historyにある旧版の出力と一致（更新あり）。</summary>
        HistoryOutput,
    }

    /// <summary>ハッシュが既知の値と一致したファイル。</summary>
    public sealed class FileMatch
    {
        public CatalogFile File { get; }
        public string Sha256 { get; }
        public MatchKind Kind { get; }
        /// <summary>このファイルを元に当てられる差分（ない場合はnull）。</summary>
        public PatchBase Base { get; }
        public string HistoryVersion { get; }
        /// <summary>hintsのパスやファイル名と一致した候補か。</summary>
        public bool MatchedByHint { get; }

        public FileMatch(CatalogFile file, string sha256, MatchKind kind, PatchBase patchBase, string historyVersion, bool matchedByHint)
        {
            File = file;
            Sha256 = sha256;
            Kind = kind;
            Base = patchBase;
            HistoryVersion = historyVersion;
            MatchedByHint = matchedByHint;
        }
    }

    public sealed class TargetDetection
    {
        public PatchTarget Target { get; }
        public IReadOnlyList<FileMatch> Matches { get; }
        public int HashedFileCount { get; }

        public TargetDetection(PatchTarget target, IReadOnlyList<FileMatch> matches, int hashedFileCount)
        {
            Target = target;
            Matches = matches;
            HashedFileCount = hashedFileCount;
        }
    }

    /// <summary>
    /// ベースや出力と一致するファイルを探す（外部仕様書5.4）。
    /// ハッシュを計算するのは、hintsのパス・ファイル名が一致したものと、既知のサイズと一致したものだけ。
    /// </summary>
    public sealed class BaseResolver
    {
        readonly IFileCatalog _catalog;
        readonly IHashProvider _hasher;

        public BaseResolver(IFileCatalog catalog, IHashProvider hasher)
        {
            _catalog = catalog;
            _hasher = hasher;
        }

        public TargetDetection Detect(PatchManifest manifest, PatchTarget target, IReadOnlyCollection<string> extensions,
            IEnumerable<string> additionalPaths = null)
        {
            var knownSizes = new HashSet<long>();
            var hintPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hintNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var b in target.Bases)
            {
                if (b.Size > 0) knownSizes.Add(b.Size);
                if (!string.IsNullOrEmpty(b.Hints?.Path)) hintPaths.Add(b.Hints.Path);
                if (!string.IsNullOrEmpty(b.Hints?.FileName)) hintNames.Add(b.Hints.FileName);
            }
            if (target.Output != null)
            {
                if (target.Output.Size > 0) knownSizes.Add(target.Output.Size);
                if (!string.IsNullOrEmpty(target.Output.FileName)) hintNames.Add(target.Output.FileName);
            }
            if (manifest.History != null)
                foreach (var h in manifest.History.Where(h => h.OutputSize > 0))
                    knownSizes.Add(h.OutputSize);

            var candidates = new Dictionary<string, (CatalogFile file, bool hint)>(StringComparer.OrdinalIgnoreCase);
            void AddCandidate(CatalogFile f, bool hint)
            {
                if (f == null) return;
                if (candidates.TryGetValue(f.AssetPath, out var existing)) candidates[f.AssetPath] = (f, existing.hint || hint);
                else candidates.Add(f.AssetPath, (f, hint));
            }

            foreach (var p in hintPaths) AddCandidate(_catalog.Find(p), true);
            if (additionalPaths != null)
                foreach (var p in additionalPaths) AddCandidate(_catalog.Find(p), false);
            foreach (var f in _catalog.Enumerate(extensions))
            {
                if (hintNames.Contains(f.FileName)) AddCandidate(f, true);
                else if (knownSizes.Contains(f.Size)) AddCandidate(f, false);
            }

            var matches = new List<FileMatch>();
            foreach (var (file, hint) in candidates.Values)
            {
                var sha = _hasher.GetSha256(file);
                var match = Classify(manifest, target, file, sha, hint);
                if (match != null) matches.Add(match);
            }

            // hintsに一致したもの、Base、CurrentOutputの順に並べる（画面でよく使う順）。
            matches.Sort((a, b) =>
            {
                var c = b.MatchedByHint.CompareTo(a.MatchedByHint);
                return c != 0 ? c : string.CompareOrdinal(a.File.AssetPath, b.File.AssetPath);
            });
            return new TargetDetection(target, matches, candidates.Count);
        }

        /// <summary>ハッシュから種類を判定する。どれにも当たらなければnull。</summary>
        public static FileMatch Classify(PatchManifest manifest, PatchTarget target, CatalogFile file, string sha, bool hint)
        {
            var patchBase = target.Bases.FirstOrDefault(b => Sha256Hasher.Equal(b.Sha256, sha));
            if (target.Output != null && Sha256Hasher.Equal(target.Output.Sha256, sha))
                return new FileMatch(file, sha, MatchKind.CurrentOutput, patchBase, manifest.Version, hint);
            var history = manifest.History?.FirstOrDefault(h => Sha256Hasher.Equal(h.OutputSha256, sha));
            if (history != null)
                return new FileMatch(file, sha, MatchKind.HistoryOutput, patchBase, history.Version, hint);
            if (patchBase != null)
                return new FileMatch(file, sha, MatchKind.Base, patchBase, null, hint);
            return null;
        }
    }
}
