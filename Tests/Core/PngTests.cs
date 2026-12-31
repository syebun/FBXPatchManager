using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.ImageDiff;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>PNGの読み書き。書き出しは、どの環境でも同じバイト列になることが前提（出力のハッシュを照合に使うため）。</summary>
    public class PngTests
    {
        static readonly byte[] PaletteColors = Enumerable.Range(0, 256 * 3).Select(i => (byte)(i * 37 + i / 3)).ToArray();

        static uint Pack(int r, int g, int b, int a = 255) => (uint)(r | g << 8 | b << 16 | a << 24);

        static byte[] Write(PngImage image)
        {
            var output = new MemoryStream();
            PngWriter.Write(image, output);
            return output.ToArray();
        }

        [Test]
        public void EveryColorTypeAndDepth_RoundTrips([Values(false, true)] bool interlaced, [Values(1, 5, 13)] int width, [Values(1, 11)] int height)
        {
            var cases = new[]
            {
                (TestPng.Gray, 1), (TestPng.Gray, 2), (TestPng.Gray, 4), (TestPng.Gray, 8), (TestPng.Rgb, 8), (TestPng.GrayAlpha, 8), (TestPng.Rgba, 8),
                (TestPng.Palette, 1), (TestPng.Palette, 2), (TestPng.Palette, 4), (TestPng.Palette, 8),
            };
            foreach (var (type, depth) in cases)
            {
                var max = (1 << depth) - 1;
                int Sample(int x, int y, int c) => (x * 7 + y * 13 + c * 91) & max;
                var chunks = type == TestPng.Palette ? new[] { ("PLTE", PaletteColors) } : new (string, byte[])[0];
                using (var image = PngReader.Read(TestPng.Encode(width, height, type, depth, Sample, interlaced, chunks: chunks)))
                {
                    for (var y = 0; y < height; y++)
                        for (var x = 0; x < width; x++)
                        {
                            int V(int c) => Sample(x, y, c);
                            var gray = V(0) * 255 / max;
                            var expected = type == TestPng.Gray ? Pack(gray, gray, gray)
                                : type == TestPng.Rgb ? Pack(V(0), V(1), V(2))
                                : type == TestPng.GrayAlpha ? Pack(V(0), V(0), V(0), V(1))
                                : type == TestPng.Rgba ? Pack(V(0), V(1), V(2), V(3))
                                : Pack(PaletteColors[V(0) * 3], PaletteColors[V(0) * 3 + 1], PaletteColors[V(0) * 3 + 2]);
                            Assert.AreEqual(expected, image.GetPixel(x, y), $"type {type} depth {depth} ({x},{y})");
                        }
                    using (var back = PngReader.Read(Write(image)))
                    {
                        Assert.IsTrue(back.SamePixels(image), $"type {type} depth {depth}");
                        Assert.AreEqual(image.ColorType, back.ColorType);
                    }
                }
            }
        }

        [Test]
        public void Transparency_BecomesAlpha()
        {
            using (var gray = PngReader.Read(TestPng.Encode(4, 1, TestPng.Gray, 8, (x, y, c) => x * 10, chunks: new[] { ("tRNS", new byte[] { 0, 20 }) })))
            {
                Assert.AreEqual(PngColorType.GrayAlpha, gray.ColorType);
                Assert.AreEqual(Pack(20, 20, 20, 0), gray.GetPixel(2, 0), "the color under the transparent pixel is kept");
                Assert.AreEqual(Pack(10, 10, 10), gray.GetPixel(1, 0));
            }
            using (var rgb = PngReader.Read(TestPng.Encode(4, 1, TestPng.Rgb, 8, (x, y, c) => x + c, chunks: new[] { ("tRNS", new byte[] { 0, 1, 0, 2, 0, 3 }) })))
            {
                Assert.AreEqual(PngColorType.Rgba, rgb.ColorType);
                Assert.AreEqual(Pack(1, 2, 3, 0), rgb.GetPixel(1, 0));
                Assert.AreEqual(Pack(2, 3, 4), rgb.GetPixel(2, 0));
            }
            using (var palette = PngReader.Read(TestPng.Encode(3, 1, TestPng.Palette, 8, (x, y, c) => x, chunks: new[]
                       { ("PLTE", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }), ("tRNS", new byte[] { 0, 128 }) })))
            {
                Assert.AreEqual(PngColorType.Rgba, palette.ColorType);
                Assert.AreEqual(Pack(1, 2, 3, 0), palette.GetPixel(0, 0));
                Assert.AreEqual(Pack(4, 5, 6, 128), palette.GetPixel(1, 0));
                Assert.AreEqual(Pack(7, 8, 9), palette.GetPixel(2, 0));
            }
        }

        [Test]
        public void ColorChunksAreKept_TextIsDropped()
        {
            var gamma = new byte[] { 0, 0, 0xB1, 0x8F };
            var png = TestPng.Encode(3, 3, TestPng.Rgb, 8, (x, y, c) => x, chunks: new[] { ("gAMA", gamma), ("tEXt", new byte[] { 65, 0, 66 }), ("pHYs", new byte[9]) });
            using (var image = PngReader.Read(png))
            using (var back = PngReader.Read(Write(image)))
            {
                CollectionAssert.AreEqual(new[] { "gAMA", "pHYs" }, back.Chunks.Select(c => c.Type).ToArray());
                CollectionAssert.AreEqual(gamma, back.Chunks[0].Data);
            }
        }

        [Test]
        public void UnsupportedAndBroken_Throw()
        {
            var deep = TestPng.Encode(2, 2, TestPng.Rgb, 16, (x, y, c) => x * 1000);
            Assert.IsTrue(Assert.Throws<PngException>(() => PngReader.Read(deep)).Unsupported);
            Assert.IsTrue(Assert.Throws<PngException>(() => PngReader.Read(new byte[] { 0xFF, 0xD8, 0xFF, 0, 0, 0, 0, 0, 0 })).Unsupported);
            var good = TestPng.Encode(40, 40, TestPng.Rgba, 8, (x, y, c) => x * y + c);
            var huge = (byte[])good.Clone();
            huge[18] = huge[22] = 0x30; // 12328×12328
            Assert.IsTrue(Assert.Throws<PngException>(() => PngReader.Read(huge)).Unsupported, "too large");
            for (var length = 0; length < good.Length; length += 97)
                Assert.Throws<PngException>(() => PngReader.Read(good.Take(length).ToArray()), "truncated at " + length);
        }

        /// <summary>
        /// 書き出したバイト列は、配布済みのパッチが持つ出力のハッシュの前提なので、変わってはいけない。
        /// 失敗したら、期待値ではなくPngWriter・DeflateEncoderの変更を見直すこと（変えるなら版を上げ、古い版も残す）。
        /// </summary>
        [Test]
        public void WriterOutput_NeverChanges()
        {
            // 2つ以上の区切り（1MB）にまたがる大きさで、平らな部分・なめらかな部分・細かい模様を混ぜる。
            int Sample(int x, int y, int c)
            {
                if (y < 200) return 200 - c * 20;
                if (y < 600) return (x * (c + 1) + y * 2) / 8 & 255;
                return (x * x + y * (c + 3) * 7 + (x ^ y) * 5) >> 3 & 255;
            }
            using (var image = PngReader.Read(TestPng.Encode(640, 900, TestPng.Rgba, 8, Sample)))
            {
                var bytes = Write(image);
                using (var back = PngReader.Read(bytes)) Assert.IsTrue(back.SamePixels(image));
                Assert.AreEqual("1c3088e893240d1f3b64cc161c629a74e1bd8dff012da7062afaaba8205d3b99", Sha256Hasher.ComputeBytes(bytes));
            }
            using (var image = PngReader.Read(TestPng.Encode(300, 200, TestPng.Rgb, 8, Sample)))
                Assert.AreEqual("35d47c57eba81f9650c1e359f070c5648897bd532f34732fbb58f2d3e112cfda", Sha256Hasher.ComputeBytes(Write(image)));
        }
    }
}
