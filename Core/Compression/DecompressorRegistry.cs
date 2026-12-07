using System.Collections.Generic;
using Syebun.FbxPatchManager.Core.Abstractions;

namespace Syebun.FbxPatchManager.Core.Compression
{
    /// <summary>圧縮方式名から展開の実装を引くレジストリ。</summary>
    public sealed class DecompressorRegistry
    {
        readonly Dictionary<string, IDecompressor> _decompressors = new Dictionary<string, IDecompressor>();

        /// <summary>登録する。同じ名前がすでにあれば何もしない（先に登録したものが優先）。</summary>
        public void Register(IDecompressor decompressor)
        {
            if (!_decompressors.ContainsKey(decompressor.Name)) _decompressors.Add(decompressor.Name, decompressor);
        }

        public IDecompressor Get(string name)
        {
            if (_decompressors.TryGetValue(name ?? "", out var d)) return d;
            throw new FpmException(FpmErrorCode.E07ManifestInvalid, "unsupported compress type: " + name);
        }

        public IEnumerable<string> Names => _decompressors.Keys;

        public static DecompressorRegistry CreateDefault()
        {
            var registry = new DecompressorRegistry();
            registry.Register(new ZstdDecompressor());
            registry.Register(new NoneDecompressor());
            return registry;
        }
    }
}
