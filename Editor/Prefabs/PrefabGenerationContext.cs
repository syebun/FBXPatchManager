using System;
using System.Collections.Generic;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>1つの元Prefabを生成する間の状態。補正（IPrefabFixup）と検査（IReportCheck）が共有する。</summary>
    public sealed class PrefabGenerationContext
    {
        public PrefabGenerationRequest Request { get; }
        public string SourcePrefabPath { get; }
        public string DestinationPath { get; set; }
        public PrefabKind Kind { get; set; }

        /// <summary>元Prefabのパスから生成先のパスを決める（多段の各段の保存先に使う）。</summary>
        public Func<string, string> DestinationFor { get; set; }

        /// <summary>差し替え前のレンダラーの状態（ルートからの相対パス → 状態）。</summary>
        public Dictionary<string, RendererSnapshot> RenderersBefore { get; } = new Dictionary<string, RendererSnapshot>();

        /// <summary>補正が差し替え前に控えた情報（補正ごとにキーを決める）。</summary>
        public Dictionary<string, object> State { get; } = new Dictionary<string, object>();

        public PrefabGenerationContext(PrefabGenerationRequest request, string sourcePrefabPath)
        {
            Request = request;
            SourcePrefabPath = sourcePrefabPath;
        }

        /// <summary>差し替え前のレンダラーを控える。サービスが差し替えの直前に呼ぶ。</summary>
        public void CaptureRenderers(GameObject root)
        {
            RenderersBefore.Clear();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                RenderersBefore[HierarchyPaths.Of(renderer.transform, root.transform)] = RendererSnapshot.Of(renderer);
        }
    }

    /// <summary>レンダラーのメッシュとブレンドシェイプ・マテリアル枠の状態。</summary>
    public sealed class RendererSnapshot
    {
        public Mesh Mesh;
        public int SubMeshCount;
        public int MaterialCount;
        public List<string> BlendShapeNames = new List<string>();

        public static RendererSnapshot Of(Renderer renderer)
        {
            var mesh = MeshOf(renderer);
            var snapshot = new RendererSnapshot
            {
                Mesh = mesh,
                SubMeshCount = mesh != null ? mesh.subMeshCount : 0,
                MaterialCount = renderer.sharedMaterials.Length,
            };
            if (mesh != null)
                for (var i = 0; i < mesh.blendShapeCount; i++) snapshot.BlendShapeNames.Add(mesh.GetBlendShapeName(i));
            return snapshot;
        }

        public static Mesh MeshOf(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer smr) return smr.sharedMesh;
            var filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }
    }
}
