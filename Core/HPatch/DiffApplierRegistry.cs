using System.Collections.Generic;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.ImageDiff;

namespace Syebun.FbxPatchManager.Core.HPatch
{
    /// <summary>型タグから差分適用の実装を引くレジストリ。</summary>
    public sealed class DiffApplierRegistry
    {
        readonly Dictionary<string, IDiffApplier> _appliers = new Dictionary<string, IDiffApplier>();

        /// <summary>登録する。同じ型タグがすでにあれば何もしない（先に登録したものが優先）。</summary>
        public void Register(IDiffApplier applier)
        {
            if (!_appliers.ContainsKey(applier.TypeTag)) _appliers.Add(applier.TypeTag, applier);
        }

        public IDiffApplier Get(string typeTag)
        {
            if (_appliers.TryGetValue(typeTag, out var applier)) return applier;
            throw new FpmException(FpmErrorCode.E07ManifestInvalid, "unsupported diff type: " + typeTag);
        }

        public IEnumerable<string> TypeTags => _appliers.Keys;

        /// <summary>組み込みの実装だけを登録したレジストリ。</summary>
        public static DiffApplierRegistry CreateDefault()
        {
            var registry = new DiffApplierRegistry();
            registry.Register(new HDiffSf20Applier());
            registry.Register(new ImageDiffApplier());
            return registry;
        }
    }
}
