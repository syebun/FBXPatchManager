using System.Collections.Generic;
using System.Threading;

namespace Syebun.FbxPatchManager.Creator.DiffCreation
{
    /// <summary>
    /// 差分の作成（内部設計書9.1）。hdiffz.dllを呼ぶ実装と、C#で作る内蔵の実装がある。
    /// 自前でビルドしたDLLなどに替えるときは、この実装を足して[FpmOrder]を小さくする。
    /// </summary>
    public interface IDiffCreator
    {
        string Name { get; }

        /// <summary>この環境で使えるか。使えなければ理由を返す。</summary>
        bool IsAvailable(out string reason);

        /// <summary>oldPathからnewPathへの差分をoutPathに書く。失敗したらFpmException（B01）。</summary>
        void Create(string oldPath, string newPath, string outPath, IReadOnlyList<string> options, CancellationToken token);
    }
}
