using System;
using System.IO;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core.Compression;
using Syebun.FbxPatchManager.Core.HDiff;
using Syebun.FbxPatchManager.Core.HPatch;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>内蔵の差分作成：作った差分を本ツールの適用処理で当て、元に戻るかを確かめる。</summary>
    public class HDiffSf20CreatorTests
    {
        static byte[] Apply(byte[] oldData, byte[] diff)
        {
            var output = new MemoryStream();
            new HDiffSf20Applier().Apply(new MemoryStream(oldData), new MemoryStream(diff), output,
                DecompressorRegistry.CreateDefault(), null, default);
            return output.ToArray();
        }

        static byte[] Random(int size, int seed)
        {
            var data = new byte[size];
            new Random(seed).NextBytes(data);
            return data;
        }

        static void RoundTrip(byte[] oldData, byte[] newData, int zstdLevel = 3, int stepSize = 256 * 1024)
        {
            var options = new HDiffCreateOptions { ZstdLevel = zstdLevel, StepSize = stepSize };
            var diff = HDiffSf20Creator.Create(oldData, newData, options);
            CollectionAssert.AreEqual(newData, Apply(oldData, diff));
        }

        [Test]
        public void Identical() => RoundTrip(Random(100000, 1), Random(100000, 1));

        [Test]
        public void Unrelated() => RoundTrip(Random(50000, 1), Random(60000, 2));

        [Test]
        public void Empty()
        {
            RoundTrip(new byte[0], new byte[0]);
            RoundTrip(Random(1000, 1), new byte[0]);
            RoundTrip(new byte[0], Random(1000, 1));
            RoundTrip(new byte[5], new byte[7]);
        }

        [Test]
        public void InsertDeleteAndMutate([Values(0, 3)] int level)
        {
            var old = Random(300000, 3);
            var ms = new MemoryStream();
            ms.Write(Random(77, 9), 0, 77);                 // 先頭に挿入
            ms.Write(old, 0, 100000);
            ms.Write(old, 120000, 80000);                     // 途中を削除
            ms.Write(old, 250000, 50000);                     // 後ろの部分を前へ
            ms.Write(old, 200000, 50000);
            ms.Write(Random(1000, 10), 0, 1000);              // 末尾に追加
            var data = ms.ToArray();
            var rnd = new Random(4);
            for (var i = 0; i < 2000; i++) data[rnd.Next(data.Length)] += (byte)rnd.Next(1, 4); // ところどころ変える
            RoundTrip(old, data, level);
            RoundTrip(old, data, level, 4096);                // ステップを細かく分ける
        }

        [Test]
        public void SmallChangesMakeSmallDiff()
        {
            var old = Random(1 << 20, 5);
            var data = (byte[])old.Clone();
            for (var i = 0; i < data.Length; i += 4096) data[i] ^= 0x5A;
            var diff = HDiffSf20Creator.Create(old, data, new HDiffCreateOptions { ZstdLevel = 3 });
            CollectionAssert.AreEqual(data, Apply(old, diff));
            Assert.Less(diff.Length, 4096, "diff should be far smaller than the file");
        }

        [Test]
        public void RepetitiveData()
        {
            var old = new byte[200000];
            for (var i = 0; i < old.Length; i++) old[i] = (byte)(i % 7 == 0 ? 1 : 0);
            var data = new byte[250000];
            for (var i = 0; i < data.Length; i++) data[i] = (byte)(i % 5 == 0 ? 2 : 0);
            RoundTrip(old, data);
        }

        [Test]
        public void HeaderMatchesHDiffzOptions()
        {
            // 圧縮が効くよう、元にない繰り返しのデータを足す（差分本体が小さすぎると無圧縮のほうが小さくなる）。
            var old = Random(100000, 6);
            var data = new byte[old.Length + 20000];
            Array.Copy(old, data, old.Length);
            for (var i = old.Length; i < data.Length; i++) data[i] = (byte)"FBXPatch"[i % 8];
            data[500]++;
            var diff = HDiffSf20Creator.Create(old, data, HDiffCreateOptions.FromHDiffzOptions(new[] { "-m-6", "-SD", "-c-zstd-21-24" }));
            var header = HDiffSf20Header.Read(new MemoryStream(diff));
            Assert.AreEqual("zstd", header.CompressType);
            Assert.AreEqual((ulong)old.Length, header.OldDataSize);
            Assert.AreEqual((ulong)data.Length, header.NewDataSize);
            CollectionAssert.AreEqual(data, Apply(old, diff));

            var plain = HDiffSf20Creator.Create(old, data, HDiffCreateOptions.FromHDiffzOptions(new[] { "-SD" }));
            Assert.AreEqual("", HDiffSf20Header.Read(new MemoryStream(plain)).CompressType);
            CollectionAssert.AreEqual(data, Apply(old, plain));
        }

        [Test]
        public void VarIntWriter_RoundTrips([Values(0UL, 1UL, 63UL, 64UL, 127UL, 128UL, 8191UL, 8192UL, 1UL << 40, 1UL << 56)] ulong value)
        {
            var list = new System.Collections.Generic.List<byte>();
            VarIntWriter.Write(list, value);
            var pos = 0;
            Assert.AreEqual(value, VarInt.Read(list.ToArray(), ref pos, list.Count));
            Assert.AreEqual(list.Count, pos);

            foreach (var tag in new[] { false, true })
            {
                list.Clear();
                VarIntWriter.WriteWithTag(list, value, tag);
                pos = 0;
                Assert.AreEqual(value, VarInt.ReadWithTag(list.ToArray(), ref pos, list.Count, 1, out var t));
                Assert.AreEqual(tag ? 1u : 0u, t);
                Assert.AreEqual(list.Count, pos);
            }
        }

        /// <summary>hpatchzはカバーの後ろの残りを読まないため、最後のカバーは新データの末尾で終わっていること。</summary>
        [Test]
        public void LastCoverEndsAtNewSize()
        {
            var old = Random(50000, 7);
            var data = new byte[60000];
            Array.Copy(old, data, 40000);
            Array.Copy(Random(20000, 8), 0, data, 40000, 20000);   // 末尾は元にないデータ
            foreach (var d in new[] { data, Random(30000, 9), new byte[10] })
            {
                var diff = HDiffSf20Creator.Create(old, d, new HDiffCreateOptions { ZstdLevel = 0, StepSize = 4096 });
                Assert.AreEqual(d.Length, LastCoverEnd(diff), "last cover end");
                CollectionAssert.AreEqual(d, Apply(old, diff));
            }
        }

        /// <summary>無圧縮の差分を読み、最後のカバーの終わり（新データ上の位置）を返す。</summary>
        static long LastCoverEnd(byte[] diff)
        {
            var header = HDiffSf20Header.Read(new MemoryStream(diff));
            var pos = (int)header.DataOffset;
            var covers = header.CoverCount;
            long lastOld = 0, lastNew = 0;
            while (covers > 0)
            {
                var coverSize = (int)VarInt.Read(diff, ref pos, diff.Length);
                var rleSize = (int)VarInt.Read(diff, ref pos, diff.Length);
                var c = pos;
                var end = pos + coverSize;
                long gaps = 0;
                while (c < end && covers > 0)
                {
                    var delta = (long)VarInt.ReadWithTag(diff, ref c, end, 1, out var sign);
                    var oldPos = sign != 0 ? lastOld - delta : lastOld + delta;
                    var newPos = lastNew + (long)VarInt.Read(diff, ref c, end);
                    var length = (long)VarInt.Read(diff, ref c, end);
                    gaps += newPos - lastNew;
                    lastOld = oldPos + length;
                    lastNew = newPos + length;
                    covers--;
                }
                pos = end + rleSize + (int)gaps;
            }
            return lastNew;
        }
    }
}
