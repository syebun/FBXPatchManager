using System;
using System.IO;
using System.Threading;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Compression;

namespace Syebun.FbxPatchManager.Core.HPatch
{
    /// <summary>
    /// HDIFFSF20の差分を適用する（HDiffPatch patch.c の patch_single_stream_diff 相当）。
    ///
    /// 差分本体（展開後）はステップの並びで、各ステップは次の形をとる。
    ///   bufCover_size, bufRle_size（可変長整数）
    ///   カバー領域 bufCover_size バイト / RLE領域 bufRle_size バイト
    /// カバーを順に処理し、カバーの前の隙間は差分本体から新データを直接コピーし、
    /// カバーの範囲は旧データにRLEの値を加算して作る。最後のカバーの後ろは新データの残りをコピーする。
    /// </summary>
    [FpmOrder(0)]
    public sealed class HDiffSf20Applier : IDiffApplier
    {
        const int BufferSize = 1 << 16;
        const int ProgressInterval = 256;

        public string TypeTag => HDiffSf20Header.Tag;

        public void Apply(Stream oldData, Stream diff, Stream output, DecompressorRegistry decompressors,
            IProgress<float> progress, CancellationToken token)
        {
            var header = HDiffSf20Header.Read(diff);
            if ((ulong)oldData.Length != header.OldDataSize)
                throw new FpmException(FpmErrorCode.E02BaseMismatch,
                    $"base size {oldData.Length} does not match diff ({header.OldDataSize})");

            var stored = new SubStream(diff, header.DataOffset, (long)header.StoredDataSize);
            using (var body = header.CompressedSize > 0 ? decompressors.Get(header.CompressType).Open(stored) : stored)
            {
                Run(header, oldData, body, output, progress, token);
                if (body.ReadByte() != -1)
                    throw new FpmException(FpmErrorCode.E03DiffCorrupted, "diff has trailing data");
            }
            progress?.Report(1f);
        }

        static void Run(HDiffSf20Header header, Stream oldData, Stream body, Stream output,
            IProgress<float> progress, CancellationToken token)
        {
            var buffer = new byte[BufferSize];
            var newSize = (long)header.NewDataSize;
            var oldSize = (long)header.OldDataSize;
            var coversLeft = header.CoverCount;
            long lastOldEnd = 0, lastNewEnd = 0;
            var counter = 0;

            while (coversLeft > 0)
            {
                var coverBufSize = VarInt.Read(body);
                var rleBufSize = VarInt.Read(body);
                if (coverBufSize + rleBufSize > header.StepMemSize + 1024)
                    throw new FpmException(FpmErrorCode.E03DiffCorrupted, "step size exceeds stepMemSize");

                var step = ReadExact(body, (int)(coverBufSize + rleBufSize));
                var coverEnd = (int)coverBufSize;
                var position = 0;
                var rle = new Rle0Decoder(step, coverEnd, step.Length);

                while (position < coverEnd && coversLeft > 0)
                {
                    var oldDelta = (long)VarInt.ReadWithTag(step, ref position, coverEnd, 1, out var sign);
                    var oldPos = sign != 0 ? lastOldEnd - oldDelta : lastOldEnd + oldDelta;
                    var newPos = lastNewEnd + (long)VarInt.Read(step, ref position, coverEnd);
                    var length = (long)VarInt.Read(step, ref position, coverEnd);

                    if (oldPos < 0 || length < 0 || oldPos + length > oldSize || newPos < lastNewEnd || newPos + length > newSize)
                        throw new FpmException(FpmErrorCode.E03DiffCorrupted, "cover is out of range");

                    CopyExact(body, output, newPos - lastNewEnd, buffer);
                    coversLeft--;

                    if (length > 0)
                    {
                        oldData.Position = oldPos;
                        var remaining = length;
                        while (remaining > 0)
                        {
                            var n = (int)Math.Min(remaining, buffer.Length);
                            ReadExact(oldData, buffer, n);
                            rle.Add(buffer, 0, n);
                            output.Write(buffer, 0, n);
                            remaining -= n;
                        }
                    }

                    lastOldEnd = oldPos + length;
                    lastNewEnd = newPos + length;

                    if (++counter % ProgressInterval == 0)
                    {
                        token.ThrowIfCancellationRequested();
                        progress?.Report(newSize == 0 ? 1f : (float)lastNewEnd / newSize);
                    }
                }
            }

            CopyExact(body, output, newSize - lastNewEnd, buffer);
        }

        static byte[] ReadExact(Stream s, int count)
        {
            var data = new byte[count];
            ReadExact(s, data, count);
            return data;
        }

        static void ReadExact(Stream s, byte[] buffer, int count)
        {
            var read = 0;
            while (read < count)
            {
                var n = s.Read(buffer, read, count - read);
                if (n <= 0) throw new FpmException(FpmErrorCode.E03DiffCorrupted, "unexpected end of diff data");
                read += n;
            }
        }

        static void CopyExact(Stream source, Stream destination, long count, byte[] buffer)
        {
            while (count > 0)
            {
                var n = (int)Math.Min(count, buffer.Length);
                ReadExact(source, buffer, n);
                destination.Write(buffer, 0, n);
                count -= n;
            }
        }
    }
}
