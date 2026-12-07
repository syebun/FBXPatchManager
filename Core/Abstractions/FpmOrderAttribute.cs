using System;

namespace Syebun.FbxPatchManager.Core.Abstractions
{
    /// <summary>
    /// 拡張の並び順を指定する。値が小さいほど先に使われる。
    /// 同じキー（型タグ・圧縮方式名・ターゲット種別）を持つ実装が複数あるときは、値が小さいものが優先される。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class FpmOrderAttribute : Attribute
    {
        public int Order { get; }

        public FpmOrderAttribute(int order)
        {
            Order = order;
        }

        public static int Of(Type type)
        {
            var attr = (FpmOrderAttribute)GetCustomAttribute(type, typeof(FpmOrderAttribute));
            return attr?.Order ?? 0;
        }
    }
}
