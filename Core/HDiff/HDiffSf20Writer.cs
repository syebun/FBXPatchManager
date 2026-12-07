using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Syebun.FbxPatchManager.Core.HPatch;

namespace Syebun.FbxPatchManager.Core.HDiff
{
    /// <summary>
    /// カバーの並びからHDIFFSF20の差分を書く（HDiffSf20Applier の逆）。
    /// 本体はステップの並び：[カバー領域の長さ, RLE領域の長さ, カバー領域, RLE領域, 各カバーの前の新データ]。
    /// 新データの最後はファイル末尾の長さ0のカバーの手前の隙間として書き（hdiffzと同じ）、本体全体をzstdで圧縮する。
    /// </summary>
    public static class HDiffSf20Writer
    {
        /// <summary>この長さ未満の0の連続は、値の連続に含めてしまう（区切りを書くより小さい）。</summary>
        const int MinZeroRun = 4;

        public static void Write(byte[] oldData, byte[] newData, IReadOnlyList<Cover> covers, HDiffCreateOptions options,
            Stream output, CancellationToken token, IProgress<float> compressProgress = null)
        {
            var split = Split(covers, Math.Max(1024, options.StepSize / 2));
            // 最後のカバーの後ろに新データが残るときは、ファイル末尾に長さ0のカバーを置き、残りをその手前の隙間として書く。
            // hpatchz（HDiffPatch）はカバーの後ろの残りを読まないため、hdiffzと同じくこの形にする必要がある。
            var lastNew = split.Count > 0 ? split[split.Count - 1].NewPos + split[split.Count - 1].Length : 0;
            var lastOld = split.Count > 0 ? split[split.Count - 1].OldPos + split[split.Count - 1].Length : 0;
            if (lastNew < newData.Length) split.Add(new Cover(lastOld, newData.Length, 0));
            var body = new MemoryStream();
            var stepMemSize = WriteBody(oldData, newData, split, options.StepSize, body, token);
            var uncompressed = body.ToArray();

            var compressType = "";
            var stored = uncompressed;
            if (options.ZstdLevel > 0 && uncompressed.Length > 0)
            {
                var compressed = Compress(uncompressed, options, compressProgress, token);
                if (compressed.Length < uncompressed.Length)
                {
                    compressType = "zstd";
                    stored = compressed;
                }
            }

            var header = new List<byte>(64);
            header.AddRange(Encoding.ASCII.GetBytes(HDiffSf20Header.Tag + "&" + compressType));
            header.Add(0);
            VarIntWriter.Write(header, (ulong)newData.Length);
            VarIntWriter.Write(header, (ulong)oldData.Length);
            VarIntWriter.Write(header, (ulong)split.Count);
            VarIntWriter.Write(header, (ulong)stepMemSize);
            VarIntWriter.Write(header, (ulong)uncompressed.Length);
            VarIntWriter.Write(header, compressType.Length > 0 ? (ulong)stored.Length : 0UL);
            output.Write(header.ToArray(), 0, header.Count);
            output.Write(stored, 0, stored.Length);
        }

        /// <summary>長いカバーを分け、1ステップのRLEが大きくなりすぎないようにする。</summary>
        static List<Cover> Split(IReadOnlyList<Cover> covers, long maxLength)
        {
            var result = new List<Cover>(covers.Count);
            foreach (var c in covers)
            {
                for (long done = 0; done < c.Length; done += maxLength)
                    result.Add(new Cover(c.OldPos + done, c.NewPos + done, Math.Min(maxLength, c.Length - done)));
            }
            return result;
        }

        /// <summary>本体を書き、ステップの最大サイズ（stepMemSize）を返す。</summary>
        static long WriteBody(byte[] oldData, byte[] newData, List<Cover> covers, int stepSize, Stream body, CancellationToken token)
        {
            long stepMemSize = 0;
            long lastOldEnd = 0, lastNewEnd = 0;
            var index = 0;
            var coverBuf = new List<byte>();
            var rle = new Rle0Encoder();

            while (index < covers.Count)
            {
                token.ThrowIfCancellationRequested();
                coverBuf.Clear();
                rle.Reset();
                var first = index;
                var stepNewStart = lastNewEnd;

                // ステップに入るカバーを決めながら、カバー領域とRLEを作る。
                while (index < covers.Count)
                {
                    var c = covers[index];
                    if (index > first && coverBuf.Count + rle.EstimatedSize + c.Length + 32 > stepSize) break;

                    if (c.OldPos >= lastOldEnd) VarIntWriter.WriteWithTag(coverBuf, (ulong)(c.OldPos - lastOldEnd), false);
                    else VarIntWriter.WriteWithTag(coverBuf, (ulong)(lastOldEnd - c.OldPos), true);
                    VarIntWriter.Write(coverBuf, (ulong)(c.NewPos - lastNewEnd));
                    VarIntWriter.Write(coverBuf, (ulong)c.Length);

                    for (long k = 0; k < c.Length; k++)
                        rle.Add((byte)(newData[c.NewPos + k] - oldData[c.OldPos + k]));

                    lastOldEnd = c.OldPos + c.Length;
                    lastNewEnd = c.NewPos + c.Length;
                    index++;
                }

                var rleBytes = rle.Finish();
                var head = new List<byte>(16);
                VarIntWriter.Write(head, (ulong)coverBuf.Count);
                VarIntWriter.Write(head, (ulong)rleBytes.Length);
                body.Write(head.ToArray(), 0, head.Count);
                body.Write(coverBuf.ToArray(), 0, coverBuf.Count);
                body.Write(rleBytes, 0, rleBytes.Length);
                stepMemSize = Math.Max(stepMemSize, coverBuf.Count + rleBytes.Length);

                // 各カバーの前の隙間（新データそのまま）。
                var gapStart = stepNewStart;
                for (var k = first; k < index; k++)
                {
                    var c = covers[k];
                    body.Write(newData, (int)gapStart, (int)(c.NewPos - gapStart));
                    gapStart = c.NewPos + c.Length;
                }
            }

            body.Write(newData, (int)lastNewEnd, (int)(newData.Length - lastNewEnd));
            return stepMemSize;
        }

        static byte[] Compress(byte[] data, HDiffCreateOptions options, IProgress<float> progress, CancellationToken token)
        {
            const int Chunk = 1 << 20;
            var result = new MemoryStream();
            using (var z = new ZstdSharp.CompressionStream(result, options.ZstdLevel, 0, true))
            {
                if (options.ZstdWindowLog > 0)
                    z.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_windowLog, options.ZstdWindowLog);
                for (var done = 0; done < data.Length; done += Chunk)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Report((float)done / data.Length);
                    z.Write(data, done, Math.Min(Chunk, data.Length - done));
                }
            }
            progress?.Report(1f);
            return result.ToArray();
        }

        /// <summary>rle0の符号化。「0の連続の長さ」と「値の列」を交互に、0の連続から書く。</summary>
        sealed class Rle0Encoder
        {
            readonly List<byte> _output = new List<byte>();
            readonly List<byte> _values = new List<byte>();
            long _zeros;
            bool _started;

            public int EstimatedSize => _output.Count + _values.Count + 16;

            public void Reset()
            {
                _output.Clear();
                _values.Clear();
                _zeros = 0;
                _started = false;
            }

            public void Add(byte value)
            {
                if (value == 0)
                {
                    _zeros++;
                    return;
                }
                if (_zeros > 0)
                {
                    if (_values.Count > 0 && _zeros < MinZeroRun)
                    {
                        // 短い0の連続は値として持つ。
                        for (var i = 0; i < _zeros; i++) _values.Add(0);
                    }
                    else
                    {
                        FlushValues();
                        VarIntWriter.Write(_output, (ulong)_zeros);
                        _started = true;
                    }
                    _zeros = 0;
                }
                else if (!_started)
                {
                    VarIntWriter.Write(_output, 0);
                    _started = true;
                }
                _values.Add(value);
            }

            /// <summary>値の列を書く（直前に0の連続を書いてあること）。</summary>
            void FlushValues()
            {
                if (_values.Count == 0) return;
                VarIntWriter.Write(_output, (ulong)_values.Count);
                _output.AddRange(_values);
                _values.Clear();
            }

            public byte[] Finish()
            {
                FlushValues();
                // 末尾の0は書かなくてよい（読む側は値が尽きた後の0の連続を読みに来るので、その長さだけ書く）。
                if (_zeros > 0) VarIntWriter.Write(_output, (ulong)_zeros);
                return _output.ToArray();
            }
        }
    }
}
