using System.Collections.Generic;
using Syebun.FbxPatchManager.Core;

namespace Syebun.FbxPatchManager.Targets
{
    /// <summary>ターゲット種別から扱いの実装を引くレジストリ。</summary>
    public sealed class TargetHandlerRegistry
    {
        readonly Dictionary<string, ITargetHandler> _handlers = new Dictionary<string, ITargetHandler>();

        public void Register(ITargetHandler handler)
        {
            if (!_handlers.ContainsKey(handler.Type)) _handlers.Add(handler.Type, handler);
        }

        public ITargetHandler Get(string type)
        {
            if (_handlers.TryGetValue(type ?? "", out var h)) return h;
            throw new FpmException(FpmErrorCode.E07ManifestInvalid, "unsupported target type: " + type);
        }

        public IEnumerable<string> Types => _handlers.Keys;
    }
}
