using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;
using Syebun.FbxPatchManager.Core.ImageDiff;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>画像専用の差分：作った差分を適用処理で当て、書き直した改変画像とバイト列まで一致するかを確かめる。</summary>
    public class ImageDiffTests
    {
        static byte[] Write(PngImage image)
        {
            var output = new MemoryStream();
            PngWriter.Write(image, output);
            return output.ToArray();
        }

        static byte[] Create(byte[] basePng, PngImage modified)
        {
            var output = new MemoryStream();
            using (var original = PngReader.Read(basePng)) ImageDiffCreator.Create(original, modified, output);
            return output.ToArray();
        }

        static byte[] Apply(byte[] basePng, byte[] diff, IProgress<float> progress = null, CancellationToken token = default)
        {
            var output = new MemoryStream();
            PatchEngine.CreateDefault().Apply(new MemoryStream(basePng), new MemoryStream(diff), output, progress, token);
            return output.ToArray();
        }

        /// <summary>差分を作って当て、出力が期待どおりかを確かめる。戻り値は差分。</summary>
        static byte[] RoundTrip(byte[] basePng, byte[] modifiedPng)
        {
            using (var modified = PngReader.Read(modifiedPng))
            {
                var diff = Create(basePng, modified);
                CollectionAssert.AreEqual(Write(modified), Apply(basePng, diff));
                return diff;
            }
        }

        /// <summary>模様のある元画像。</summary>
        static int Pattern(int x, int y, int c) => c == 3 ? 255 - x / 8 : (x * 3 + y * (c + 1) + (x ^ y) % 9) & 255;

        static readonly int[] Types = { TestPng.Gray, TestPng.Rgb, TestPng.GrayAlpha, TestPng.Rgba };

        [Test]
        public void BetweenEveryColorType([ValueSource(nameof(Types))] int from, [ValueSource(nameof(Types))] int to)
        {
            var basePng = TestPng.Encode(67, 45, from, 8, Pattern);
            RoundTrip(basePng, TestPng.Encode(67, 45, to, 8, (x, y, c) => x > 20 && x < 50 && y > 10 ? Pattern(x, y, c) + 40 : Pattern(x, y, c)));
        }

        [Test]
        public void TypicalEdits()
        {
            const int w = 160, h = 120;
            var random = new Random(3);
            var noise = Enumerable.Range(0, w * h * 4).Select(_ => random.Next(256)).ToArray();
            var basePng = TestPng.Encode(w, h, TestPng.Rgba, 8, Pattern);
            var edits = new Func<int, int, int, int>[]
            {
                (x, y, c) => 255 - Pattern(x, y, c),                                                          // 全体の色変更
                (x, y, c) => c == 3 ? Pattern(x, y, c) : Pattern(x, y, c) * (200 + x / 4) / 255,              // なめらかな影
                (x, y, c) => (x - 80) * (x - 80) + (y - 60) * (y - 60) < 900 ? noise[(y * w + x) * 4 + c] : Pattern(x, y, c), // 新しい絵
                (x, y, c) => c == 3 && x < 40 ? 0 : Pattern(x, y, c),                                         // アルファだけ
                (x, y, c) => Pattern(x, y, c) ^ (noise[(y * w + x) * 4 + c] & 1),                             // 全体に±1
                (x, y, c) => Pattern(Math.Max(0, x - 1), y, c),                                               // 1画素ずらす
                (x, y, c) => noise[(y * w + x) * 4 + c],                                                      // まったく別の画像
            };
            foreach (var edit in edits) RoundTrip(basePng, TestPng.Encode(w, h, TestPng.Rgba, 8, edit));
        }

        [Test]
        public void SmallSizes([Values(1, 2, 15, 16, 17, 33)] int width, [Values(1, 16, 19)] int height)
        {
            var basePng = TestPng.Encode(width, height, TestPng.Rgba, 8, Pattern);
            RoundTrip(basePng, TestPng.Encode(width, height, TestPng.Rgba, 8, (x, y, c) => Pattern(x, y, c) + (x + y) % 3));
        }

        [Test]
        public void SamePixels_IsTiny()
        {
            // 補助チャンクだけの違い、インターレースと非インターレースの違いは、画素の差分にならない。
            var basePng = TestPng.Encode(300, 200, TestPng.Rgba, 8, Pattern, interlaced: true, chunks: new[] { ("gAMA", new byte[] { 0, 0, 1, 2 }), ("tEXt", new byte[500]) });
            var modified = TestPng.Encode(300, 200, TestPng.Rgba, 8, Pattern, chunks: new[] { ("gAMA", new byte[] { 0, 0, 1, 2 }), ("sRGB", new byte[] { 0 }) });
            Assert.Less(RoundTrip(basePng, modified).Length, 40);
        }

        /// <summary>
        /// 差分の形式は、配布済みのパッチを読めるように変わってはいけない。符号化の結果と、固定の差分の復号の両方を確かめる。
        /// 失敗したら、期待値ではなくモデル（ImageModelなど）の変更を見直すこと（変えるなら形式の版を上げ、古い版も読めるようにする）。
        /// </summary>
        [Test]
        public void Format_NeverChanges()
        {
            var basePng = TestPng.Encode(220, 180, TestPng.Rgba, 8, Pattern);
            int Edit(int x, int y, int c)
            {
                var v = Pattern(x, y, c);
                if (y < 40) return v;                                             // そのまま
                if (y < 80) return c == 3 ? v : 255 - v;                          // 色の対応
                if (y < 120) return Math.Max(0, v - (x * x + y * 7) % 5);         // 小さな差
                return c == 3 ? 128 + x / 4 : (x * y + c * 50) >> 2 & 255;        // 新しい絵
            }
            using (var modified = PngReader.Read(TestPng.Encode(220, 180, TestPng.Rgba, 8, Edit)))
            {
                var diff = Create(basePng, modified);
                Assert.AreEqual("e3f88247066a70e73066ee393db2a570e0f22e288d8597284c40064a798a4d36", Sha256Hasher.ComputeBytes(diff));
                Assert.AreEqual("db4c8872ec035052db9298b38c88659dbc9ad81cfa188593e56477be82efb2c3", Sha256Hasher.ComputeBytes(Apply(basePng, diff)));
            }
        }

        /// <summary>新しい絵が多いときは帯に分けて並列に進める。分けても結果は変わらない。</summary>
        [Test]
        public void LargeChanges_AreSplit()
        {
            const int w = 700, h = 600;
            var basePng = TestPng.Encode(w, h, TestPng.Gray, 8, (x, y, c) => x / 8 + y / 8);
            var seed = new Random(5);
            var noise = new byte[w * h];
            seed.NextBytes(noise);
            var diff = RoundTrip(basePng, TestPng.Encode(w, h, TestPng.Gray, 8, (x, y, c) => noise[y * w + x]));
            using (var original = PngReader.Read(basePng))
                Assert.Greater(ImageDiffHeader.Read(new MemoryStream(diff), original).Bands.Count, 1);
        }

        [Test]
        public void SplitRows_CoversEveryRow()
        {
            foreach (var bands in new[] { 1, 2, 3, 8 })
            {
                var work = Enumerable.Range(0, 11).Select(i => (long)(i == 4 ? 1000 : i)).ToArray();
                var rows = ImageDiffCreator.SplitRows(work, bands);
                Assert.AreEqual(work.Length, rows.Sum());
                Assert.LessOrEqual(rows.Length, bands);
                Assert.IsTrue(rows.All(r => r > 0));
            }
        }

        [Test]
        public void SnapSmallDifferences_KeepsRealEdits()
        {
            var basePng = TestPng.Encode(64, 4, TestPng.Rgba, 8, (x, y, c) => 100);
            var modifiedPng = TestPng.Encode(64, 4, TestPng.Rgba, 8, (x, y, c) =>
                y == 0 ? 101 : y == 1 ? c == 0 ? 102 : 101 : y == 2 ? c == 3 ? 99 : 100 : 100);
            using (var original = PngReader.Read(basePng))
            using (var modified = PngReader.Read(modifiedPng))
            {
                Assert.AreEqual(128, ImageDiffCreator.SnapSmallDifferences(original, modified, 1));
                Assert.AreEqual(original.GetPixel(5, 0), modified.GetPixel(5, 0), "all channels +1");
                Assert.AreEqual(102u | 101u << 8 | 101u << 16 | 101u << 24, modified.GetPixel(5, 1), "one channel +2: the whole pixel is kept");
                Assert.AreEqual(original.GetPixel(5, 2), modified.GetPixel(5, 2), "alpha -1");
                Assert.AreEqual(0, ImageDiffCreator.SnapSmallDifferences(original, modified, 1), "nothing left");
            }
        }

        [Test]
        public void SnapSmallDifferences_RespectsColorType()
        {
            // 出力が白黒なら白黒のまま、アルファなしなら不透明のままにする。
            using (var original = PngReader.Read(TestPng.Encode(4, 1, TestPng.Rgba, 8, (x, y, c) => c == 3 ? 0 : x < 2 ? 100 + c : 100)))
            using (var gray = PngReader.Read(TestPng.Encode(4, 1, TestPng.Gray, 8, (x, y, c) => 101)))
            {
                Assert.AreEqual(2, ImageDiffCreator.SnapSmallDifferences(original, gray, 1));
                Assert.AreEqual(0xFF656565u, gray.GetPixel(0, 0));
                Assert.AreEqual(0xFF646464u, gray.GetPixel(3, 0));
            }
        }

        [Test]
        public void WrongBase_IsRejected()
        {
            var basePng = TestPng.Encode(32, 32, TestPng.Rgba, 8, Pattern);
            byte[] diff;
            using (var modified = PngReader.Read(TestPng.Encode(32, 32, TestPng.Rgba, 8, (x, y, c) => 7))) diff = Create(basePng, modified);
            var other = TestPng.Encode(16, 32, TestPng.Rgba, 8, Pattern);
            Assert.AreEqual(FpmErrorCode.E02BaseMismatch, Assert.Throws<FpmException>(() => Apply(other, diff)).Code);
            Assert.AreEqual(FpmErrorCode.E02BaseMismatch, Assert.Throws<FpmException>(() => Apply(new byte[100], diff)).Code);
        }

        [Test]
        public void NewerFormat_AsksForNewerTool()
        {
            var basePng = TestPng.Encode(8, 8, TestPng.Rgba, 8, Pattern);
            byte[] diff;
            using (var modified = PngReader.Read(basePng)) diff = Create(basePng, modified);
            Assert.AreEqual(ImageDiffHeader.Tag + "&", Encoding.ASCII.GetString(diff, 0, 9));
            for (var i = 9; i <= 10; i++)
            {
                var newer = (byte[])diff.Clone();
                newer[i]++;
                Assert.AreEqual(FpmErrorCode.E05ToolTooOld, Assert.Throws<FpmException>(() => Apply(basePng, newer)).Code);
            }
        }

        /// <summary>壊れた差分は、例外になるか違う出力になるだけで、異常終了しない（出力は適用処理のハッシュの照合で弾く）。</summary>
        [Test]
        public void CorruptedDiff_IsHandled()
        {
            var basePng = TestPng.Encode(50, 50, TestPng.Rgba, 8, Pattern);
            byte[] diff;
            using (var modified = PngReader.Read(TestPng.Encode(50, 50, TestPng.Rgba, 8, (x, y, c) => Pattern(x, y, c) * 3 / 4))) diff = Create(basePng, modified);
            var random = new Random(11);
            for (var i = 0; i < 60; i++)
            {
                var broken = (byte[])diff.Clone();
                for (var k = 0; k <= i % 3; k++) broken[9 + random.Next(broken.Length - 9)] = (byte)random.Next(256);
                if (i % 5 == 0) Array.Resize(ref broken, 9 + random.Next(broken.Length - 9));
                try
                {
                    Apply(basePng, broken);
                }
                catch (FpmException)
                {
                }
            }
        }

        sealed class CancelAt : IProgress<float>
        {
            public readonly CancellationTokenSource Source = new CancellationTokenSource();
            public float Last;

            public void Report(float value)
            {
                Assert.GreaterOrEqual(value, Last - 0.0001f, "progress goes forward");
                Last = value;
                if (value > 0f) Source.Cancel();
            }
        }

        [Test]
        public void Cancel_StopsApplying()
        {
            var basePng = TestPng.Encode(256, 256, TestPng.Rgb, 8, Pattern);
            byte[] diff;
            using (var modified = PngReader.Read(TestPng.Encode(256, 256, TestPng.Rgb, 8, (x, y, c) => Pattern(y, x, c)))) diff = Create(basePng, modified);
            var cancel = new CancelAt();
            Assert.Throws<OperationCanceledException>(() => Apply(basePng, diff, cancel, cancel.Source.Token));
        }
    }
}
