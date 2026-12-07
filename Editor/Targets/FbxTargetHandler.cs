using System.Collections.Generic;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Targets
{
    [FpmOrder(0)]
    public sealed class FbxTargetHandler : TargetHandlerBase
    {
        static readonly string[] Extensions = { ".fbx" };

        public override string Type => TargetTypes.Fbx;
        public override bool SupportsPrefabGeneration => true;
        public override IReadOnlyCollection<string> GetCandidateExtensions(PatchTarget target) => Extensions;
    }
}
