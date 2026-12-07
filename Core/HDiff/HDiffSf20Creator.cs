using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Syebun.FbxPatchManager.Core.HDiff
{
    /// <summary>
    /// HDIFFSF20の差分をC#だけで作る（hdiffz.dllがなくても配布用の差分を作れるようにするため）。
    /// 出力はHDiffPatchのhpatchz（COCOTools）でもそのまま当てられる。
    /// hdiffzほど小さくはならないことがあるが、FBXのように「一部の値だけ変わったデータ」では近い大きさになる。
    /// </summary>
    public static class HDiffSf20Creator
    {
        public static void Create(byte[] oldData, byte[] newData, Stream output, HDiffCreateOptions options,
            IProgress<float> progress = null, CancellationToken token = default(CancellationToken))
        {
            if (oldData == null) throw new ArgumentNullException(nameof(oldData));
            if (newData == null) throw new ArgumentNullException(nameof(newData));
            options = options ?? new HDiffCreateOptions();
            // 進み具合は「一致の探索」を前半、「圧縮」を後半として返す。
            var find = progress == null ? null : new Phase(progress, 0f, 0.5f);
            var compress = progress == null ? null : new Phase(progress, 0.5f, 0.5f);
            var covers = DiffMatcher.Find(oldData, newData, options, find, token);
            HDiffSf20Writer.Write(oldData, newData, covers, options, output, token, compress);
        }

        sealed class Phase : IProgress<float>
        {
            readonly IProgress<float> _target;
            readonly float _start;
            readonly float _size;

            public Phase(IProgress<float> target, float start, float size)
            {
                _target = target;
                _start = start;
                _size = size;
            }

            public void Report(float value) => _target.Report(_start + _size * value);
        }

        public static byte[] Create(byte[] oldData, byte[] newData, HDiffCreateOptions options = null)
        {
            var s = new MemoryStream();
            Create(oldData, newData, s, options);
            return s.ToArray();
        }

        public static void CreateFile(string oldPath, string newPath, string outPath, IEnumerable<string> hdiffzOptions,
            IProgress<float> progress = null, CancellationToken token = default(CancellationToken))
        {
            var options = HDiffCreateOptions.FromHDiffzOptions(hdiffzOptions);
            var oldData = File.ReadAllBytes(oldPath);
            var newData = File.ReadAllBytes(newPath);
            var temp = outPath + ".tmp";
            using (var s = new FileStream(temp, FileMode.Create, FileAccess.Write))
                Create(oldData, newData, s, options, progress, token);
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(temp, outPath);
        }
    }
}
