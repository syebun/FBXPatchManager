using UnityEngine;

namespace Syebun.FbxPatchManager.VRChat
{
    /// <summary>
    /// VRChat SDKのコンポーネントを型名で探す。SDKのDLLを直接参照しないことで、SDKの版が変わっても
    /// コンパイルが壊れないようにする（値はSerializedObjectで読み書きする）。
    /// </summary>
    static class VrcComponents
    {
        public const string AvatarDescriptor = "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor";
        public const string PipelineManager = "VRC.Core.PipelineManager";

        public static Component Find(GameObject root, string fullTypeName)
        {
            foreach (var c in root.GetComponents<Component>())
                if (c != null && c.GetType().FullName == fullTypeName) return c;
            return null;
        }

        public static Component[] FindAll(GameObject root, string fullTypeName)
        {
            var list = new System.Collections.Generic.List<Component>();
            foreach (var c in root.GetComponentsInChildren<Component>(true))
                if (c != null && c.GetType().FullName == fullTypeName) list.Add(c);
            return list.ToArray();
        }
    }
}
